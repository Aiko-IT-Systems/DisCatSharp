using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.ApplicationCommands;
using DisCatSharp.Common.Utilities;
using DisCatSharp.Configuration;
using DisCatSharp.Entities;
using DisCatSharp.EventArgs;
using DisCatSharp.Hosting;
using DisCatSharp.Hosting.DependencyInjection;
using DisCatSharp.Net;
using DisCatSharp.Net.WebSocket;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Newtonsoft.Json.Linq;

using Xunit;

namespace DisCatSharp.Copilot.Tests.ApplicationCommands;

/// <summary>Exercises the hosted startup ordering through the real Identify path and DI registration.</summary>
public sealed class HostedApplicationCommandStartupTests
{
	/// <summary>Checks that configured Application Commands exist on the owning shards before either can identify.</summary>
	[Fact]
	public async Task HostedStartupAttachesSharedApplicationCommandsBeforeIdentify()
	{
		var builder = Host.CreateApplicationBuilder();
		builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
		{
			["DisCatSharp:Discord:Token"] = "test-fixture",
			["DisCatSharp:Using:0"] = "DisCatSharp.ApplicationCommands",
			["DisCatSharp:ApplicationCommands:EnableDefaultHelp"] = "false"
		});
		builder.AddDiscordHostedShardService<FixtureHostedService>();
		using var host = builder.Build();
		var service = host.Services.GetRequiredService<FixtureHostedService>();
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
		await host.StartAsync(timeout.Token);
		try
		{
			await service.Started.Task.WaitAsync(timeout.Token);
			Assert.Equal(new[] { 0, 1 }, service.Identified.Order());
			Assert.Equal(1, service.Discoveries);
			Assert.Equal(24, service.ShardedClient.GatewayInfo.ShardCount);
			Assert.Equal(2, service.ShardedClient.ShardClients.Count);
		}
		finally
		{
			await host.StopAsync(timeout.Token);
		}

