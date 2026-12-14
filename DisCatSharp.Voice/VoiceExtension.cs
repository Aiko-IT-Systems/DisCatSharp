using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.Entities;
using DisCatSharp.Enums;
using DisCatSharp.EventArgs;
using DisCatSharp.Net.WebSocket;
using DisCatSharp.Voice.Logging;
using DisCatSharp.Voice.Payloads;

using Microsoft.Extensions.Logging;

using Newtonsoft.Json;

namespace DisCatSharp.Voice;

/// <summary>
///     Represents Voice extension, which acts as Discord voice client.
/// </summary>
public sealed class VoiceExtension : BaseExtension
{
	/// <summary>
	///     Gets or sets the active connections.
	/// </summary>
	private readonly ConcurrentDictionary<ulong, VoiceConnection> _activeConnections;

	/// <summary>
	///     Gets or sets the configuration.
	/// </summary>
	private readonly VoiceConfiguration _configuration;

	/// <summary>The deadline for the main Gateway and voice transport handshake together.</summary>
	private static readonly TimeSpan s_joinTimeout = TimeSpan.FromSeconds(30);

	/// <summary>The time a caller waits for best-effort cleanup before it continues in the background.</summary>
	private static readonly TimeSpan s_cleanupTimeout = TimeSpan.FromSeconds(5);

	/// <summary>One attempt per guild, retained until failure cleanup cannot interfere with a later join.</summary>
	private readonly ConcurrentDictionary<ulong, VoiceJoin> _joins = new();

	/// <summary>
	///     Initializes a new instance of the <see cref="VoiceExtension" /> class.
	/// </summary>
	/// <param name="config">Voice extension configuration.</param>
	internal VoiceExtension(VoiceConfiguration config)
	{
		this._configuration = new(config);
		this.IsIncomingEnabled = config.EnableIncoming;

		this._activeConnections = new();
	}

	/// <summary>
	///     Gets whether this connection has incoming voice enabled.
	/// </summary>
	public bool IsIncomingEnabled { get; }

	/// <summary>
	///     DO NOT USE THIS MANUALLY.
	/// </summary>
	/// <param name="client">DO NOT USE THIS MANUALLY.</param>
	/// <exception cref="InvalidOperationException" />
	protected internal override void Setup(DiscordClient client)
	{
		if (this.Client != null)
			throw new InvalidOperationException("What did I tell you?");

		this.Client = client;
		VoiceRuntimeLogging.SetEnableDebugLogs(this.Client.Logger, this._configuration.EnableDebugLogging);

		this.Client.InternalVoiceStateUpdated.Register(this.Client_VoiceStateUpdate);
		this.Client.InternalVoiceServerUpdated.Register(this.Client_VoiceServerUpdate);
	}

	/// <summary>Creates a voice connection with a 30-second handshake deadline.</summary>
	/// <param name="channel">The voice or stage channel on this client.</param>
	/// <param name="muted">Whether to connect as muted.</param>
	/// <param name="deafened">Whether to connect as deafened.</param>
	/// <returns>The ready voice connection.</returns>
	/// <exception cref="TimeoutException">The handshake did not finish in time.</exception>
	public Task<VoiceConnection> ConnectAsync(DiscordChannel channel, bool? muted = null, bool? deafened = null)
		=> this.ConnectAsync(channel, muted, deafened, CancellationToken.None);

