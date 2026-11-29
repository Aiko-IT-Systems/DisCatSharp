using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.Common.Utilities;
using DisCatSharp.Entities;
using DisCatSharp.Enums;
using DisCatSharp.EventArgs;
using DisCatSharp.Lavalink.Bridge;
using DisCatSharp.Lavalink.Entities;
using DisCatSharp.Lavalink.Entities.Websocket;
using DisCatSharp.Lavalink.Enums;
using DisCatSharp.Lavalink.Enums.Websocket;
using DisCatSharp.Lavalink.EventArgs;
using DisCatSharp.Net;
using DisCatSharp.Net.Abstractions;
using DisCatSharp.Net.WebSocket;
using DisCatSharp.Telemetry;
using DisCatSharp.Voice;
using DisCatSharp.Voice.Interfaces;

using Microsoft.Extensions.Logging;

using Newtonsoft.Json.Linq;

using Endpoints = DisCatSharp.Lavalink.Enums.Endpoints;

namespace DisCatSharp.Lavalink;

/// <summary>
///     Defines the event handler for <see cref="LavalinkSessionDisconnectedEventArgs" />.
/// </summary>
/// <param name="node">The node.</param>
internal delegate void SessionDisconnectedEventHandler(LavalinkSession node);

/// <summary>
///     Defines the event handler for <see cref="LavalinkSessionConnectedEventArgs" />.
/// </summary>
/// <param name="node">The node.</param>
internal delegate void SessionConnectedEventHandler(LavalinkSession node);

/// <summary>
///     Represents a <see cref="LavalinkSession" />.
/// </summary>
public sealed class LavalinkSession
{
	/// <summary>
	///     Gets the minimum backoff.
	/// </summary>
	private const int MINIMUM_BACKOFF = 7500;

	/// <summary>
	///     Gets the maximum backoff.
	/// </summary>
	private const int MAXIMUM_BACKOFF = 120000;

	/// <summary>
	///     Triggers when the Lavalink session is connects.
	/// </summary>
	private readonly AsyncEvent<LavalinkSession, LavalinkSessionConnectedEventArgs> _lavalinkSessionConnected;

	/// <summary>
	///     Triggers when the Lavalink session is disconnected.
	/// </summary>
	private readonly AsyncEvent<LavalinkSession, LavalinkSessionDisconnectedEventArgs> _lavalinkSessionDisconnected;

	/// <summary>
	///     Triggers when a socket error occurs in the Lavalink session.
	/// </summary>
	private readonly AsyncEvent<LavalinkSession, SocketErrorEventArgs> _lavalinkSocketError;

	/// <summary>
	///     Triggers when Lavalink stats are received.
	/// </summary>
	private readonly AsyncEvent<LavalinkSession, LavalinkStatsReceivedEventArgs> _statsReceived;

	/// <summary>
	///     Gets the voice server updates.
	/// </summary>
	private readonly ConcurrentDictionary<ulong, TaskCompletionSource<VoiceServerUpdateEventArgs>> _voiceServerUpdates;

	/// <summary>
	///     Gets the voice state updates.
	/// </summary>
	private readonly ConcurrentDictionary<ulong, TaskCompletionSource<VoiceStateUpdateEventArgs>> _voiceStateUpdates;

	/// <summary>
	///     Stores partially received Discord voice-state data until both the state and server halves are available.
	/// </summary>
	private readonly ConcurrentDictionary<ulong, LavalinkVoiceState> _pendingVoiceStates;

	/// <summary>
	///     Triggers when the Lavalink websocket is closed.
	/// </summary>
	private readonly AsyncEvent<LavalinkSession, LavalinkWebsocketClosedEventArgs> _websocketClosed;

	/// <summary>
	///     Triggers when a Lavalink guild player is destroyed.
	/// </summary>
	internal readonly AsyncEvent<LavalinkSession, GuildPlayerDestroyedEventArgs> GuildPlayerDestroyedEvent;

	/// <summary>
	///     Gets the current backoff for reconnecting.
	/// </summary>
	private int _backoff;

	/// <summary>
	///     Whether this <see cref="LavalinkSession" /> is disposed.
	/// </summary>
	private bool _isDisposed;

	/// <summary>
	///     <see cref="TaskCompletionSource" /> for the <see cref="LavalinkConfiguration.SessionId" />.
	/// </summary>
	private TaskCompletionSource<string>? _sessionIdReceived;

	/// <summary>
	///     Gets the web socket.
	/// </summary>
	private IWebSocketClient _webSocket;

	/// <summary>
	///     Gets the internal dictionary of connected players for each guild.
	/// </summary>
	internal ConcurrentDictionary<ulong, LavalinkGuildPlayer> ConnectedPlayersInternal = new();

	/// <summary>
	///     The bridge client for external voice transport, if bridge mode is enabled.
	/// </summary>
	private LavalinkBridgeClient? _bridgeClient;

	/// <summary>
	///     Tracks active <see cref="VoiceConnection" /> instances per guild when in bridge mode.
	/// </summary>
	private readonly ConcurrentDictionary<ulong, VoiceConnection> _bridgeVoiceConnections = new();

	/// <summary>
	///     Whether this session uses bridge mode for voice transport.
	/// </summary>
	internal bool IsBridgeMode => this.Config.Bridge is { EnableExternalVoiceBridge: true };

	/// <summary>
	///     Gets the bridge-mode <see cref="VoiceConnection" /> for the specified guild, if one is active.
	/// </summary>
	/// <param name="guildId">The guild snowflake.</param>
	/// <returns>The <see cref="VoiceConnection" /> when bridge mode is active and the guild is connected; otherwise <see langword="null" />.</returns>
	public VoiceConnection? GetBridgeVoiceConnection(ulong guildId)
		=> this.IsBridgeMode && this._bridgeVoiceConnections.TryGetValue(guildId, out var vc) ? vc : null;

