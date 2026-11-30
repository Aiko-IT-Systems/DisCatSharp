using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.Entities;
using DisCatSharp.Enums;
using DisCatSharp.EventArgs;
using DisCatSharp.Voice.Logging;
using DisCatSharp.Voice.Payloads;
using DisCatSharp.Voice.Entities;

using Microsoft.Extensions.Logging;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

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

	/// <summary>
	///     Gets or sets the voice server updates.
	/// </summary>
	private readonly ConcurrentDictionary<ulong, TaskCompletionSource<VoiceServerUpdateEventArgs>> _voiceServerUpdates;

	/// <summary>
	///     Gets or sets the voice state updates.
	/// </summary>
	private readonly ConcurrentDictionary<ulong, TaskCompletionSource<VoiceStateUpdateEventArgs>> _voiceStateUpdates;

	/// <summary>Pending stream create payloads keyed by the Gateway stream key.</summary>
	private readonly ConcurrentDictionary<string, TaskCompletionSource<JObject>> _streamCreates = new(StringComparer.Ordinal);

	/// <summary>Pending stream server payloads keyed by the Gateway stream key.</summary>
	private readonly ConcurrentDictionary<string, TaskCompletionSource<JObject>> _streamServers = new(StringComparer.Ordinal);

	/// <summary>Active stream RTC connections, separate from the parent voice connection.</summary>
	private readonly ConcurrentDictionary<string, VoiceConnection> _streamConnections = new(StringComparer.Ordinal);

	/// <summary>Latest pause state received for each stream.</summary>
	private readonly ConcurrentDictionary<string, bool> _streamPauseStates = new(StringComparer.Ordinal);

	/// <summary>Disconnect handlers retained so remote stream deletion can dispose without sending another delete.</summary>
	private readonly ConcurrentDictionary<string, VoiceDisconnectedEventHandler> _streamDisconnectHandlers = new(StringComparer.Ordinal);

	/// <summary>
	///     Creates a Go Live stream in the channel of an existing voice connection and connects its separate RTC session.
	/// </summary>
	/// <param name="parentConnection">The connected guild voice session that hosts the stream.</param>
	/// <param name="preferredRegion">Optional preferred voice region identifier.</param>
	/// <param name="cancellationToken">Token used to cancel waiting for the Gateway stream allocation.</param>
	/// <returns>The independent RTC connection for the new stream.</returns>
	public Task<VoiceConnection> CreateStreamAsync(VoiceConnection parentConnection, string? preferredRegion = null, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(parentConnection);
		var guild = parentConnection.TargetChannel.Guild
			?? throw new ArgumentException("Go Live stream creation currently requires a guild voice channel.", nameof(parentConnection));
		if (!this._activeConnections.TryGetValue(guild.Id, out var activeParent) || !ReferenceEquals(activeParent, parentConnection))
			throw new InvalidOperationException("The parent voice connection is not active in this Voice extension.");
		var streamKey = $"guild:{guild.Id}:{parentConnection.TargetChannel.Id}:{this.Client.CurrentUser.Id}";
		return this.ConnectToStreamAsync(parentConnection, streamKey, 18, new
		{
			type = "guild",
			guild_id = guild.Id,
			channel_id = parentConnection.TargetChannel.Id,
			preferred_region = preferredRegion
		}, isOwner: true, cancellationToken);
	}

	/// <summary>
	///     Watches a stream while connected to its associated voice channel, creating a separate RTC connection for media.
	/// </summary>
	/// <param name="parentConnection">The connected voice session in the stream's parent channel.</param>
	/// <param name="streamKey">The Gateway stream key.</param>
	/// <param name="cancellationToken">Token used to cancel waiting for the Gateway stream allocation.</param>
	/// <returns>The independent RTC connection for the watched stream.</returns>
	public Task<VoiceConnection> WatchStreamAsync(VoiceConnection parentConnection, string streamKey, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(parentConnection);
		ArgumentException.ThrowIfNullOrWhiteSpace(streamKey);
		if (parentConnection.TargetChannel.Guild is null)
			throw new ArgumentException("Stream watching currently requires a guild voice channel.", nameof(parentConnection));
		if (!this._activeConnections.TryGetValue(parentConnection.TargetChannel.Guild.Id, out var activeParent) || !ReferenceEquals(activeParent, parentConnection))
			throw new InvalidOperationException("The parent voice connection is not active in this Voice extension.");
		return this.ConnectToStreamAsync(parentConnection, streamKey, 20, new { stream_key = streamKey }, isOwner: false, cancellationToken);
	}

	/// <summary>
	///     Requests that an owned Go Live stream be paused or resumed.
	/// </summary>
	/// <param name="streamConnection">The owner stream RTC connection returned by <see cref="CreateStreamAsync"/>.</param>
	/// <param name="paused">Whether the stream should be paused.</param>
	/// <returns>A task representing the Gateway request.</returns>
	/// <remarks>
	///     <see cref="VoiceConnection.IsStreamPaused"/> is updated when Discord reports the change through a stream gateway event.
	/// </remarks>
	/// <exception cref="ArgumentNullException"><paramref name="streamConnection"/> is <see langword="null"/>.</exception>
	/// <exception cref="InvalidOperationException">The connection is not an active owner stream created by this extension.</exception>
	public async Task SetStreamPausedAsync(VoiceConnection streamConnection, bool paused)
	{
		ArgumentNullException.ThrowIfNull(streamConnection);
		var context = streamConnection.StreamContext;
		if (context is null || !context.IsOwner
			|| !this._streamConnections.TryGetValue(context.StreamKey, out var activeStream)
			|| !ReferenceEquals(activeStream, streamConnection))
			throw new InvalidOperationException("The voice connection is not an active owner stream created by this Voice extension.");

		await streamConnection.SetLocalVideoPausedAsync(paused).ConfigureAwait(false);
		var dispatch = JsonConvert.SerializeObject(new { op = 22, d = new { stream_key = context.StreamKey, paused } }, Formatting.None);
		await this.Client.WsSendAsync(dispatch).ConfigureAwait(false);
	}

	/// <summary>
	///     Gets a Voice connection for specified guild.
	///     Initializes a new instance of the <see cref="VoiceExtension" /> class.
	/// </summary>
	/// <param name="config">Voice extension configuration.</param>
	internal VoiceExtension(VoiceConfiguration config)
	{
		this._configuration = new(config);
		this.IsIncomingEnabled = config.EnableIncoming;

		this._activeConnections = new();
		this._voiceStateUpdates = new();
		this._voiceServerUpdates = new();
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
		this.Client.InternalStreamGatewayEvent.Register(this.Client_StreamGatewayEvent);
	}

	/// <summary>
	///     Create a Voice connection for the specified channel.
	/// </summary>
	/// <param name="channel">Channel to connect to.</param>
	/// <param name="muted">Whether to connect as muted.</param>
	/// <param name="deafened">Whether to connect as deafened.</param>
	/// <returns>Voice connection for this channel.</returns>
	public async Task<VoiceConnection> ConnectAsync(DiscordChannel channel, bool? muted = null, bool? deafened = null)
	{
		if (channel.Type != ChannelType.Voice && channel.Type != ChannelType.Stage)
			throw new ArgumentException("Invalid channel specified; needs to be voice or stage channel", nameof(channel));

		if (channel.Guild == null)
			throw new ArgumentException("Invalid channel specified; needs to be guild channel", nameof(channel));

		if (!channel.PermissionsFor(channel.Guild.CurrentMember).HasPermission(Permissions.AccessChannels | Permissions.UseVoice))
			throw new InvalidOperationException("You need AccessChannels and UseVoice permission to connect to this voice channel");

		var gld = channel.Guild;
		if (this._activeConnections.ContainsKey(gld.Id))
			throw new InvalidOperationException("This guild already has a voice connection");

		var vstut = new TaskCompletionSource<VoiceStateUpdateEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
		var vsrut = new TaskCompletionSource<VoiceServerUpdateEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
		this._voiceStateUpdates[gld.Id] = vstut;
		this._voiceServerUpdates[gld.Id] = vsrut;

		var vsd = new VoiceDispatchPayload
		{
			OpCode = 4,
			Payload = new VoiceStateUpdatePayload
			{
				GuildId = gld.Id,
				ChannelId = channel.Id,
				Deafened = deafened,
				Muted = muted
			}
		};
		var vsj = JsonConvert.SerializeObject(vsd, Formatting.None);
		await (channel.Discord as DiscordClient).WsSendAsync(vsj).ConfigureAwait(false);

		var vstu = await vstut.Task.ConfigureAwait(false);
		var vstup = new VoiceStateUpdatePayload
		{
			SessionId = vstu.SessionId,
			UserId = vstu.User.Id
		};
		var vsru = await vsrut.Task.ConfigureAwait(false);
		var vsrup = new VoiceServerUpdatePayload
		{
			Endpoint = vsru.Endpoint,
			GuildId = vsru.Guild.Id,
			Token = vsru.VoiceToken
		};

		var vnc = new VoiceConnection(this.Client, gld, channel, this._configuration, vsrup, vstup);
		vnc.VoiceDisconnected += this.Vnc_VoiceDisconnected;
		try
		{
			await vnc.ConnectAsync().ConfigureAwait(false);
			await vnc.WaitForReadyAsync().ConfigureAwait(false);
		}
		catch
		{
			vnc.Dispose();
			throw;
		}

		this._activeConnections[gld.Id] = vnc;
		return vnc;
	}

	/// <summary>
	///     Gets a Voice connection for specified guild.
	/// </summary>
	/// <param name="guild">Guild to get Voice connection for.</param>
	/// <returns>Voice connection for the specified guild.</returns>
	public VoiceConnection GetConnection(DiscordGuild guild) => this._activeConnections.TryGetValue(guild.Id, out var value) ? value : null;

	/// <summary>
	///     Waits for Gateway stream allocation and creates the independent RTC voice connection.
	/// </summary>
	/// <param name="parentConnection">The already connected parent voice connection.</param>
	/// <param name="streamKey">The Gateway stream key.</param>
	/// <param name="opcode">The Gateway create or watch opcode.</param>
	/// <param name="payload">The opcode data payload.</param>
	/// <param name="isOwner">Whether this client owns and sends the stream.</param>
	/// <param name="cancellationToken">Token used to cancel allocation wait.</param>
	/// <returns>The independent stream RTC connection.</returns>
	private async Task<VoiceConnection> ConnectToStreamAsync(VoiceConnection parentConnection, string streamKey, int opcode, object payload, bool isOwner, CancellationToken cancellationToken)
	{
		if (this._streamConnections.ContainsKey(streamKey))
			throw new InvalidOperationException($"A stream RTC connection already exists for '{streamKey}'.");

		var createWait = this._streamCreates.GetOrAdd(streamKey, static _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
		var serverWait = this._streamServers.GetOrAdd(streamKey, static _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
		var dispatch = JsonConvert.SerializeObject(new { op = opcode, d = payload }, Formatting.None);
		await this.Client.WsSendAsync(dispatch).ConfigureAwait(false);

		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeout.CancelAfter(TimeSpan.FromSeconds(30));
		JObject createPayload;
		JObject serverPayload;
		try
		{
			createPayload = await createWait.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
			serverPayload = await serverWait.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
		}
		catch
		{
			this._streamCreates.TryRemove(streamKey, out _);
			this._streamServers.TryRemove(streamKey, out _);
			var delete = JsonConvert.SerializeObject(new { op = 19, d = new { stream_key = streamKey } }, Formatting.None);
			try
			{
				await this.Client.WsSendAsync(delete).ConfigureAwait(false);
			}
			catch (Exception exception)
			{
				this.Client.Logger.LogWarning(exception, "Failed to clean up stream {StreamKey} after allocation failed", streamKey);
			}
			throw;
		}
		var rtcServerId = ReadSnowflake(createPayload["rtc_server_id"]);
		var rtcChannelId = ReadSnowflake(createPayload["rtc_channel_id"]);
		if (createPayload["paused"]?.Type == JTokenType.Boolean)
			this._streamPauseStates[streamKey] = (bool)createPayload["paused"]!;
		if (rtcServerId <= 1)
			throw new InvalidOperationException("The stream RTC server ID cannot be used as a DAVE group ID.");

		var channel = parentConnection.TargetChannel;
		var guild = channel.Guild!;
		var config = new VoiceConfiguration(this._configuration)
		{
			EnableIncoming = true,
			EnableVideo = true
		};
		if (isOwner)
		{
			if (config.VideoStreams.Count == 0)
				config.VideoStreams = [new VoiceVideoStreamConfiguration("100", quality: 100)];
		}
		else
			config.VideoStreams = [];

		var streamContext = new VoiceStreamContext(streamKey, rtcServerId, rtcChannelId, rtcServerId - 1, isOwner);
		var server = new VoiceServerUpdatePayload
		{
			GuildId = rtcServerId,
			Endpoint = (string?)serverPayload["endpoint"] ?? throw new InvalidOperationException("Discord allocated the stream without a voice endpoint."),
			Token = (string?)serverPayload["token"] ?? throw new InvalidOperationException("Discord allocated the stream without a voice token.")
		};
		var connection = new VoiceConnection(this.Client, guild, channel, config, server, parentConnection.StateData, streamContext);
		if (this._streamPauseStates.TryGetValue(streamKey, out var paused))
			connection.SetStreamPauseState(paused);
		VoiceDisconnectedEventHandler disconnectHandler = _ => StreamConnectionDisconnectedAsync(streamKey, connection);
		connection.VoiceDisconnected += disconnectHandler;
		this._streamDisconnectHandlers[streamKey] = disconnectHandler;
		this._streamConnections[streamKey] = connection;
		try
		{
			await connection.ConnectAsync().ConfigureAwait(false);
			await connection.WaitForReadyAsync().ConfigureAwait(false);
			return connection;
		}
		catch
		{
			connection.VoiceDisconnected -= disconnectHandler;
			this._streamDisconnectHandlers.TryRemove(streamKey, out _);
			this._streamConnections.TryRemove(streamKey, out _);
			connection.Dispose();
			try
			{
				await this.Client.WsSendAsync(JsonConvert.SerializeObject(new { op = 19, d = new { stream_key = streamKey } }, Formatting.None)).ConfigureAwait(false);
			}
			catch (Exception exception)
			{
				this.Client.Logger.LogWarning(exception, "Failed to clean up stream {StreamKey} after RTC connection failed", streamKey);
			}
			throw;
		}
		finally
		{
			this._streamCreates.TryRemove(streamKey, out _);
			this._streamServers.TryRemove(streamKey, out _);
		}
	}

	/// <summary>
	///     Removes a disposed stream connection and sends the Gateway stream-delete opcode.
	/// </summary>
	/// <param name="streamKey">The Gateway stream key.</param>
	/// <param name="connection">The disposed stream connection.</param>
	/// <returns>A task representing Gateway cleanup.</returns>
	private async Task StreamConnectionDisconnectedAsync(string streamKey, VoiceConnection connection)
	{
		if (this._streamConnections.TryGetValue(streamKey, out var current) && ReferenceEquals(current, connection))
			this._streamConnections.TryRemove(streamKey, out _);
		this._streamDisconnectHandlers.TryRemove(streamKey, out _);
		this._streamCreates.TryRemove(streamKey, out _);
		this._streamServers.TryRemove(streamKey, out _);
		this._streamPauseStates.TryRemove(streamKey, out _);
		var dispatch = JsonConvert.SerializeObject(new { op = 19, d = new { stream_key = streamKey } }, Formatting.None);
		await this.Client.WsSendAsync(dispatch).ConfigureAwait(false);
	}

	/// <summary>
	///     Parses a Gateway snowflake token represented as a JSON number or string.
	/// </summary>
	/// <param name="token">The JSON token.</param>
	/// <returns>The parsed snowflake, or zero when the value is absent.</returns>
	private static ulong ReadSnowflake(Newtonsoft.Json.Linq.JToken? token)
		=> token?.Type == Newtonsoft.Json.Linq.JTokenType.String
			? ulong.Parse(token.Value<string>()!, System.Globalization.CultureInfo.InvariantCulture)
			: token?.Value<ulong>() ?? 0;

	/// <summary>
	///     Removes an active connection and signals gateway disconnect for the guild.
	/// </summary>
	/// <param name="guild">Guild whose voice connection was disconnected.</param>
	/// <returns>A task representing disconnect propagation to the gateway.</returns>
	private async Task Vnc_VoiceDisconnected(DiscordGuild guild)
	{
		if (this._activeConnections.ContainsKey(guild.Id))
			this._activeConnections.TryRemove(guild.Id, out _);

		var vsd = new VoiceDispatchPayload
		{
			OpCode = 4,
			Payload = new VoiceStateUpdatePayload
			{
				GuildId = guild.Id,
				ChannelId = null
			}
		};
		var vsj = JsonConvert.SerializeObject(vsd, Formatting.None);
		await (guild.Discord as DiscordClient).WsSendAsync(vsj).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles VOICE_STATE_UPDATE from the main gateway.
	/// </summary>
	/// <param name="client">Owning Discord client instance.</param>
	/// <param name="e">Voice state update event arguments.</param>
	/// <returns>A completed task.</returns>
	private Task Client_VoiceStateUpdate(DiscordClient client, VoiceStateUpdateEventArgs e)
	{
		var gld = e.Guild;
		if (gld is null)
			return Task.CompletedTask;

		if (e.User is null)
			return Task.CompletedTask;

		if (e.User.Id == this.Client.CurrentUser.Id)
		{
			if (e.After.Channel is null && this._activeConnections.TryRemove(gld.Id, out var ac))
			{
				ac.Disconnect();
				foreach (var stream in this._streamConnections.Where(x => x.Value.TargetChannel.Guild?.Id == gld.Id).Select(x => x.Value).ToArray())
					stream.Disconnect();
			}

			if (this._activeConnections.TryGetValue(e.Guild.Id, out var vnc))
				vnc.TargetChannel = e.Channel;

			if (e.Channel is not null)
				foreach (var stream in this._streamConnections.Where(x => x.Value.TargetChannel.Guild?.Id == gld.Id && x.Value.TargetChannel.Id != e.Channel.Id).Select(x => x.Value).ToArray())
					stream.Disconnect();

			if (this._voiceStateUpdates.ContainsKey(gld.Id))
			{
				this.Client.Logger.VoiceDebug(VoiceEvents.VoiceHandshake,
					"[Voice] VOICE_STATE_UPDATE for bot: session_id={SessionId} channel={Channel} sessionNull={SNull} channelNull={CNull}",
					e.SessionId ?? "(null)", e.Channel?.Name ?? "(null)",
					string.IsNullOrWhiteSpace(e.SessionId), e.Channel is null);
			}

			if (!string.IsNullOrWhiteSpace(e.SessionId) && e.Channel is not null && this._voiceStateUpdates.TryRemove(gld.Id, out var xe))
				xe.SetResult(e);
		}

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

		if (this._activeConnections.TryGetValue(e.Guild.Id, out var vnc))
		{
			vnc.ServerData = new()
			{
				Endpoint = e.Endpoint,
				GuildId = e.Guild.Id,
				Token = e.VoiceToken
			};

			var eps = e.Endpoint;
			var epi = eps.LastIndexOf(':');
			string eph;
			var epp = 443;
			if (epi != -1)
			{
				eph = eps[..epi];
				epp = int.Parse(eps[(epi + 1)..]);
			}
			else
				eph = eps;

			vnc.WebSocketEndpoint = new()
			{
				Hostname = eph,
				Port = epp
			};

			vnc.Resume = false;
			_ = vnc.ReconnectAsync().ContinueWith(static (task, state) =>
				{
					if (task.Exception is not null && state is DiscordClient c)
						c.Logger.LogError(task.Exception, "[Voice] ReconnectAsync failed after VOICE_SERVER_UPDATE");
				},
				client,
				TaskScheduler.Default);
		}

		if (this._voiceServerUpdates.ContainsKey(gld.Id))
		{
			this._voiceServerUpdates.TryRemove(gld.Id, out var xe);
			xe?.SetResult(e);
		}

		return Task.CompletedTask;
	}

	private async Task Client_StreamGatewayEvent(DiscordClient client, InternalStreamGatewayEventArgs e)
	{
		var streamKey = (string?)e.Payload["stream_key"];
		if (string.IsNullOrWhiteSpace(streamKey))
			return;

		// The docs describe OP22 as firing STREAM_SERVER_UPDATE, while STREAM_UPDATE carries the stream object's paused flag.
		// Accept the flag from either event for streams this extension is allocating or currently connected to.
		var isTrackedStream = this._streamConnections.ContainsKey(streamKey) || this._streamCreates.ContainsKey(streamKey);
		if (isTrackedStream && (e.EventName is "stream_update" or "stream_server_update") && e.Payload["paused"]?.Type == JTokenType.Boolean)
		{
			var paused = (bool)e.Payload["paused"]!;
			this._streamPauseStates[streamKey] = paused;
			if (this._streamConnections.TryGetValue(streamKey, out var updatedStream))
				await updatedStream.SetStreamPauseStateAsync(paused).ConfigureAwait(false);
		}

		switch (e.EventName)
		{
			case "stream_create":
				if (this._streamCreates.TryGetValue(streamKey, out var createWait))
					createWait.TrySetResult(e.Payload);
				break;

			case "stream_server_update":
				if (e.Payload["endpoint"]?.Type == JTokenType.Null)
				{
					if (this._streamConnections.TryGetValue(streamKey, out var migratingStream))
						await migratingStream.DisconnectForStreamServerReallocationAsync().ConfigureAwait(false);
					break;
				}
				if (this._streamServers.TryGetValue(streamKey, out var serverWait))
					serverWait.TrySetResult(e.Payload);
				if (this._streamConnections.TryGetValue(streamKey, out var activeStream))
				{
					var endpoint = (string?)e.Payload["endpoint"];
					var token = (string?)e.Payload["token"];
					if (endpoint is not null && token is not null)
					{
						activeStream.ServerData = new() { Endpoint = endpoint, Token = token, GuildId = activeStream.ServerData.GuildId };
						var split = endpoint.LastIndexOf(':');
						activeStream.WebSocketEndpoint = split >= 0
							? new() { Hostname = endpoint[..split], Port = int.Parse(endpoint[(split + 1)..], System.Globalization.CultureInfo.InvariantCulture) }
							: new() { Hostname = endpoint, Port = 443 };
						activeStream.Resume = false;
						_ = activeStream.ReconnectAsync().ContinueWith(static (task, state) =>
						{
							if (task.Exception is not null && state is DiscordClient discordClient)
								discordClient.Logger.LogError(task.Exception, "Failed to reconnect stream RTC after STREAM_SERVER_UPDATE");
						}, client, TaskScheduler.Default);
					}
				}
				break;

			case "stream_delete":
				this._streamPauseStates.TryRemove(streamKey, out _);
				var reason = (string?)e.Payload["reason"] ?? "unknown";
				var exception = new InvalidOperationException($"The Discord stream '{streamKey}' ended: {reason}.");
				if (this._streamCreates.TryGetValue(streamKey, out var deletedCreateWait))
					deletedCreateWait.TrySetException(exception);
				if (this._streamServers.TryGetValue(streamKey, out var deletedServerWait))
					deletedServerWait.TrySetException(exception);
				if (this._streamConnections.TryRemove(streamKey, out var removed))
				{
					if (this._streamDisconnectHandlers.TryRemove(streamKey, out var disconnectHandler))
						removed.VoiceDisconnected -= disconnectHandler;
					removed.Dispose();
				}
				break;

			case "stream_update":
				break;
		}

	}
}