	/// <summary>Creates a voice connection with a cancellable, 30-second handshake deadline.</summary>
	/// <param name="channel">The voice or stage channel on this client.</param>
	/// <param name="muted">Whether to connect as muted.</param>
	/// <param name="deafened">Whether to connect as deafened.</param>
	/// <param name="cancellationToken">Cancels the connection attempt.</param>
	/// <returns>The ready voice connection.</returns>
	/// <exception cref="InvalidOperationException">This guild already has an active or pending connection, or the client lacks permission to join.</exception>
	/// <exception cref="OperationCanceledException">The caller canceled the handshake.</exception>
	/// <exception cref="TimeoutException">The handshake did not finish in time.</exception>
	public async Task<VoiceConnection> ConnectAsync(DiscordChannel channel, bool? muted, bool? deafened, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(channel);
		cancellationToken.ThrowIfCancellationRequested();

		if (channel.Type is not (ChannelType.Voice or ChannelType.Stage))
			throw new ArgumentException("Invalid channel specified; needs to be voice or stage channel", nameof(channel));

		if (!ReferenceEquals(channel.Discord, this.Client) || channel.Guild is not { } guild)
			throw new ArgumentException("The voice channel must belong to this client.", nameof(channel));

		if (!channel.PermissionsFor(guild.CurrentMember).HasPermission(Permissions.AccessChannels | Permissions.UseVoice))
			throw new InvalidOperationException("You need AccessChannels and UseVoice permission to connect to this voice channel");

		var gateway = this.Client.WebSocketClient ?? throw new InvalidOperationException("The Gateway is not connected.");
		var join = new VoiceJoin(channel.Id);
		if (!this._joins.TryAdd(guild.Id, join))
			throw new InvalidOperationException("This guild already has a voice join in progress.");

		using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		deadline.CancelAfter(s_joinTimeout);
		var token = deadline.Token;
		Task? gatewaySend = null;
		Task? transportConnect = null;
		VoiceConnection? connection = null;
		var connected = false;
		try
		{
			if (this._activeConnections.ContainsKey(guild.Id))
				throw new InvalidOperationException("This guild already has a voice connection.");

			token.ThrowIfCancellationRequested();
			gatewaySend = SendVoiceStateAsync(gateway, guild.Id, channel.Id, muted, deafened, token);
			await gatewaySend.WaitAsync(token).ConfigureAwait(false);
			var state = await join.State.Task.WaitAsync(token).ConfigureAwait(false);
			var server = await join.Server.Task.WaitAsync(token).ConfigureAwait(false);

			token.ThrowIfCancellationRequested();
			connection = new(this.Client, guild, channel, this._configuration,
				new VoiceServerUpdatePayload { GuildId = guild.Id, Endpoint = server.Endpoint, Token = server.VoiceToken },
				new VoiceStateUpdatePayload { SessionId = state.SessionId, UserId = state.User.Id });
			transportConnect = connection.ConnectAsync(token);
			await transportConnect.WaitAsync(token).ConfigureAwait(false);
			await connection.WaitForReadyAsync(token).ConfigureAwait(false);
			token.ThrowIfCancellationRequested();

			connection.VoiceDisconnected += this.Vnc_VoiceDisconnected;
			this._activeConnections[guild.Id] = connection;
			connected = true;
			return connection;
		}
		catch (OperationCanceledException ex) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
		{
			throw new TimeoutException("Voice connection did not become ready within 30 seconds.", ex);
		}
		finally
		{
			if (connected || gatewaySend is null)
				this._joins.TryRemove(new(guild.Id, join));
			else
			{
				var cleanup = this.CleanFailedJoinAsync(guild.Id, join, gateway, gatewaySend, connection, transportConnect);
				try
				{
					await cleanup.WaitAsync(s_cleanupTimeout).ConfigureAwait(false);
				}
				catch (TimeoutException)
				{
					this.Client.Logger.LogWarning("Voice cleanup for guild {GuildId} is still running; wait for it before retrying.", guild.Id);
				}
			}
		}
	}

	/// <summary>Closes local media and leaves the original Gateway before admitting another attempt.</summary>
	/// <param name="guildId">The guild affected by the join.</param>
	/// <param name="join">The reservation that owns this cleanup.</param>
	/// <param name="gateway">The original Gateway transport, never a later socket.</param>
	/// <param name="gatewaySend">The possibly unfinished Gateway join send.</param>
	/// <param name="connection">The partially prepared voice connection, if constructed.</param>
	/// <param name="transportConnect">A possibly unfinished custom voice WebSocket handshake.</param>
	private async Task CleanFailedJoinAsync(ulong guildId, VoiceJoin join, IWebSocketClient gateway, Task gatewaySend,
		VoiceConnection? connection, Task? transportConnect)
	{
		try
		{
			await Task.WhenAll(StopTransportAsync(), ReleaseGatewayAsync()).ConfigureAwait(false);
		}
		finally
		{
			this._joins.TryRemove(new(guildId, join));
		}

		async Task ReleaseGatewayAsync()
		{
			// The pending write can outlive the caller's wait. Never send leave ahead of it.
			await ObserveHandshakeAsync(gatewaySend).ConfigureAwait(false);
			await this.TrySendLeaveAsync(guildId, gateway).ConfigureAwait(false);
		}

		async Task StopTransportAsync()
		{
			if (connection is null)
				return;
			try
			{
				await connection.AbortHandshakeAsync().ConfigureAwait(false);
			}
			catch (Exception ex)
			{
				this.Client.Logger.LogWarning(ex, "Could not close the failed voice transport for guild {GuildId}.", guildId);
			}
			await ObserveHandshakeAsync(transportConnect).ConfigureAwait(false);
		}
	}

	/// <summary>Observes the completion of a prior send or connect without replacing the original join error.</summary>
	/// <param name="task">The operation to settle, if it started.</param>
	private static async Task ObserveHandshakeAsync(Task? task)
	{
		try
		{
			if (task is not null)
				await task.ConfigureAwait(false);
		}
		catch (Exception)
		{
			// The original wait is responsible for reporting this outcome.
		}
	}

	/// <summary>
	///     Gets a Voice connection for specified guild.
	/// </summary>
	/// <param name="guild">Guild to get Voice connection for.</param>
	/// <returns>Voice connection for the specified guild.</returns>
	public VoiceConnection GetConnection(DiscordGuild guild) => this._activeConnections.TryGetValue(guild.Id, out var value) ? value : null;

	/// <summary>Leaves voice before releasing the active connection's reservation.</summary>
	/// <param name="guild">Guild whose voice connection was disconnected.</param>
	private async Task Vnc_VoiceDisconnected(DiscordGuild guild)
	{
		try
		{
			if (this.Client.WebSocketClient is { } gateway)
				await this.TrySendLeaveAsync(guild.Id, gateway).ConfigureAwait(false);
		}
		finally
		{
			this._activeConnections.TryRemove(guild.Id, out _);
		}
	}