	/// <summary>
	///     Gets the bridge-mode <see cref="IExternalOpusSource" /> for the specified guild, if available.
	///     Use this to feed a <see cref="DisCatSharp.Voice.Entities.VoiceOutputController" /> via
	///     <see cref="DisCatSharp.Voice.Entities.VoiceOutputController.SetMusicSourceAsync" />.
	/// </summary>
	/// <param name="guildId">The guild snowflake.</param>
	/// <returns>The <see cref="IExternalOpusSource" /> when bridge mode is active and the guild has an attached source; otherwise <see langword="null" />.</returns>
	public IExternalOpusSource? GetBridgeOpusSource(ulong guildId)
		=> this.IsBridgeMode && this._bridgeClient is not null ? this._bridgeClient.GetGuildOpusSource(guildId) : null;

	/// <summary>
	///     Rebinds the voice connection for the specified guild to a new Opus source.
	///     Typically used to insert a <see cref="DisCatSharp.Voice.Entities.VoiceOutputController" />
	///     between the bridge source and the voice connection.
	///     The previous binding is cancelled before the new one starts.
	/// </summary>
	/// <param name="guildId">The guild snowflake.</param>
	/// <param name="newSource">The new Opus source to bind (e.g. a <see cref="DisCatSharp.Voice.Entities.VoiceOutputController" />).</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns><see langword="true" /> if the rebind succeeded; <see langword="false" /> if no voice connection exists for this guild.</returns>
	public bool RebindBridgeOpusSource(ulong guildId, IExternalOpusSource newSource, CancellationToken cancellationToken = default)
	{
		if (!this._bridgeVoiceConnections.TryGetValue(guildId, out var voiceConnection))
			return false;

		_ = Task.Run(async () =>
		{
			try
			{
				await voiceConnection.BindExternalOpusSourceAsync(newSource, cancellationToken).ConfigureAwait(false);
			}
			catch (OperationCanceledException)
			{
				// Normal teardown
			}
			catch (Exception ex)
			{
				this.Discord.Logger.LogError(ex, "[Lavalink Bridge] Error in rebind Opus feed for guild {GuildId}", guildId);
			}
		}, cancellationToken);

		return true;
	}

	/// <summary>
	///     Initializes a new instance of the <see cref="LavalinkSession" /> class.
	/// </summary>
	/// <param name="client">The client.</param>
	/// <param name="extension">The extension.</param>
	/// <param name="config">The lavalink configuration.</param>
	internal LavalinkSession(DiscordClient client, LavalinkExtension extension, LavalinkConfiguration config)
	{
		this.Discord = client;
		this.Extension = extension;
		this.Config = new(config);

		if (config.Region != null! && this.Discord.VoiceRegions.Values.Contains(config.Region))
			this.Region = config.Region;

		this._lavalinkSocketError = new("LAVALINK_SOCKET_ERROR", TimeSpan.Zero, this.Discord.EventErrorHandler);
		this._lavalinkSessionDisconnected = new("LAVALINK_SESSION_DISCONNECTED", TimeSpan.Zero, this.Discord.EventErrorHandler);
		this._lavalinkSessionConnected = new("LAVALINK_SESSION_CONNECTED", TimeSpan.Zero, this.Discord.EventErrorHandler);
		this.GuildPlayerDestroyedEvent = new("LAVALINK_PLAYER_DESTROYED", TimeSpan.Zero, this.Discord.EventErrorHandler);
		this._statsReceived = new("LAVALINK_STATS_RECEIVED", TimeSpan.Zero, this.Discord.EventErrorHandler);
		this._websocketClosed = new("LAVALINK_WEBSOCKET_CLOSED", TimeSpan.Zero, this.Discord.EventErrorHandler);

		this._voiceServerUpdates = new();
		this._voiceStateUpdates = new();
		this._pendingVoiceStates = new();
		this.Discord.InternalVoiceStateUpdated.Register(this.Discord_VoiceStateUpdated);
		this.Discord.InternalVoiceServerUpdated.Register(this.Discord_VoiceServerUpdated);
		this.GuildPlayerDestroyed += this.LavalinkGuildPlayerDestroyed;

		this.Rest = new(this.Config, this.Discord);

		Volatile.Write(ref this._isDisposed, false);
	}

	/// <summary>
	///     Gets the remote endpoint of this Lavalink node connection.
	/// </summary>
	public ConnectionEndpoint NodeEndpoint
		=> this.Config.SocketEndpoint;

	/// <summary>
	///     Gets whether the client is connected to Lavalink.
	/// </summary>
	public bool IsConnected => !Volatile.Read(ref this._isDisposed);

	/// <summary>
	///     Gets a dictionary of Lavalink guild connections for this node.
	/// </summary>
	public IReadOnlyDictionary<ulong, LavalinkGuildPlayer> ConnectedPlayers
		=> this.ConnectedPlayersInternal;

	/// <summary>
	///     Gets the REST client for this Lavalink connection.
	/// </summary>
	internal LavalinkRestClient Rest { get; }

	/// <summary>
	///     Gets the Discord client this node connection belongs to.
	/// </summary>
	public DiscordClient Discord { get; }

	/// <summary>
	///     Gets the parent <see cref="LavalinkExtension" />.
	/// </summary>
	internal LavalinkExtension Extension { get; }

	/// <summary>
	///     Gets the <see cref="LavalinkConfiguration" />.
	/// </summary>
	internal LavalinkConfiguration Config { get; }

	/// <summary>
	///     Gets the voice region.
	/// </summary>
	internal DiscordVoiceRegion Region { get; }

	/// <summary>
	///     Gets the current <see cref="LavalinkStats" />.
	/// </summary>
	public LavalinkStats Statistics { get; internal set; }

	/// <summary>
	///     Gets the current <see cref="LavalinkSessionConfiguration" />.
	/// </summary>
	public LavalinkSessionConfiguration Configuration { get; internal set; } = new()
	{
		Resuming = true,
		TimeoutSeconds = 60
	};

	/// <summary>
	///     Triggered whenever Lavalink WebSocket throws an exception.
	/// </summary>
	public event AsyncEventHandler<LavalinkSession, SocketErrorEventArgs> LavalinkSocketErrored
	{
		add => this._lavalinkSocketError.Register(value);
		remove => this._lavalinkSocketError.Unregister(value);
	}

	/// <summary>
	///     Triggered when this session disconnects.
	/// </summary>
	internal event AsyncEventHandler<LavalinkSession, LavalinkSessionDisconnectedEventArgs> LavalinkSessionDisconnected
	{
		add => this._lavalinkSessionDisconnected.Register(value);
		remove => this._lavalinkSessionDisconnected.Unregister(value);
	}

