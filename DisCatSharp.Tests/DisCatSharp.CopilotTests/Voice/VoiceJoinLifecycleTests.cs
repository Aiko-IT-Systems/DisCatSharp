using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.Common.Utilities;
using DisCatSharp.Entities;
using DisCatSharp.Enums;
using DisCatSharp.EventArgs;
using DisCatSharp.Net.WebSocket;
using DisCatSharp.Voice;

using Newtonsoft.Json.Linq;

using Xunit;

namespace DisCatSharp.Copilot.Tests.Voice;

/// <summary>Exercises the public voice join path without a live Gateway or voice server.</summary>
public sealed class VoiceJoinLifecycleTests
{
	/// <summary>Verifies the built-in transport rejects a join on a closed Gateway without waiting for replies.</summary>
	[Fact]
	public async Task ClosedNativeGatewayRejectsVoiceJoin()
	{
		await using var client = CreateClient(new FixtureSocket());
		client.WebSocketClient = WebSocketClient.CreateNew(null!, client.ServiceProvider);
		var channel = InstallGuild(client);

		var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => client.UseVoice().ConnectAsync(channel).WaitAsync(TimeSpan.FromSeconds(5)));
		Assert.Contains("Gateway socket closed", failure.Message);
	}

	/// <summary>Verifies overlap rejection and that cancellation releases the slot after sending leave.</summary>
	[Fact]
	public async Task CancelBeforeGatewayRepliesAllowsAnotherJoin()
	{
		var gateway = new FixtureSocket();
		await using var client = CreateClient(gateway);
		var channel = InstallGuild(client);
		var extension = client.UseVoice();
		using var cancellation = new CancellationTokenSource();

		var join = extension.ConnectAsync(channel, null, null, cancellation.Token);
		await gateway.JoinSent.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await Assert.ThrowsAsync<InvalidOperationException>(() => extension.ConnectAsync(channel));
		Assert.False(join.IsCompleted);

		await cancellation.CancelAsync();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => join);
		Assert.Equal(new ulong?[] { channel.Id, null }, gateway.VoiceStates.ToArray());
		Assert.Null(extension.GetConnection(channel.Guild!));

		using var retryCancellation = new CancellationTokenSource();
		var retry = extension.ConnectAsync(channel, null, null, retryCancellation.Token);
		Assert.Equal(new ulong?[] { channel.Id, null, channel.Id }, gateway.VoiceStates.ToArray());
		await retryCancellation.CancelAsync();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => retry);
	}

	/// <summary>Verifies wrong-channel and missing-endpoint updates cannot finish the pending join.</summary>
	[Fact]
	public async Task CancelPrivateSocketHandshakeClosesItsTransportAndLeaves()
	{
		var gateway = new FixtureSocket();
		var voice = new FixtureSocket { StallConnect = true };
		await using var client = CreateClient(gateway, voice);
		var channel = InstallGuild(client);
		var extension = client.UseVoice();
		using var cancellation = new CancellationTokenSource();

		var join = extension.ConnectAsync(channel, null, null, cancellation.Token);
		await gateway.JoinSent.Task.WaitAsync(TimeSpan.FromSeconds(5));
		var guild = channel.Guild!;
		await SendServerUpdateAsync(client, guild, null);
		var otherChannel = new DiscordChannel { Discord = client, GuildId = channel.GuildId, Id = channel.Id + 1, Type = ChannelType.Voice };
		await SendStateUpdateAsync(client, otherChannel);
		Assert.False(voice.ConnectStarted.Task.IsCompleted);

		await SendServerUpdateAsync(client, guild, "voice.invalid:443/fixture");
		await SendStateUpdateAsync(client, channel);
		await voice.ConnectStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Equal("wss://voice.invalid/fixture?v=8", voice.LastUri?.AbsoluteUri);

		await cancellation.CancelAsync();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => join);
		Assert.True(voice.Disposed);
		Assert.Equal(new ulong?[] { channel.Id, null }, gateway.VoiceStates.ToArray());
		Assert.Null(extension.GetConnection(guild));
	}

	/// <summary>Verifies a custom gateway's late join cannot overtake the leave or another attempt.</summary>
	[Fact]
	public async Task CancelDuringCustomGatewaySendPreservesJoinLeaveOrdering()
	{
		var gateway = new FixtureSocket { StallJoinSend = true };
		await using var client = CreateClient(gateway);
		var channel = InstallGuild(client);
		var extension = client.UseVoice();
		using var cancellation = new CancellationTokenSource();

		var join = extension.ConnectAsync(channel, null, null, cancellation.Token);
		await gateway.JoinSent.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await cancellation.CancelAsync();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => join.WaitAsync(TimeSpan.FromSeconds(8)));
		await Assert.ThrowsAsync<InvalidOperationException>(() => extension.ConnectAsync(channel));
		Assert.Empty(gateway.VoiceStates);

		gateway.JoinReleased.TrySetResult();
		await gateway.LeaveSent.Task.WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Equal(new ulong?[] { channel.Id, null }, gateway.VoiceStates.ToArray());
	}

	/// <summary>Verifies the existing overload bounds the wait even without caller cancellation.</summary>
	[Fact]
	public async Task DefaultJoinTimesOutWithoutGatewayReplies()
	{
		var gateway = new FixtureSocket();
		await using var client = CreateClient(gateway);
		var channel = InstallGuild(client);

		var join = client.UseVoice().ConnectAsync(channel);
		await gateway.JoinSent.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await Task.WhenAny(join, Task.Delay(TimeSpan.FromSeconds(36)));
		Assert.True(join.IsCompleted);
		var failure = await Assert.ThrowsAsync<TimeoutException>(() => join);
		Assert.Contains("30 seconds", failure.Message);
		Assert.Equal(new ulong?[] { channel.Id, null }, gateway.VoiceStates.ToArray());
	}

	/// <summary>Creates a client wired to fake main and private voice sockets.</summary>
	/// <param name="gateway">The main Gateway recorder.</param>
	/// <param name="voice">The optional private voice recorder.</param>
	private static DiscordClient CreateClient(FixtureSocket gateway, FixtureSocket? voice = null)
	{
		var config = new DiscordConfiguration { Token = "test-fixture" };
		config.Telemetry.EnableSentry = false;
		config.Gateway.WebSocketClientFactory = (_, _) => voice ?? throw new InvalidOperationException("Voice connection should not be reached.");
		return new(config) { WebSocketClient = gateway };
	}

	/// <summary>Adds a cached guild with a bot member and voice permissions.</summary>
	/// <param name="client">The Gateway client that owns the test entities.</param>
	private static DiscordChannel InstallGuild(DiscordClient client)
	{
		const ulong guildId = 210;
		const ulong botId = 123;
		client.CurrentUser = new DiscordUser { Id = botId };
		var guild = new DiscordGuild { Discord = client, Id = guildId, OwnerId = botId };
		guild.MembersInternal[botId] = new DiscordMember { Discord = client, Id = botId };
		client.GuildsInternal[guildId] = guild;
		return new DiscordChannel { Discord = client, Id = 456, GuildId = guildId, Type = ChannelType.Voice };
	}

	/// <summary>Feeds the same internal server update the Gateway dispatch would deliver.</summary>
	/// <param name="client">The client receiving the update.</param>
	/// <param name="guild">The guild affected by the update.</param>
	/// <param name="endpoint">The synthetic endpoint, or null before a server is assigned.</param>
	private static Task SendServerUpdateAsync(DiscordClient client, DiscordGuild guild, string? endpoint)
		=> client.InternalVoiceServerUpdated.InvokeAsync(client, new(client.ServiceProvider) { Guild = guild, Endpoint = endpoint!, VoiceToken = "fixture" });

	/// <summary>Feeds the bot's synthetic Gateway voice-state update.</summary>
	/// <param name="client">The client receiving the update.</param>
	/// <param name="channel">The channel mentioned by the event.</param>
	private static Task SendStateUpdateAsync(DiscordClient client, DiscordChannel channel)
		=> client.InternalVoiceStateUpdated.InvokeAsync(client, new(client.ServiceProvider)
		{
			Guild = channel.Guild!, Channel = channel, User = client.CurrentUser, SessionId = "fixture-session"
		});

	/// <summary>A WebSocket double that records only voice traffic without opening a socket.</summary>
	private sealed class FixtureSocket : IWebSocketClient
	{
		/// <summary>Signals that a main Gateway join entered the transport.</summary>
		internal TaskCompletionSource JoinSent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		/// <summary>Allows a stalled custom Gateway join frame to finish.</summary>
		internal TaskCompletionSource JoinReleased { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		/// <summary>Signals that a main Gateway leave completed.</summary>
		internal TaskCompletionSource LeaveSent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		/// <summary>Signals that the private voice WebSocket handshake has started.</summary>
		internal TaskCompletionSource ConnectStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		/// <summary>Finishes a pending private connect on disposal.</summary>
		private readonly TaskCompletionSource _connectReleased = new(TaskCreationOptions.RunContinuationsAsynchronously);

		/// <summary>Completed Gateway voice-state frames, with null meaning leave.</summary>
		internal ConcurrentQueue<ulong?> VoiceStates { get; } = [];

		/// <summary>Whether to block the custom main Gateway send until explicitly released.</summary>
		internal bool StallJoinSend { get; init; }

		/// <summary>Whether to block the custom private socket connect until disposed.</summary>
		internal bool StallConnect { get; init; }

		/// <summary>The private socket URI used for the last connect.</summary>
		internal Uri? LastUri { get; private set; }

		/// <summary>Whether the fixture transport was disposed.</summary>
		internal bool Disposed { get; private set; }

		/// <inheritdoc />
		public IWebProxy Proxy => null!;

		/// <inheritdoc />
		public IReadOnlyDictionary<string, string> DefaultHeaders { get; } = new Dictionary<string, string>();

		/// <inheritdoc />
		public IServiceProvider ServiceProvider { get; set; } = null!;

		/// <inheritdoc />
		public event AsyncEventHandler<IWebSocketClient, SocketEventArgs>? Connected { add { } remove { } }

		/// <inheritdoc />
		public event AsyncEventHandler<IWebSocketClient, SocketCloseEventArgs>? Disconnected { add { } remove { } }

		/// <inheritdoc />
		public event AsyncEventHandler<IWebSocketClient, SocketMessageEventArgs>? MessageReceived { add { } remove { } }

		/// <inheritdoc />
		public event AsyncEventHandler<IWebSocketClient, SocketErrorEventArgs>? ExceptionThrown { add { } remove { } }

		/// <inheritdoc />
		public Task ConnectAsync(Uri uri)
		{
			this.LastUri = uri;
			this.ConnectStarted.TrySetResult();
			return this.StallConnect ? this._connectReleased.Task : Task.CompletedTask;
		}

		/// <inheritdoc />
		public Task DisconnectAsync(int code = 1000, string message = "") => Task.CompletedTask;

		/// <inheritdoc />
		public async Task SendMessageAsync(string message)
		{
			var payload = JObject.Parse(message);
			Assert.Equal(4, (int)payload["op"]!);
			var channelId = (ulong?)payload["d"]?["channel_id"];
			if (channelId is not null)
			{
				this.JoinSent.TrySetResult();
				if (this.StallJoinSend)
					await this.JoinReleased.Task.ConfigureAwait(false);
			}

			this.VoiceStates.Enqueue(channelId);
			if (channelId is null)
				this.LeaveSent.TrySetResult();
		}

		/// <inheritdoc />
		public Task SendMessageAsync(byte[] data) => throw new NotSupportedException();

		/// <inheritdoc />
		public bool AddDefaultHeader(string name, string value) => true;

		/// <inheritdoc />
		public bool RemoveDefaultHeader(string name) => true;

		/// <inheritdoc />
		public void Dispose()
		{
			this.Disposed = true;
			this._connectReleased.TrySetCanceled();
			this.JoinReleased.TrySetCanceled();
		}
	}
}