	/// <summary>Sends a best-effort leave without touching a replacement Gateway transport.</summary>
	/// <param name="guildId">The guild containing the voice state.</param>
	/// <param name="gateway">The socket that owns the voice state.</param>
	private async Task TrySendLeaveAsync(ulong guildId, IWebSocketClient gateway)
	{
		if (!ReferenceEquals(gateway, this.Client.WebSocketClient))
			return;
		try
		{
			using var deadline = new CancellationTokenSource(s_cleanupTimeout);
			await SendVoiceStateAsync(gateway, guildId, null, null, null, deadline.Token).ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			this.Client.Logger.LogWarning(ex, "Could not send voice leave for guild {GuildId}.", guildId);
		}
	}

	/// <summary>Writes a join or leave request to the owning main Gateway transport.</summary>
	/// <param name="gateway">The specific Gateway socket to send on.</param>
	/// <param name="guildId">The guild containing the voice state.</param>
	/// <param name="channelId">The channel to join, or null to leave.</param>
	/// <param name="muted">Requested self mute.</param>
	/// <param name="deafened">Requested self deafen.</param>
	/// <param name="cancellationToken">Cancels waiting to start a send on the built-in transport.</param>
	private static async Task SendVoiceStateAsync(IWebSocketClient gateway, ulong guildId, ulong? channelId, bool? muted, bool? deafened,
		CancellationToken cancellationToken)
	{
		var json = JsonConvert.SerializeObject(new VoiceDispatchPayload
		{
			OpCode = 4,
			Payload = new VoiceStateUpdatePayload { GuildId = guildId, ChannelId = channelId, Muted = muted, Deafened = deafened }
		}, Formatting.None);
		await (gateway is WebSocketClient native && native.GetType() == typeof(WebSocketClient)
			? native.SendVoiceHandshakeAsync(json, cancellationToken)
			: gateway.SendMessageAsync(json)).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles VOICE_STATE_UPDATE from the main gateway.
	/// </summary>
	/// <param name="client">Owning Discord client instance.</param>
	/// <param name="e">Voice state update event arguments.</param>
	/// <returns>A completed task.</returns>
	private Task Client_VoiceStateUpdate(DiscordClient client, VoiceStateUpdateEventArgs e)
	{
		if (e.Guild is not { } guild || e.User is null || e.User.Id != this.Client.CurrentUser?.Id)
			return Task.CompletedTask;

		if (this._activeConnections.TryGetValue(guild.Id, out var connection))
		{
			if (e.After.Channel is null)
				connection.Disconnect();
			else if (e.Channel is { } channel)
				connection.TargetChannel = channel;
		}

		if (this._joins.TryGetValue(guild.Id, out var join) && e.Channel?.Id == join.ChannelId && !string.IsNullOrWhiteSpace(e.SessionId))
			join.State.TrySetResult(e);

		return Task.CompletedTask;
	}

	/// <summary>
	///     Handles VOICE_SERVER_UPDATE from the main gateway.
	/// </summary>
	/// <param name="client">Owning Discord client instance.</param>
	/// <param name="e">Voice server update event arguments.</param>
	/// <returns>A completed task.</returns>
	private Task Client_VoiceServerUpdate(DiscordClient client, VoiceServerUpdateEventArgs e)
	{
		var gld = e.Guild;
		if (gld is null)
			return Task.CompletedTask;

		if (!string.IsNullOrWhiteSpace(e.Endpoint) && !string.IsNullOrWhiteSpace(e.VoiceToken) && this._joins.TryGetValue(gld.Id, out var join))
			join.Server.TrySetResult(e);

		if (this._activeConnections.TryGetValue(gld.Id, out var vnc))
		{
			vnc.ServerData = new()
			{
				Endpoint = e.Endpoint,
				GuildId = e.Guild.Id,
				Token = e.VoiceToken
			};

			vnc.ApplyEndpoint(e.Endpoint);

			vnc.Resume = false;
			_ = vnc.ReconnectAsync().ContinueWith(static (task, state) =>
				{
					if (task.Exception is not null && state is DiscordClient c)
						c.Logger.LogError(task.Exception, "[Voice] ReconnectAsync failed after VOICE_SERVER_UPDATE");
				},
				client,
				TaskScheduler.Default);
		}

		return Task.CompletedTask;
	}

	/// <summary>Owns the pair of Gateway replies needed by a single voice join.</summary>
	/// <param name="channelId">The requested channel, used to reject unrelated or stale state updates.</param>
	private sealed class VoiceJoin(ulong channelId)
	{
		/// <summary>The only channel whose voice state can satisfy the join.</summary>
		internal ulong ChannelId { get; } = channelId;

		/// <summary>The bot's voice state for the requested channel.</summary>
		internal TaskCompletionSource<VoiceStateUpdateEventArgs> State { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		/// <summary>The new server credentials for this guild.</summary>
		internal TaskCompletionSource<VoiceServerUpdateEventArgs> Server { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
	}
}