	/// <summary>
	///     Triggered when this session connects.
	/// </summary>
	internal event AsyncEventHandler<LavalinkSession, LavalinkSessionConnectedEventArgs> LavalinkSessionConnected
	{
		add => this._lavalinkSessionConnected.Register(value);
		remove => this._lavalinkSessionConnected.Unregister(value);
	}

	/// <summary>
	///     Triggered when a <see cref="LavalinkStats" /> are received.
	/// </summary>
	public event AsyncEventHandler<LavalinkSession, LavalinkStatsReceivedEventArgs> StatsReceived
	{
		add => this._statsReceived.Register(value);
		remove => this._statsReceived.Unregister(value);
	}

	/// <summary>
	///     Triggered when a <see cref="LavalinkGuildPlayer" /> gets destroyed.
	/// </summary>
	public event AsyncEventHandler<LavalinkSession, GuildPlayerDestroyedEventArgs> GuildPlayerDestroyed
	{
		add => this.GuildPlayerDestroyedEvent.Register(value);
		remove => this.GuildPlayerDestroyedEvent.Unregister(value);
	}

	/// <summary>
	///     Triggered when the websocket to discord gets closed.
	/// </summary>
	public event AsyncEventHandler<LavalinkSession, LavalinkWebsocketClosedEventArgs> WebsocketClosed
	{
		add => this._websocketClosed.Register(value);
		remove => this._websocketClosed.Unregister(value);
	}

	/// <summary>
	///     Fires when a <see cref="LavalinkSession" /> disconnected.
	/// </summary>
	internal event SessionDisconnectedEventHandler SessionDisconnected;

	/// <summary>
	///     Fires when a <see cref="LavalinkSession" /> disconnected.
	/// </summary>
	internal event SessionConnectedEventHandler SessionConnected;