		Assert.Empty(service.ShardedClient.ShardClients);
		Assert.All(service.Sockets, socket => Assert.True(socket.Disposed));
	}

	/// <summary>Hosts real shards with in-memory discovery and Gateway transports.</summary>
	/// <param name="config">The host configuration.</param>
	/// <param name="logger">The per-service logger.</param>
	/// <param name="provider">The real host's dependency container.</param>
	/// <param name="lifetime">The real host lifetime.</param>
	public sealed class FixtureHostedService(
		IConfiguration config, ILogger<DiscordShardedHostedService> logger, IServiceProvider provider, IHostApplicationLifetime lifetime)
		: DiscordShardedHostedService(config, logger, provider, lifetime)
	{
		/// <summary>Signals that the normal hosted startup path completed.</summary>
		public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		/// <summary>Captures the shard IDs from actual Identify messages.</summary>
		public ConcurrentBag<int> Identified { get; } = [];

		/// <summary>Tracks the sockets that should be disposed on host shutdown.</summary>
		internal ConcurrentBag<IdentifyRecorder> Sockets { get; } = [];

		/// <summary>Number of times the hosted path requested discovery metadata.</summary>
		public int Discoveries { get; private set; }

		/// <inheritdoc />
		protected override Task ConfigureAsync()
		{
			var cfg = this.Configuration.ExtractConfig<DiscordConfiguration>(this.ServiceProvider, "Discord", this.BotSection);
			cfg.Diagnostics.UpdateChecks.Disabled = true;
			cfg.Gateway.ShardCount = 2;
			cfg.Telemetry.EnableSentry = false;
			cfg.Gateway.WebSocketClientFactory = (_, services) =>
			{
				var socket = new IdentifyRecorder
				{
					ServiceProvider = services,
					EmitHello = true,
					OnIdentify = frame =>
					{
						var pair = frame["d"]!["shard"]!.Values<int>().ToArray();
						Assert.Equal(2, pair[1]);
						var first = this.ShardedClient.ShardClients[0].GetApplicationCommands();
						var second = this.ShardedClient.ShardClients[1].GetApplicationCommands();
						Assert.NotNull(first);
						Assert.NotNull(second);
						Assert.Same(first.State, second.State);
						Assert.Equal(2, first.State.LocalShardCount);
						Assert.False(first.Configuration.EnableDefaultHelp);
						this.Identified.Add(pair[0]);
					}
				};
				this.Sockets.Add(socket);
				return socket;
			};
			this.ShardedClient = new(cfg);
			return Task.CompletedTask;
		}

		/// <inheritdoc />
		protected override async Task ConfigureExtensionsAsync()
		{
			await base.ConfigureExtensionsAsync();
			foreach (var shard in this.ShardedClient.ShardClients.Values)
			{
				shard.CurrentUser = new DiscordUser { Id = 123 };
				shard.CurrentApplication = new DiscordApplication { Id = 123 };
				shard.InternalVoiceRegions["fixture"] = new DiscordVoiceRegion { Id = "fixture" };
			}
		}

		/// <inheritdoc />
		private protected override Task<GatewayInfo> GetGatewayInfoAsync(CancellationToken cancellationToken)
			{
			this.Discoveries++;
			return Task.FromResult(new GatewayInfo
			{
				Url = "wss://offline.invalid",
				ShardCount = 24,
				SessionBucket = new() { MaxConcurrency = 8, Total = 100, Remaining = 2 }
			});
		}

		/// <inheritdoc />
		protected override Task PostConnectAsync()
		{
			this.Started.TrySetResult();
			return Task.CompletedTask;
		}

		/// <inheritdoc />
		protected override void OnInitializationError(Exception ex)
		{
			this.Started.TrySetException(ex);
			base.OnInitializationError(ex);
		}
	}
	/// <summary>Feeds an offline HELLO and observes the serialized Identify frame.</summary>
	internal sealed class IdentifyRecorder : IWebSocketClient
	{
		/// <summary>
		///     Gets the most recent text frame written by the shard.
		/// </summary>
		public string? LastMessage { get; private set; }

		/// <summary>Observes the moment an Identify is written, before the hosted service finishes startup.</summary>
		internal Action<JObject>? OnIdentify { get; init; }

		/// <summary>
		///     Gets whether connecting this socket should feed a synthetic HELLO to the gateway client.
		/// </summary>
		public bool EmitHello { get; init; }

		/// <summary>
		///     Gets whether the owning shard disposed this socket.
		/// </summary>
		public bool Disposed { get; private set; }

		/// <inheritdoc />
		public IWebProxy Proxy => null!;

		/// <inheritdoc />
		public IReadOnlyDictionary<string, string> DefaultHeaders { get; } = new Dictionary<string, string>();

		/// <inheritdoc />
		public IServiceProvider ServiceProvider { get; set; } = null!;

		/// <inheritdoc />
		public event AsyncEventHandler<IWebSocketClient, SocketEventArgs>? Connected;

		/// <inheritdoc />
		public event AsyncEventHandler<IWebSocketClient, SocketCloseEventArgs> Disconnected { add { } remove { } }

		/// <inheritdoc />
		public event AsyncEventHandler<IWebSocketClient, SocketMessageEventArgs>? MessageReceived;

		/// <inheritdoc />
		public event AsyncEventHandler<IWebSocketClient, SocketErrorEventArgs> ExceptionThrown { add { } remove { } }

		/// <inheritdoc />
		public async Task ConnectAsync(Uri uri)
		{
			if (!this.EmitHello || uri.Host != "offline.invalid")
				throw new InvalidOperationException("The test must remain offline.");

			await this.Connected!(this, new SocketEventArgs(this.ServiceProvider));
			await this.MessageReceived!(this, new SocketTextMessageEventArgs("""{"op":10,"d":{"heartbeat_interval":45000}}"""));
		}

		/// <inheritdoc />
		public Task DisconnectAsync(int code = 1000, string message = "") => Task.CompletedTask;

		/// <inheritdoc />
		public Task SendMessageAsync(string message)
		{
			var frame = JObject.Parse(message);
			if (frame["op"]?.Value<int>() is 2)
			{
				this.LastMessage = message;
				this.OnIdentify?.Invoke(frame);
			}

			return Task.CompletedTask;
		}

		/// <inheritdoc />
		public Task SendMessageAsync(byte[] data) => throw new InvalidOperationException("An Identify is a text frame.");

		/// <inheritdoc />
		public bool AddDefaultHeader(string name, string value) => true;

		/// <inheritdoc />
		public bool RemoveDefaultHeader(string name) => true;

		/// <inheritdoc />
		public void Dispose() => this.Disposed = true;
	}
}