	/// <summary>
	///     Gets the lavalink server information.
	/// </summary>
	/// <returns>A <see cref="LavalinkInfo" /> object.</returns>
	/// <param name="cancellationToken">The cancellation token.</param>
	public async Task<LavalinkInfo> GetLavalinkInfoAsync(CancellationToken cancellationToken = default)
		=> await this.Rest.GetInfoAsync(cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Gets the lavalink server version
	/// </summary>
	/// <returns>The version <see langword="string" />.</returns>
	/// <param name="cancellationToken">The cancellation token.</param>
	public async Task<string> GetLavalinkVersionAsync(CancellationToken cancellationToken = default)
	{
		var versionInfo = await this.Rest.GetVersionAsync(cancellationToken).ConfigureAwait(false);
		return versionInfo.Headers.TryGetValues("Lavalink-Api-Version", out var headerValues)
			? headerValues.First()
			: versionInfo.Response!;
	}

	/// <summary>
	///     Gets the lavalink server statistics.
	/// </summary>
	/// <returns>A <see cref="LavalinkStats" /> object.</returns>
	/// <param name="cancellationToken">The cancellation token.</param>
	public async Task<LavalinkStats> GetLavalinkStatsAsync(CancellationToken cancellationToken = default)
	{
		var stats = await this.Rest.GetStatsAsync(cancellationToken).ConfigureAwait(false);
		this.Statistics = new(stats, this.Statistics);
		return this.Statistics;
	}

	/// <summary>
	///     Destroys the current session, disconnecting all players.
	/// </summary>
	/// <param name="cancellationToken">The cancellation token.</param>
	public async Task DestroyAsync(CancellationToken cancellationToken = default)
	{
		await this.DestroyGuildPlayersAsync(cancellationToken).ConfigureAwait(false);
		Volatile.Write(ref this._isDisposed, true);

		if (this._bridgeClient is not null)
		{
			await this._bridgeClient.DisposeAsync().ConfigureAwait(false);
			this._bridgeClient = null;
		}

		await this._webSocket.DisconnectAsync(1000, "Shutting down Lavalink Session").ConfigureAwait(false);
	}

	/// <summary>
	///     Destroys all players.
	/// </summary>
	/// <param name="cancellationToken">The cancellation token.</param>
	public async Task DestroyGuildPlayersAsync(CancellationToken cancellationToken = default)
	{
		if (!this.ConnectedPlayersInternal.IsEmpty)
			foreach (var player in this.ConnectedPlayersInternal.Values)
				await player.DisconnectAsync(cancellationToken).ConfigureAwait(false);
		this.ConnectedPlayersInternal.Clear();
	}

	/// <summary>
	///     Fires when a <see cref="LavalinkGuildPlayer" /> was destroyed.
	/// </summary>
	/// <param name="sender">The lavalink session.</param>
	/// <param name="args">The guild player destroyed event args containing the destroyed <see cref="LavalinkGuildPlayer" />.</param>
	private async Task LavalinkGuildPlayerDestroyed(LavalinkSession sender, GuildPlayerDestroyedEventArgs args)
	{
		var guildId = args.Player.GuildId;
		this._pendingVoiceStates.TryRemove(guildId, out _);
		this.ConnectedPlayersInternal.Remove(guildId, out _);

		if (this.IsBridgeMode)
			await this.DisconnectBridgeGuildAsync(guildId).ConfigureAwait(false);

		args.Handled = false;
	}

	/// <summary>
	///     Connects to a <see cref="DiscordChannel" />.
	/// </summary>
	/// <param name="channel">The channel to join.</param>
	/// <param name="deafened">Whether to join the channel deafened.</param>
	/// <param name="muted">Whether to join the channel muted.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>The created <see cref="LavalinkGuildPlayer" />.</returns>
	/// <exception cref="ArgumentException"></exception>
	public async Task<LavalinkGuildPlayer> ConnectAsync(DiscordChannel channel, bool deafened = true, bool muted = false, CancellationToken cancellationToken = default)
	{
		if (this.ConnectedPlayersInternal.TryGetValue(channel.Guild.Id, out var connectedGuild))
			return connectedGuild;

		if (channel.Guild == null! || (channel.Type != ChannelType.Voice && channel.Type != ChannelType.Stage))
			throw new ArgumentException("Invalid channel specified.", nameof(channel));

		if (this.IsBridgeMode)
			return await this.ConnectBridgeAsync(channel, deafened, muted, cancellationToken).ConfigureAwait(false);

		var vstut = new TaskCompletionSource<VoiceStateUpdateEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
		var vsrut = new TaskCompletionSource<VoiceServerUpdateEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
		this._voiceStateUpdates[channel.Guild.Id] = vstut;
		this._voiceServerUpdates[channel.Guild.Id] = vsrut;

		var vsd = new DiscordDispatchPayload
		{
			OpCode = 4,
			Payload = new VoiceStateUpdatePayload
			{
				GuildId = channel.Guild.Id,
				ChannelId = channel.Id,
				Deafened = deafened,
				Muted = muted
			}
		};
		await this.Rest.CreatePlayerAsync(this.Config.SessionId!, channel.Guild.Id, this.Config.DefaultVolume, cancellationToken).ConfigureAwait(false);
		await this.Discord.WsSendAsync(LavalinkJson.SerializeObject(vsd)).ConfigureAwait(false); // Send voice dispatch to trigger voice state & voice server update
		var vst = await vstut.Task.ConfigureAwait(false); // Wait for voice state update to get session_id
		var vsr = await vsrut.Task.ConfigureAwait(false); // Wait for voice server update to get token, guild_id & endpoint

		var voiceState = new LavalinkVoiceState
		{
			Endpoint = vsr.Endpoint,
			Token = vsr.VoiceToken,
			SessionId = vst.SessionId,
			ChannelId = channel.Id
		};
		await this.Rest.UpdatePlayerVoiceStateAsync(this.Config.SessionId!, channel.Guild.Id, voiceState, cancellationToken)
			.ConfigureAwait(false);
		var player = await this.Rest.GetPlayerAsync(this.Config.SessionId!, channel.Guild.Id, cancellationToken).ConfigureAwait(false);

		var con = new LavalinkGuildPlayer(this, channel.Guild.Id, player)
		{
			ChannelId = channel.Id
		};
		this.ConnectedPlayersInternal[channel.Guild.Id] = con;

		return con;
	}

	/// <summary>
	///     Connects to a voice channel using bridge mode.
	///     In bridge mode, DisCatSharp.Voice handles Discord voice transport (RTP, DAVE E2EE, AEAD, UDP)
	///     and receives Opus frames from Lavalink via the bridge WebSocket.
	/// </summary>
	/// <param name="channel">The channel to join.</param>
	/// <param name="deafened">Whether to join the channel deafened.</param>
	/// <param name="muted">Whether to join the channel muted.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>The created <see cref="LavalinkGuildPlayer" />.</returns>
	private async Task<LavalinkGuildPlayer> ConnectBridgeAsync(DiscordChannel channel, bool deafened, bool muted, CancellationToken cancellationToken)
	{
		var guildId = channel.Guild.Id;
		var bridgeConfig = this.Config.Bridge!;

		// Ensure VoiceExtension is registered on the client
		var voiceExt = this.Discord.GetExtension<VoiceExtension>()
			?? throw new InvalidOperationException(
				"Bridge mode requires DisCatSharp.Voice to be registered. Call UseVoice() on your DiscordClient first.");

		// Create Lavalink player via REST (audio decoding only, no voice transport)
		await this.Rest.CreatePlayerAsync(this.Config.SessionId!, guildId, this.Config.DefaultVolume, cancellationToken).ConfigureAwait(false);

		// Ensure bridge client is connected
		await this.EnsureBridgeClientConnectedAsync(bridgeConfig, cancellationToken).ConfigureAwait(false);

		// Use VoiceExtension to join the channel — this handles Discord voice gateway + UDP
		var voiceConnection = await voiceExt.ConnectAsync(channel, muted, deafened).ConfigureAwait(false);
		this._bridgeVoiceConnections[guildId] = voiceConnection;

		// Get the guild's Opus source from the bridge client and bind to the voice connection
		var opusSource = this._bridgeClient!.GetGuildOpusSource(guildId);
		_ = Task.Run(async () =>
		{
			try
			{
				await voiceConnection.BindExternalOpusSourceAsync(opusSource, cancellationToken).ConfigureAwait(false);
			}
			catch (OperationCanceledException)
			{
				// Normal teardown
			}
			catch (Exception ex)
			{
				this.Discord.Logger.LogError(ex, "[Lavalink Bridge] Error in Opus feed for guild {GuildId}", guildId);
			}
		}, cancellationToken);

		var player = await this.Rest.GetPlayerAsync(this.Config.SessionId!, guildId, cancellationToken).ConfigureAwait(false);

		var con = new LavalinkGuildPlayer(this, guildId, player)
		{
			ChannelId = channel.Id
		};
		this.ConnectedPlayersInternal[guildId] = con;

		this.Discord.Logger.LogInformation("[Lavalink Bridge] Connected guild {GuildId} via voice bridge", guildId);
		return con;
	}

	/// <summary>
	///     Ensures the bridge client is connected, creating it if necessary.
	/// </summary>
	private async Task EnsureBridgeClientConnectedAsync(LavalinkBridgeConfiguration config, CancellationToken cancellationToken)
	{
		if (this._bridgeClient is not null)
			return;

		var client = new LavalinkBridgeClient(config, this.Discord.Logger);
		await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
		this._bridgeClient = client;
	}

	/// <summary>
	///     Disconnects a guild's bridge voice connection and detaches the bridge Opus source.
	/// </summary>
	/// <param name="guildId">The guild ID to disconnect.</param>
	internal async Task DisconnectBridgeGuildAsync(ulong guildId)
	{
		this._bridgeClient?.DetachGuild(guildId);

		if (this._bridgeVoiceConnections.TryRemove(guildId, out var voiceConnection))
			voiceConnection.Disconnect();

		await Task.CompletedTask.ConfigureAwait(false);
	}

	/// <summary>
	///     Configures the current lavalink session.
	/// </summary>
	/// <param name="config">The config update to set.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>The updated session.</returns>
	public async Task<LavalinkSession> ConfigureAsync(LavalinkSessionConfiguration config, CancellationToken cancellationToken = default)
	{
		var newConfig = await this.Rest.UpdateSessionAsync(this.Config.SessionId!, config, cancellationToken).ConfigureAwait(false);
		this.Configuration = newConfig;
		return this;
	}

	/// <summary>
	///     Gets the guild player attached to <paramref name="guild" />.
	/// </summary>
	/// <param name="guild">The guild to get the player for.</param>
	/// <returns>The found player or <see langword="null" />.</returns>
	public LavalinkGuildPlayer? GetGuildPlayer(DiscordGuild guild)
		=> this.ConnectedPlayersInternal.TryGetValue(guild.Id, out var lgp) && lgp.IsConnected
			? lgp
			: null;

	/// <summary>
	///     Gets all guild players.
	/// </summary>
	/// <returns>The found players or <see langword="null" />.</returns>
	public IReadOnlyList<LavalinkGuildPlayer>? GetGuildPlayersAsync()
		=> !this.ConnectedPlayersInternal.IsEmpty
			? this.ConnectedPlayersInternal.Values.ToList()
			: null;

	/// <summary>
	///     Gets the lavalink player attached to <paramref name="guild" />.
	///     <para>Use <see cref="GetGuildPlayer" /> if you want to interact with the actual player.</para>
	/// </summary>
	/// <param name="guild">The guild to get the player for.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>The found player or <see langword="null" />.</returns>
	public async Task<LavalinkPlayer> GetPlayerAsync(DiscordGuild guild, CancellationToken cancellationToken = default)
		=> await this.Rest.GetPlayerAsync(this.Config.SessionId!, guild.Id, cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Gets all lavalink players.
	///     <para>Use <see cref="GetGuildPlayersAsync" /> if you want to interact with the actual players.</para>
	/// </summary>
	/// <returns>The found players or <see langword="null" />.</returns>
	/// <param name="cancellationToken">The cancellation token.</param>
	public async Task<IReadOnlyList<LavalinkPlayer>> GetPlayersAsync(CancellationToken cancellationToken = default)
		=> await this.Rest.GetPlayersAsync(this.Config.SessionId!, cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Decodes encoded <see cref="LavalinkTrack" />s.
	///     <para>Might not work with pre 3.0 tracks.</para>
	/// </summary>
	/// <param name="tracks">The tracks to decode.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>A <see cref="List{T}" /> of decoded <see cref="LavalinkTrack" />s.</returns>
	public async Task<IReadOnlyList<LavalinkTrack>> DecodeTracksAsync(IEnumerable<string> tracks, CancellationToken cancellationToken = default)
		=> await this.Rest.DecodeTracksAsync(tracks, cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Decodes an encoded <see cref="LavalinkTrack" />.
	///     <para>Might not work with pre 3.0 tracks.</para>
	/// </summary>
	/// <param name="track">The track to decode.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>The decoded <see cref="LavalinkTrack" />.</returns>
	public async Task<LavalinkTrack> DecodeTrackAsync(string track, CancellationToken cancellationToken = default)
		=> await this.Rest.DecodeTrackAsync(track, cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Loads tracks by <paramref name="identifier" />.
	///     Returns a dynamic object you have to parse with (Type)Result.
	/// </summary>
	/// <param name="identifier">The identifier to load.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>A track loading result.</returns>
	public async Task<LavalinkTrackLoadingResult> LoadTracksAsync(string identifier, CancellationToken cancellationToken = default)
		=> await this.Rest.LoadTracksAsync(identifier, cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Gets the lyrics for a track.
	/// </summary>
	/// <param name="track">The track to fetch the lyrics for.</param>
	/// <param name="skipTrackSource">Whether to skip the current track source and fetch from highest priority source.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>The <see cref="LavalinkLyricsResult" /> or <see langword="null" />.</returns>
	public async Task<LavalinkLyricsResult?> GetLyricsAsync(LavalinkTrack track, bool skipTrackSource = false, CancellationToken cancellationToken = default)
		=> await this.Rest.GetLyricsAsync(track.Encoded, skipTrackSource, cancellationToken: cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Gets the lyrics for a currently playing track.
	/// </summary>
	/// <param name="sessionId">The session id a player is associated with.</param>
	/// <param name="guildId">The guild id a player is associated with.</param>
	/// <param name="skipTrackSource">Whether to skip the current track source and fetch from highest priority source.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>The <see cref="LavalinkLyricsResult" /> or <see langword="null" />.</returns>
	public async Task<LavalinkLyricsResult?> GetLyricsForCurrentTrackAsync(string sessionId, ulong guildId, bool skipTrackSource, CancellationToken cancellationToken = default)
		=> await this.Rest.GetLyricsForCurrentTrackAsync(sessionId, guildId, skipTrackSource, cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Loads tracks by <paramref name="identifier" />.
	///     Returns a dynamic object you have to parse with (Type)Result.
	/// </summary>
	/// <param name="searchType">The search type to use. Some types need additional setup.</param>
	/// <param name="identifier">The identifier to load.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>A track loading result.</returns>
	public async Task<LavalinkTrackLoadingResult> LoadTracksAsync(LavalinkSearchType searchType, string identifier, CancellationToken cancellationToken = default)
	{
		var type = searchType switch
		{
			LavalinkSearchType.Youtube => "ytsearch:",
			LavalinkSearchType.SoundCloud => "scsearch:",
			LavalinkSearchType.AppleMusic => "amsearch:",
			LavalinkSearchType.Deezer => "dzsearch:",
			LavalinkSearchType.DeezerISrc => "dzisrc:",
			LavalinkSearchType.YandexMusic => "ymsearch:",
			LavalinkSearchType.Spotify => "spsearch:",
			LavalinkSearchType.SpotifyRec => "sprec:",
			LavalinkSearchType.Plain => string.Empty,
			_ => throw new ArgumentOutOfRangeException(nameof(searchType), searchType, "Invalid search type.")
		};
		return await this.LoadTracksAsync($"{type}{identifier}", cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	///     Establishes a connection to the lavalink server.
	/// </summary>
	/// <exception cref="InvalidOperationException">Thrown when the <see cref="DiscordClient" /> is not fully initialized.</exception>
	internal async Task EstablishConnectionAsync()
	{
		if (this.Discord.CurrentUser?.Id == null)
			throw new InvalidOperationException("This operation requires the Discord client to be fully initialized.");

		this._webSocket = this.Discord.Configuration.Gateway.WebSocketClientFactory(this.Discord.Configuration.Proxy, this.Discord.ServiceProvider);
		this._webSocket.Connected += this.Lavalink_WebSocket_Connected;
		this._webSocket.Disconnected += this.Lavalink_WebSocket_Disconnected;
		this._webSocket.ExceptionThrown += this.Lavalink_WebSocket_ExceptionThrown;
		this._webSocket.MessageReceived += this.Lavalink_WebSocket_MessageReceived;

		this._webSocket.AddDefaultHeader(CommonHeaders.AUTHORIZATION, this.Config.Password);
		this._webSocket.AddDefaultHeader("Num-Shards", this.Discord.ShardCount.ToString(CultureInfo.InvariantCulture));
		this._webSocket.AddDefaultHeader("User-Id", this.Discord.CurrentUser.Id.ToString(CultureInfo.InvariantCulture));
		this._webSocket.AddDefaultHeader("Client-Name", $"DisCatSharp.Lavalink/{this.Discord.VersionString}");

		do
		{
			if (this.Config.SessionId != null && !this._webSocket.DefaultHeaders.ContainsKey("Session-Id"))
				this._webSocket.AddDefaultHeader("Session-Id", this.Config.SessionId);
			else if (this.Config.SessionId != null)
			{
				this._webSocket.RemoveDefaultHeader("Session-Id");
				this._webSocket.AddDefaultHeader("Session-Id", this.Config.SessionId);
			}

			try
			{
				var sessionIdReceived = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
				this._sessionIdReceived = sessionIdReceived;

				if (this._backoff != 0)
				{
					await Task.Delay(this._backoff).ConfigureAwait(false);
					this._backoff = Math.Min(this._backoff * 2, MAXIMUM_BACKOFF);
				}
				else
					this._backoff = MINIMUM_BACKOFF;

				await this._webSocket.ConnectAsync(new($"{this.Config.SocketEndpoint.ToWebSocketString()}{Endpoints.V4}{Endpoints.WEBSOCKET}")).ConfigureAwait(false);

				var sessionId = await sessionIdReceived.Task.ConfigureAwait(false);
				this.Config.SessionId = sessionId;
				this._sessionIdReceived = null;
				break;
			}
			catch (PlatformNotSupportedException)
			{
				this._sessionIdReceived = null;
				throw;
			}
			catch (NotImplementedException)
			{
				this._sessionIdReceived = null;
				throw;
			}
			catch (Exception ex)
			{
				this._sessionIdReceived = null;
				this.Discord.DiagnosticsSink.CaptureException("DisCatSharp.Lavalink", ex, tags: new Dictionary<string, string>
				{
					[DiagnosticTags.ErrorOrigin] = DiagnosticTags.OriginUpstream,
					[DiagnosticTags.UpstreamService] = "lavalink"
				});
				if (!this.Config.SocketAutoReconnect || this._backoff == MAXIMUM_BACKOFF)
				{
					this.Discord.Logger.LogCritical(LavalinkEvents.LavalinkConnectionError, ex, "Failed to connect to Lavalink .-.");
					throw;
				}

				this.Discord.Logger.LogCritical(LavalinkEvents.LavalinkConnectionError, ex, "Failed to connect to Lavalink, retrying in {count} ms.", this._backoff);
			}
		}
		while (this.Config.SocketAutoReconnect);

		Volatile.Write(ref this._isDisposed, false);
	}

	/// <summary>
	///     Handles WebSocket messages from Lavalink.
	/// </summary>
	/// <param name="client">The websocket client.</param>
	/// <param name="args">The event args.</param>
	private Task Lavalink_WebSocket_MessageReceived(IWebSocketClient client, SocketMessageEventArgs args)
	{
		if (args is not SocketTextMessageEventArgs et)
		{
			this.Discord.Logger.LogCritical(LavalinkEvents.LavalinkConnectionError, "Lavalink sent binary data O.o - unable to process");
			return Task.CompletedTask;
		}

		_ = Task.Run(async () =>
		{
			try
			{
				var json = et.Message;
				var jsonData = JObject.Parse(json);
				var op = jsonData["op"]!.ToObject<OpType>();

				this.Discord.DiagnosticsSink.AddBreadcrumb("DisCatSharp.Lavalink", "lavalink.ws", $"Received Lavalink OP: {op}", data: new Dictionary<string, string> { ["op"] = op.ToString() });

				switch (op)
				{
					case OpType.Ready:
					{
						this.Discord.Logger.LogTrace(LavalinkEvents.LavalinkWsRx, null,
							"Received Lavalink Ready OP: {data}", json);
						var ready = LavalinkJson.DeserializeObject<ReadyOp>(json)!;
						if (this._sessionIdReceived is not null)
							this._sessionIdReceived.TrySetResult(ready.SessionId);
						else
							this.Config.SessionId = ready.SessionId;
						if (ready.Resumed)
							this.Discord.Logger.LogInformation(LavalinkEvents.LavalinkSessionConnected, null,
								"Lavalink session {sessionId} resumed", ready.SessionId);
						break;
					}
					case OpType.PlayerUpdate:
					{
						this.Discord.Logger.LogTrace(LavalinkEvents.LavalinkWsRx, null,
							"Received Lavalink Player Update OP: {data}", json);
						var playerUpdate = LavalinkJson.DeserializeObject<PlayerUpdateOp>(json)!;
						if (this.ConnectedPlayersInternal.TryGetValue(playerUpdate.GuildId, out var value))
						{
							value.Player.PlayerState = playerUpdate.State;
							await value.StateUpdatedEvent.InvokeAsync(value, new(this.Discord, playerUpdate.State)).ConfigureAwait(false);
						}

						break;
					}
					case OpType.Stats:
						this.Discord.Logger.LogTrace(LavalinkEvents.LavalinkWsRx, null,
							"Received Lavalink Stats OP: {data}", json);
						var stats = LavalinkJson.DeserializeObject<StatsOp>(json!)!;
						this.Statistics = new(stats);
						await this._statsReceived.InvokeAsync(this, new(this.Discord, this.Statistics)).ConfigureAwait(false);
						break;
					case OpType.Event:
						this.Discord.Logger.LogTrace(LavalinkEvents.LavalinkWsRx, null,
							"Received Lavalink Event OP: {data}", json);
						var eventOp = LavalinkJson.DeserializeObject<EventOp>(json!)!;

						LavalinkGuildPlayer? player = null;

						if (!string.IsNullOrEmpty(eventOp.GuildId) &&
							this.ConnectedPlayersInternal.TryGetValue(Convert.ToUInt64(eventOp.GuildId),
								out var eventPlayer))
							player = eventPlayer;
						switch (eventOp.Type)
						{
							case EventOpType.TrackStartEvent:
								var startEvent = LavalinkJson.DeserializeObject<TrackStartEvent>(json!)!;
								if (player != null)
									await player.TrackStartedEvent.InvokeAsync(player, new(this.Discord, startEvent)).ConfigureAwait(false);
								break;
							case EventOpType.TrackEndEvent:
								var endEvent = LavalinkJson.DeserializeObject<TrackEndEvent>(json!)!;
								if (player != null)
									await player.TrackEndedEvent.InvokeAsync(player, new(this.Discord, endEvent)).ConfigureAwait(false);
								break;
							case EventOpType.TrackStuckEvent:
								var stuckEvent = LavalinkJson.DeserializeObject<TrackStuckEvent>(json!)!;
								if (player != null)
									await player.TrackStuckEvent.InvokeAsync(player, new(this.Discord, stuckEvent)).ConfigureAwait(false);
								break;
							case EventOpType.TrackExceptionEvent:
								var exceptionEvent = LavalinkJson.DeserializeObject<TrackExceptionEvent>(json!)!;
								if (player != null)
									await player.TrackExceptionEvent.InvokeAsync(player,
										new(this.Discord, exceptionEvent)).ConfigureAwait(false);
								break;
							case EventOpType.WebsocketClosedEvent:
								var websocketClosedEvent = LavalinkJson.DeserializeObject<WebSocketClosedEvent>(json!)!;
								await this._websocketClosed.InvokeAsync(this, new(this.Discord, websocketClosedEvent)).ConfigureAwait(false);
								break;
							default:
								var ex = new InvalidDataException("Lavalink send an unknown up");
								this.Discord.Logger.LogTrace(LavalinkEvents.LavalinkWsException, ex,
									"Wtf QwQ? Received unknown Lavalink Event OP type: {type}", eventOp.Type);
								throw ex;
						}

						break;
					default:
					{
						var ex = new InvalidDataException("Lavalink send an unknown up");
						this.Discord.Logger.LogTrace(LavalinkEvents.LavalinkWsException, ex,
							"Tf O.o? Received unknown Lavalink OP: {data}", json);
						throw ex;
					}
				}
			}
			catch (Exception ex)
			{
				this.Discord.DiagnosticsSink.CaptureException("DisCatSharp.Lavalink", ex, tags: new Dictionary<string, string>
				{
					[DiagnosticTags.ErrorOrigin] = DiagnosticTags.OriginUpstream,
					[DiagnosticTags.UpstreamService] = "lavalink"
				});
				this.Discord.Logger.LogDebug("{message}", ex.Message);
				this.Discord.Logger.LogDebug("{stacktrace}", ex.StackTrace);
			}
		});
		args.Handled = true;
		return Task.CompletedTask;
	}

	/// <summary>
	///     Handles exceptions thrown by the websocket.
	/// </summary>
	/// <param name="client">The websocket client.</param>
	/// <param name="args">The event args.</param>
	private Task Lavalink_WebSocket_ExceptionThrown(IWebSocketClient client, SocketErrorEventArgs args)
		=> this._lavalinkSocketError.InvokeAsync(this, new(client.ServiceProvider)
		{
			Exception = args.Exception
		});

	/// <summary>
	///     Handles the event when the websocket disconnected.
	/// </summary>
	/// <param name="client">The websocket client.</param>
	/// <param name="args">The event args.</param>
	private async Task Lavalink_WebSocket_Disconnected(IWebSocketClient client, SocketCloseEventArgs args)
	{
		if (this.IsConnected && args.CloseCode != 1001 && args.CloseCode != -1)
		{
			this.Discord.Logger.LogWarning(LavalinkEvents.LavalinkSessionConnectionClosed, "Connection broken :/ ({code}, '{message}'), reconnecting", args.CloseCode, args.CloseMessage);
			await this._lavalinkSessionDisconnected.InvokeAsync(this, new(this, false)).ConfigureAwait(false);

			if (this.Config.SocketAutoReconnect)
				_ = Task.Run(this.EstablishConnectionAsync);
		}
		else if (args.CloseCode != 1001 && args.CloseCode != -1)
		{
			this.Discord.Logger.LogInformation(LavalinkEvents.LavalinkSessionConnectionClosed, "Connection closed ({code}, '{message}')", args.CloseCode, args.CloseMessage);
			this.SessionDisconnected?.Invoke(this);
			await this._lavalinkSessionDisconnected.InvokeAsync(this, new(this, true)).ConfigureAwait(false);
		}
		else
		{
			Volatile.Write(ref this._isDisposed, true);
			this.Discord.Logger.LogWarning(LavalinkEvents.LavalinkSessionConnectionClosed, "Lavalink died QwQ");
			foreach (var kvp in this.ConnectedPlayersInternal)
			{
				await kvp.Value.DisconnectVoiceAsync().ConfigureAwait(false);
				_ = Task.Run(async () => await this.GuildPlayerDestroyedEvent.InvokeAsync(this, new(kvp.Value)).ConfigureAwait(false));
				_ = this.ConnectedPlayersInternal.TryRemove(kvp.Key, out _);
			}

			this.SessionDisconnected?.Invoke(this);
			await this._lavalinkSessionDisconnected.InvokeAsync(this, new(this, false)).ConfigureAwait(false);

			if (this.Config.SocketAutoReconnect)
				await this.EstablishConnectionAsync().ConfigureAwait(false);
		}

		args.Handled = true;
	}

	/// <summary>
	///     Handles the event when the websocket connected.
	/// </summary>
	/// <param name="client">The websocket client.</param>
	/// <param name="args">The event args.</param>
	private async Task Lavalink_WebSocket_Connected(IWebSocketClient client, SocketEventArgs args)
	{
		this.Discord.Logger.LogDebug(LavalinkEvents.LavalinkSessionConnected, "Connection to Lavalink established UwU");
		this._backoff = 0;
		args.Handled = true;
		this.SessionConnected?.Invoke(this);
		await this._lavalinkSessionConnected.InvokeAsync(this, new(this)).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles when discord fires a voice state update.
	/// </summary>
	/// <param name="client">The websocket client.</param>
	/// <param name="args">The event args.</param>
	private Task Discord_VoiceStateUpdated(DiscordClient client, VoiceStateUpdateEventArgs args)
	{
		var gld = args.Guild;
		if (gld == null!)
			return Task.CompletedTask;

		if (args.User == null!)
			return Task.CompletedTask;

		if (args.User.Id != this.Discord.CurrentUser.Id)
			return Task.CompletedTask;

		if (args.After.Channel == null! && this.IsConnected && this.ConnectedPlayersInternal.TryGetValue(gld.Id, out var dGuildPlayer))
			_ = Task.Run(async () =>
			{
				await Task.Delay(this.Config.WebSocketCloseTimeout).ConfigureAwait(false);
				await this.Rest.DestroyPlayerAsync(this.Config.SessionId!, dGuildPlayer.GuildId).ConfigureAwait(false);
				this._pendingVoiceStates.TryRemove(gld.Id, out _);
				_ = Task.Run(async () =>
				{
					if (this.ConnectedPlayersInternal.TryRemove(gld.Id, out _))
						await this.GuildPlayerDestroyedEvent.InvokeAsync(this, new(dGuildPlayer)).ConfigureAwait(false);
				});
			});
		else if (!string.IsNullOrWhiteSpace(args.SessionId) && this.ConnectedPlayersInternal.TryGetValue(gld.Id, out var guildPlayer))
			_ = Task.Run(async () =>
			{
				var state = this.MergePendingVoiceState(
					guildPlayer.GuildId,
					currentState =>
					{
						currentState.Endpoint ??= guildPlayer.Player.VoiceState.Endpoint;
						currentState.Token ??= guildPlayer.Player.VoiceState.Token;
						currentState.SessionId = args.After.SessionId;
						currentState.ChannelId = args.After.ChannelId ?? guildPlayer.ChannelId;
					});

				await this.TryApplyVoiceStateUpdateAsync(guildPlayer, state).ConfigureAwait(false);
				this.ConnectedPlayersInternal[gld.Id].ChannelId = args.After?.ChannelId ?? guildPlayer.ChannelId;
			});

		var hasChannel = args.Channel != null! || args.After?.ChannelId.HasValue == true;

		if (!string.IsNullOrWhiteSpace(args.SessionId) && hasChannel && this._voiceStateUpdates.TryRemove(gld.Id, out var xe))
			xe.SetResult(args);

		return Task.CompletedTask;
	}

	/// <summary>
	///     Handles when discord fires a voice server update.
	/// </summary>
	/// <param name="client">The websocket client.</param>
	/// <param name="args">The event args.</param>
	private Task Discord_VoiceServerUpdated(DiscordClient client, VoiceServerUpdateEventArgs args)
	{
		var gld = args.Guild;
		if (gld == null!)
			return Task.CompletedTask;

		var hadGuildPlayer = this.ConnectedPlayersInternal.TryGetValue(args.Guild.Id, out var guildPlayer);

		if (hadGuildPlayer)
			_ = Task.Run(async () =>
			{
				var state = this.MergePendingVoiceState(
					guildPlayer.GuildId,
					currentState =>
					{
						currentState.Endpoint = args.Endpoint;
						currentState.Token = args.VoiceToken;
						currentState.SessionId ??= guildPlayer.Player.VoiceState.SessionId;
						currentState.ChannelId ??= guildPlayer.ChannelId;
					});

				await this.TryApplyVoiceStateUpdateAsync(guildPlayer, state).ConfigureAwait(false);
			});

		if (this._voiceServerUpdates.TryRemove(gld.Id, out var xe))
			xe.SetResult(args);

		return Task.CompletedTask;
	}

	/// <summary>
	///     Merges newly received Discord voice-state data into the per-guild pending state cache.
	/// </summary>
	/// <param name="guildId">The guild id whose pending voice state is being updated.</param>
	/// <param name="updateAction">The mutation that applies the newly received event data.</param>
	/// <returns>The merged voice state snapshot.</returns>
	private LavalinkVoiceState MergePendingVoiceState(ulong guildId, Action<LavalinkVoiceState> updateAction)
	{
		var state = this._pendingVoiceStates.AddOrUpdate(
			guildId,
			_ => new(),
			(_, currentState) => currentState);

		lock (state)
		{
			updateAction(state);
			return new LavalinkVoiceState
			{
				Endpoint = state.Endpoint,
				Token = state.Token,
				SessionId = state.SessionId,
				ChannelId = state.ChannelId
			};
		}
	}

	/// <summary>
	///     Applies a merged voice-state update to Lavalink only when all required fields are available.
	/// </summary>
	/// <param name="guildPlayer">The guild player whose voice state is being refreshed.</param>
	/// <param name="state">The merged voice-state snapshot.</param>
	/// <returns>A task representing the asynchronous update operation.</returns>
	private async Task TryApplyVoiceStateUpdateAsync(LavalinkGuildPlayer guildPlayer, LavalinkVoiceState state)
	{
		if (!this.IsVoiceStateComplete(state))
			return;
		await this.Rest.UpdatePlayerVoiceStateAsync(this.Config.SessionId!, guildPlayer.GuildId, state).ConfigureAwait(false);
		guildPlayer.UpdateVoiceState(state);
		this._pendingVoiceStates.TryRemove(guildPlayer.GuildId, out _);
	}

	/// <summary>
	///     Determines whether a merged Discord voice-state snapshot contains the full set of values Lavalink requires.
	/// </summary>
	/// <param name="state">The voice-state snapshot to validate.</param>
	/// <returns><see langword="true" /> when the snapshot is complete; otherwise <see langword="false" />.</returns>
	private bool IsVoiceStateComplete(LavalinkVoiceState state)
		=> !string.IsNullOrWhiteSpace(state.Token)
			&& !string.IsNullOrWhiteSpace(state.Endpoint)
			&& !string.IsNullOrWhiteSpace(state.SessionId)
			&& state.ChannelId.HasValue;
}
