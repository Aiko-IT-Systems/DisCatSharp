using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

using DisCatSharp.Common.Utilities;
using DisCatSharp.Entities;
using DisCatSharp.Enums;
using DisCatSharp.EventArgs;
using DisCatSharp.Net;
using DisCatSharp.Net.Udp;
using DisCatSharp.Net.WebSocket;
using DisCatSharp.Voice.Codec;
using DisCatSharp.Voice.Entities;
using DisCatSharp.Voice.Entities.Dave;
using DisCatSharp.Voice.Enums;
using DisCatSharp.Voice.Enums.Dave;
using DisCatSharp.Voice.Enums.Interop;
using DisCatSharp.Voice.EventArgs;
using DisCatSharp.Voice.Interfaces;
using DisCatSharp.Voice.Logging;
using DisCatSharp.Voice.Interop.Dave;
using DisCatSharp.Voice.Payloads;

using Microsoft.Extensions.Logging;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DisCatSharp.Voice;

internal delegate Task VoiceDisconnectedEventHandler(DiscordGuild guild);

/// <summary>
///     Voice connection to a voice channel.
/// </summary>
public sealed class VoiceConnection : IDisposable
{
	/// <summary>
	///     Gets the configuration.
	/// </summary>
	private readonly VoiceConfiguration _configuration;

	/// <summary>
	///     Server-assigned local camera SSRCs indexed by the offered simulcast RID.
	/// </summary>
	private readonly Dictionary<string, VoiceMediaStreamPayload> _localVideoStreams = new(StringComparer.Ordinal);

	/// <summary>
	///     Simulcast RIDs currently announced as active to the voice gateway.
	/// </summary>
	private readonly HashSet<string> _activeVideoRids = new(StringComparer.Ordinal);

	/// <summary>Video layers that were active before the owner paused the stream.</summary>
	private HashSet<string>? _videoRidsBeforeStreamPause;

	/// <summary>Protects local video layer state shared by the send and gateway paths.</summary>
	private readonly Lock _videoStateLock = new();
	private readonly Dictionary<string, VideoRtpSendState> _videoRtpStates = new(StringComparer.Ordinal);
	private readonly SemaphoreSlim _videoSendSemaphore = new(1, 1);

	/// <summary>Serializes video-state Gateway updates so layer snapshots cannot overtake each other.</summary>
	private readonly SemaphoreSlim _videoStateSendSemaphore = new(1, 1);

	/// <summary>
	///     Remote primary and retransmission SSRCs mapped to their video owner.
	/// </summary>
	private readonly ConcurrentDictionary<uint, ulong> _remoteVideoStreams = new();

	/// <summary>
	///     Maps remote RTX SSRCs to their primary video SSRCs.
	/// </summary>
	private readonly ConcurrentDictionary<uint, uint> _remoteVideoRtxStreams = new();

	private readonly ConcurrentDictionary<uint, H264RtpDepacketizer> _videoDepacketizers = new();
	private readonly ConcurrentDictionary<uint, Vp8RtpDepacketizer> _vp8Depacketizers = new();
	private readonly ConcurrentDictionary<uint, Vp9RtpDepacketizer> _vp9Depacketizers = new();
	private readonly ConcurrentDictionary<uint, H265RtpDepacketizer> _h265Depacketizers = new();
	private readonly ConcurrentDictionary<uint, Av1RtpDepacketizer> _av1Depacketizers = new();

	/// <summary>
	///     Reorders authenticated packets per remote camera SSRC before codec depacketization.
	/// </summary>
	private readonly ConcurrentDictionary<uint, VideoRtpReceiveState> _videoRtpReceiveStates = new();

	/// <summary>
	///     Gets the discord.
	/// </summary>
	private readonly DiscordClient _discord;
	private readonly ILogger _voiceLogger;

	/// <summary>
	///     Gets the guild.
	/// </summary>
	private readonly DiscordGuild _guild;
	private readonly VoiceStreamContext? _streamContext;

	/// <summary>
	///     Gets the keepalive timestamps.
	/// </summary>
	private readonly ConcurrentDictionary<ulong, long> _keepaliveTimestamps;

	/// <summary>
	///     Gets the pause event.
	/// </summary>
	private readonly AsyncManualResetEvent _pauseEvent;

	/// <summary>
	///     Gets or sets the ready wait.
	/// </summary>
	private readonly TaskCompletionSource<bool> _readyWait;

	/// <summary>
	///     Gets the transmit channel.
	/// </summary>
	private readonly Channel<RawVoicePacket> _transmitChannel;

	/// <summary>
	///     Serializes reconnect attempts.
	/// </summary>
	private readonly SemaphoreSlim _reconnectSemaphore = new(1, 1);

	/// <summary>
	///     Serializes Media Sink Wants replacement payloads so the newest desired snapshot wins.
	/// </summary>
	private readonly SemaphoreSlim _mediaSinkSendSemaphore = new(1, 1);

	/// <summary>
	///     Retains media receive policy and user-to-SSRC state across voice gateway reconnects.
	/// </summary>
	private readonly VoiceMediaSinkState _mediaSinkState;

	/// <summary>
	///     Gets the transmitting s s r cs.
	/// </summary>
	private readonly ConcurrentDictionary<uint, AudioSender> _transmittingSsrCs;

	/// <summary>
	///     Gets the udp client.
	/// </summary>
	private readonly BaseUdpClient _udpClient;

	private readonly AsyncEvent<VoiceConnection, VoiceUserJoinEventArgs> _userJoined;

	private readonly AsyncEvent<VoiceConnection, VoiceUserLeaveEventArgs> _userLeft;

	private readonly AsyncEvent<VoiceConnection, UserSpeakingEventArgs> _userSpeaking;

	private readonly AsyncEvent<VoiceConnection, VoiceReceiveEventArgs> _voiceReceived;
	private readonly AsyncEvent<VoiceConnection, VoiceVideoFrameEventArgs> _videoFrameReceived;

	/// <summary>Notifies listeners when Discord changes this stream's paused state.</summary>
	private readonly AsyncEvent<VoiceConnection, VoiceStreamPausedEventArgs> _streamPaused;

	private readonly AsyncEvent<VoiceConnection, VoicePacketDroppedEventArgs> _voicePacketDropped;

	private readonly AsyncEvent<VoiceConnection, VoiceMediaSinkWantsEventArgs> _mediaSinkWantsReceived;

	private readonly AsyncEvent<VoiceConnection, VoiceBackendVersionEventArgs> _voiceBackendVersionReceived;

	private readonly AsyncEvent<VoiceConnection, VoiceClientFlagsEventArgs> _clientFlagsReceived;

	private readonly AsyncEvent<VoiceConnection, DaveStateChangedEventArgs> _daveStateChanged;

	private readonly AsyncEvent<VoiceConnection, DaveOpcodeEventArgs> _daveOpcodeObserved;

	private readonly AsyncEvent<VoiceConnection, SocketErrorEventArgs> _voiceSocketError;

	/// <summary>
	///     Gets or sets the discovered endpoint.
	/// </summary>
	private IpEndpoint _discoveredEndpoint;

	/// <summary>
	///     Gets or sets the heartbeat interval.
	/// </summary>
	private int _heartbeatInterval;

	/// <summary>
	///     Gets or sets the heartbeat task.
	/// </summary>
	private Task _heartbeatTask;

	/// <summary>
	///     Gets or sets a value indicating whether is disposed.
	/// </summary>
	private bool _isDisposed;

	/// <summary>
	///     Gets or sets a value indicating whether is initialized.
	/// </summary>
	private volatile bool _isInitialized;

	/// <summary>
	///     Gets or sets the keepalive task.
	/// </summary>
	private Task _keepaliveTask;

	/// <summary>
	///     Gets or sets the keepalive token source.
	/// </summary>
	private CancellationTokenSource _keepaliveTokenSource;

	/// <summary>
	///     Gets or sets the key.
	/// </summary>
	private byte[] _key;

	/// <summary>
	///     Gets or sets the last heartbeat.
	/// </summary>
	private DateTimeOffset _lastHeartbeat;

	/// <summary>
	///     Gets or sets the most recently sent Media Sink Wants snapshot for the current voice gateway session.
	/// </summary>
	private VoiceMediaSinkWants? _lastSentMediaSinkWants;

	/// <summary>
	///     Gets or sets whether the current voice gateway session has reached READY and accepts Media Sink Wants.
	/// </summary>
	private volatile bool _mediaSinkReady;

	/// <summary>
	///     Gets the last keepalive.
	/// </summary>
	private ulong _lastKeepalive;

	/// <summary>
	///     Sequence number of the last numbered message received from the voice gateway.
	///     Used for v8 seq_ack in heartbeats and resume payloads. -1 means no numbered message received yet.
	/// </summary>
	private volatile int _lastSeq = -1;

	/// <summary>Whether READY has already started protocol selection for the current identified session.</summary>
	private int _protocolSelectionStarted;

	/// <summary>
	///     Voice gateway membership for this identify session, including events received before OP 4.
	/// </summary>
	private readonly HashSet<ulong> _voiceGatewayMembers = [];

	/// <summary>
	///     Gets or sets the nonce.
	/// </summary>
	private int _nonce;
	private int _videoTransportSequence;

	/// <summary>Whether Discord most recently reported this stream as paused.</summary>
	private int _streamPausedState;
	private string? _negotiatedVideoCodec;
	private string? _staticClientSessionId;

	/// <summary>
	///     One-shot diagnostic flag: log AEAD receive parameters for the first incoming packet to aid debugging.
	/// </summary>
	private volatile int _aeadDiagLogged;

	/// <summary>
	///     One-shot diagnostic flag: log send pipeline parameters for the first outgoing packet to aid debugging.
	/// </summary>
	private volatile int _sendDiagLogged;

	/// <summary>
	///     One-shot diagnostic flag: log AEAD send parameters for the first outgoing AEAD packet to aid debugging.
	/// </summary>
	private volatile int _sendAeadDiagLogged;

	/// <summary>
	///     One-shot diagnostic flag: log DAVE encryption status on the first PreparePacket call when the DAVE session is non-null.
	/// </summary>
	private volatile int _davePrepDiagLogged;

	/// <summary>
	///     One-shot flag: log when outbound audio is dropped because DAVE is pending and
	///     <see cref="VoiceConfiguration.DavePendingAudioBehavior"/> is <see cref="DavePendingAudioBehavior.Drop"/>.
	/// </summary>
	private volatile int _daveInactiveDropDiagLogged;

	/// <summary>
	///     One-shot flag: log when inbound packets are dropped while DAVE is pending.
	/// </summary>
	private volatile int _daveRecvPendingDropDiagLogged;

	/// <summary>
	///     One-shot flag: log when inbound DAVE packets are dropped because SSRC→user mapping is not ready.
	/// </summary>
	private volatile int _daveRecvMissingSenderDropDiagLogged;

	/// <summary>
	///     One-shot flag: log when inbound DAVE packets are dropped because no ratchet exists for the sender.
	/// </summary>
	private volatile int _daveRecvMissingRatchetDropDiagLogged;

	/// <summary>
	///     One-shot guard: when OP 27 proposals produce no commit (ProcessProposals returns 0 bytes),
	///     the session is reset and a fresh OP 26 is sent exactly once per session-init cycle.
	///     Prevents stale <c>stateWithProposals_</c> corruption in libdave from cascading across
	///     multiple OP 27 arrivals.  Cleared when a new <see cref="DaveSession"/> is created or when
	///     proposals succeed.
	/// </summary>
	private bool _daveProposalRestartSent;


	/// <summary>
	///     Gets or sets the opus.
	/// </summary>
	private Opus _opus;

	/// <summary>
	///     Gets or sets the playing wait.
	/// </summary>
	private TaskCompletionSource<bool>? _playingWait;

	/// <summary>
	///     Gets the queue count.
	/// </summary>
	private int _queueCount;

	/// <summary>
	///     Gets or sets the receiver task.
	/// </summary>
	private Task _receiverTask;

	/// <summary>
	///     Gets or sets the receiver token source.
	/// </summary>
	private CancellationTokenSource _receiverTokenSource;

	/// <summary>
	///     Gets or sets the rtp.
	/// </summary>
	private Rtp _rtp;

	/// <summary>
	///     Gets or sets the selected encryption mode.
	/// </summary>
	private SodiumEncryptionMode _selectedEncryptionMode;

	/// <summary>
	///     Gets or sets the sender task.
	/// </summary>
	private Task _senderTask;

	/// <summary>
	///     Gets or sets the sender token source.
	/// </summary>
	private CancellationTokenSource _senderTokenSource;

	/// <summary>
	///     Gets or sets the sequence.
	/// </summary>
	private ushort _sequence;

	/// <summary>
	///     Gets or sets the sodium.
	/// </summary>
	private Sodium _sodium;

	/// <summary>
	///     The active DAVE session, or <c>null</c> when DAVE is not negotiated.
	/// </summary>
	private DaveSession? _daveSession;

	/// <summary>
	///     Mirrors the last published public DAVE state for eventing and status properties.
	/// </summary>
	private int _davePublicState = (int)DaveConnectionState.NotNegotiated;

	/// <summary>
	///     Saves the last speaking flag
	/// </summary>
	private SpeakingFlags _speakingFlags;

	/// <summary>
	///     Gets or sets the s s r c.
	/// </summary>
	private uint _ssrc;
	/// <summary>Number of outbound audio RTP packets sent in the current voice session.</summary>
	private long _audioSenderPacketCount;
	/// <summary>Number of outbound audio RTP media octets sent in the current voice session.</summary>
	private long _audioSenderOctetCount;

	/// <summary>
	///     Gets or sets the timestamp.
	/// </summary>
	private uint _timestamp;

	/// <summary>
	///     Gets or sets the token source.
	/// </summary>
	private CancellationTokenSource _tokenSource;

	/// <summary>
	///     Gets or sets the transmit stream.
	/// </summary>
	private VoiceTransmitSink? _transmitStream;

	/// <summary>
	///     Gets the ping.
	/// </summary>
	private int _udpPing;

	/// <summary>
	///     Gets or sets the voice ws.
	/// </summary>
	private IWebSocketClient _voiceWs;

	private int _wsPing;

	/// <summary>
	///     Initializes a new instance of the <see cref="VoiceConnection" /> class.
	/// </summary>
	/// <param name="client">Owning Discord client.</param>
	/// <param name="guild">Guild that owns the voice session.</param>
	/// <param name="channel">Initial target voice channel.</param>
	/// <param name="config">Voice connection configuration.</param>
	/// <param name="server">Initial voice server payload.</param>
	/// <param name="state">Initial voice state payload for this client user.</param>
	/// <param name="streamContext">Separate RTC identifiers for a Gateway stream connection, when applicable.</param>
	internal VoiceConnection(DiscordClient client, DiscordGuild guild, DiscordChannel channel, VoiceConfiguration config, VoiceServerUpdatePayload server, VoiceStateUpdatePayload state, VoiceStreamContext? streamContext = null)
	{
		this._discord = client;
		this._voiceLogger = new VoiceScopedLogger(this._discord.Logger);
		this._guild = guild;
		this._streamContext = streamContext;
		this.TargetChannel = channel;
		this._transmittingSsrCs = new();

		this._userSpeaking = new("VOICE_USER_SPEAKING", TimeSpan.Zero, this._discord.EventErrorHandler);
		this._userJoined = new("VOICE_USER_JOINED", TimeSpan.Zero, this._discord.EventErrorHandler);
		this._userLeft = new("VOICE_USER_LEFT", TimeSpan.Zero, this._discord.EventErrorHandler);
		this._voiceReceived = new("VOICE_VOICE_RECEIVED", TimeSpan.Zero, this._discord.EventErrorHandler);
		this._videoFrameReceived = new("VOICE_VIDEO_FRAME_RECEIVED", TimeSpan.Zero, this._discord.EventErrorHandler);
		this._streamPaused = new("VOICE_STREAM_PAUSED", TimeSpan.Zero, this._discord.EventErrorHandler);
		this._voicePacketDropped = new("VOICE_PACKET_DROPPED", TimeSpan.Zero, this._discord.EventErrorHandler);
		this._mediaSinkWantsReceived = new("VOICE_MEDIA_SINK_WANTS_RECEIVED", TimeSpan.Zero, this._discord.EventErrorHandler);
		this._voiceBackendVersionReceived = new("VOICE_BACKEND_VERSION_RECEIVED", TimeSpan.Zero, this._discord.EventErrorHandler);
		this._clientFlagsReceived = new("VOICE_CLIENT_FLAGS_RECEIVED", TimeSpan.Zero, this._discord.EventErrorHandler);
		this._daveStateChanged = new("VOICE_DAVE_STATE_CHANGED", TimeSpan.Zero, this._discord.EventErrorHandler);
		this._daveOpcodeObserved = new("VOICE_DAVE_OPCODE_OBSERVED", TimeSpan.Zero, this._discord.EventErrorHandler);
		this._voiceSocketError = new("VOICE_WS_ERROR", TimeSpan.Zero, this._discord.EventErrorHandler);
		this._tokenSource = new();

		this._configuration = config;
		this._mediaSinkState = new(this._configuration.MediaSinkPolicy, this._configuration.EnableIncoming || this._configuration.EnableVideo);
		VoiceRuntimeLogging.SetEnableDebugLogs(this._voiceLogger, this._configuration.EnableDebugLogging);
		this._isInitialized = false;
		this._isDisposed = false;
		this._opus = new(this.AudioFormat);
		this._rtp = new();

		this.ServerData = server;
		this.StateData = state;

		var eps = this.ServerData.Endpoint;
		var epi = eps.LastIndexOf(':');
		var eph = string.Empty;
		var epp = 443;
		if (epi != -1)
		{
			eph = eps[..epi];
			epp = int.Parse(eps[(epi + 1)..]);
		}
		else
			eph = eps;

		this.WebSocketEndpoint = new()
		{
			Hostname = eph,
			Port = epp
		};

		// A failed handshake disposes the WebSocket, which waits for its receive loop to exit.
		this._readyWait = new(TaskCreationOptions.RunContinuationsAsynchronously);

		this._playingWait = null;
		this._transmitChannel = Channel.CreateBounded<RawVoicePacket>(new BoundedChannelOptions(this._configuration.PacketQueueSize));
		this._keepaliveTimestamps = new();
		this._pauseEvent = new(true);

		this._udpClient = this._discord.Configuration.Gateway.UdpClientFactory();
		this._voiceWs = this._discord.Configuration.Gateway.WebSocketClientFactory(this._discord.Configuration.Proxy, this._discord.ServiceProvider);
		this._voiceWs.Disconnected += this.VoiceWS_SocketClosed;
		this._voiceWs.MessageReceived += this.VoiceWS_SocketMessage;
		this._voiceWs.Connected += this.VoiceWS_SocketOpened;
		this._voiceWs.ExceptionThrown += this.VoiceWs_SocketException;
	}

	/// <summary>
	///     Gets the unix epoch.
	/// </summary>
	private static DateTimeOffset s_unixEpoch { get; } = new(1970, 1, 1, 0, 0, 0, TimeSpan.Zero);

	/// <summary>
	///     Gets the token.
	/// </summary>
	private CancellationToken TOKEN
		=> this._tokenSource.Token;

	/// <summary>
	///     Gets or sets the server data.
	/// </summary>
	internal VoiceServerUpdatePayload ServerData { get; set; }

	/// <summary>
	///     Gets or sets the state data.
	/// </summary>
	internal VoiceStateUpdatePayload StateData { get; set; }

	/// <summary>
	///     Gets or sets a value indicating whether resume.
	/// </summary>
	internal bool Resume { get; set; }

	/// <summary>
	///     Gets or sets the web socket endpoint.
	/// </summary>
	internal ConnectionEndpoint WebSocketEndpoint { get; set; }

	/// <summary>
	///     Gets or sets the udp endpoint.
	/// </summary>
	internal ConnectionEndpoint UdpEndpoint { get; set; }

	/// <summary>
	///     Gets the sender token.
	/// </summary>
	private CancellationToken SENDER_TOKEN
		=> this._senderTokenSource.Token;

	/// <summary>
	///     Gets the receiver token.
	/// </summary>
	private CancellationToken RECEIVER_TOKEN
		=> this._receiverTokenSource.Token;

	/// <summary>
	///     Gets the keepalive token.
	/// </summary>
	private CancellationToken KEEPALIVE_TOKEN
		=> this._keepaliveTokenSource.Token;

	/// <summary>
	///     Gets the audio format used by the Opus encoder.
	/// </summary>
	public AudioFormat AudioFormat => this._configuration.AudioFormat;

	/// <summary>
	///     Gets whether this connection is still playing audio.
	/// </summary>
	public bool IsPlaying
		=> this._playingWait is { Task.IsCompleted: false };

	/// <summary>
	///     Gets the websocket round-trip time in ms.
	/// </summary>
	public int WebSocketPing
		=> Volatile.Read(ref this._wsPing);

	/// <summary>
	///     Gets the UDP round-trip time in ms.
	/// </summary>
	public int UdpPing
		=> Volatile.Read(ref this._udpPing);

	/// <summary>
	///     Gets the channel this voice client is connected to.
	/// </summary>
	public DiscordChannel TargetChannel { get; internal set; }

	/// <summary>Gets whether this RTC connection is currently paused as reported by Discord.</summary>
	/// <remarks>This is available for Go Live stream connections and is updated by the Gateway <c>stream_update</c> event.</remarks>
	public bool IsStreamPaused => Volatile.Read(ref this._streamPausedState) != 0;

	/// <summary>Gets the stream identifiers when this connection belongs to a separate Go Live RTC session.</summary>
	internal VoiceStreamContext? StreamContext => this._streamContext;

	/// <summary>
	///     Gets whether DAVE protocol coordination is available for this voice connection, including
	///     negotiated protocol version 0 passthrough sessions that may later upgrade.
	/// </summary>
	public bool IsDaveNegotiated => this._daveSession is not null;

	/// <summary>
	///     Gets whether the currently executing sender transform is applying DAVE encryption.
	/// </summary>
	public bool IsDaveActive => this._daveSession is { IsActive: true };

	/// <summary>
	///     Gets whether outbound audio can currently be sent without DAVE gating.
	/// </summary>
	public bool IsE2eeUsableForSend
		=> this._daveSession is null || this._daveSession.IsMediaReady || this._configuration.DavePendingAudioBehavior == DavePendingAudioBehavior.PassThrough;

	/// <summary>
	///     Gets whether inbound audio can currently be decrypted and decoded.
	/// </summary>
	public bool IsE2eeUsableForReceive
		=> this._daveSession is null || this._daveSession.IsMediaReady;

	/// <summary>
	///     Gets the last published public DAVE state for this connection.
	/// </summary>
	public DaveConnectionState DaveState
		=> (DaveConnectionState)Volatile.Read(ref this._davePublicState);

	/// <summary>
	///     Gets the DAVE protocol version used by the currently executing sender transform, or 0 for passthrough or an unavailable coordinator.
	/// </summary>
	public int DaveProtocolVersion => this._daveSession?.ProtocolVersion ?? 0;

	/// <summary>
	///     Gets or sets whether voice debug/trace logging is enabled for this connection only.
	/// </summary>
	public bool EnableDebugLogging
	{
		get => VoiceRuntimeLogging.IsDebugEnabled(this._voiceLogger);
		set => VoiceRuntimeLogging.SetEnableDebugLogs(this._voiceLogger, value);
	}

	/// <summary>
	///     Replaces the managed policy that selects which remote users' media Discord forwards to this connection.
	/// </summary>
	/// <param name="policy">The persistent user-oriented receive policy.</param>
	/// <returns>A task representing completion of an immediate gateway update when the connection is ready.</returns>
	/// <remarks>
	///     This method switches the connection from raw Media Sink Wants mode to managed policy mode. The policy is
	///     retained across reconnects and is translated to current SSRCs as Discord announces them.
	/// </remarks>
	public Task SetMediaSinkPolicyAsync(VoiceMediaReceivePolicy policy)
	{
		ObjectDisposedException.ThrowIf(this._isDisposed, this);
		ArgumentNullException.ThrowIfNull(policy);
		this._mediaSinkState.SetPolicy(policy);
		return this.ApplyMediaSinkWantsAsync();
	}

	/// <summary>
	///     Replaces the raw Media Sink Wants snapshot sent to Discord's voice gateway.
	/// </summary>
	/// <param name="wants">The complete desired default and SSRC-specific want values.</param>
	/// <returns>A task representing completion of an immediate gateway update when the connection is ready.</returns>
	/// <remarks>
	///     This method switches the connection from managed user-policy mode to raw mode. Each snapshot replaces the
	///     gateway's previous Media Sink Wants state and is retained across reconnects.
	/// </remarks>
	public Task SetMediaSinkWantsAsync(VoiceMediaSinkWants wants)
	{
		ObjectDisposedException.ThrowIf(this._isDisposed, this);
		ArgumentNullException.ThrowIfNull(wants);
		this._mediaSinkState.SetRawWants(wants);
		return this.ApplyMediaSinkWantsAsync();
	}

	/// <summary>
	///     Removes this connection's persisted DAVE signing key from the native key store.
	/// </summary>
	/// <returns><see langword="true"/> if a stored key was removed; otherwise, <see langword="false"/>.</returns>
	/// <remarks>
	///     Disconnect this voice connection before removing its key. The voice READY payload must have supplied a static
	///     client session ID, and the loaded libdave must expose the persistent-key deletion API. This operation only
	///     deletes the local signing key; it does not unregister the public key from Discord.
	/// </remarks>
	/// <exception cref="InvalidOperationException">The connection is not disconnected, has no static client session ID, or the native library lacks persistent-key support.</exception>
	public bool RemovePersistentDaveKey()
	{
		if (!this._isDisposed)
			throw new InvalidOperationException("Disconnect this voice connection before removing its persistent DAVE key.");

		if (string.IsNullOrWhiteSpace(this._staticClientSessionId))
			throw new InvalidOperationException("The voice READY payload did not provide a static client session ID for this connection.");

		try
		{
			return DaveNative.TryRemovePersistedKey(this._staticClientSessionId, 1);
		}
		catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
		{
			throw new InvalidOperationException("The loaded libdave does not support removing persistent DAVE keys. Install the matching experimental native build.", ex);
		}
	}

	/// <summary>
	///     Requests informational backend version details from Discord's voice server.
	/// </summary>
	/// <returns>A task representing the request send operation. The response is delivered through <see cref="VoiceBackendVersionReceived" />.</returns>
	/// <remarks>
	///     Discord accepts this request only after the voice gateway has sent READY. The returned version strings are
	///     informational and do not change voice connection behavior.
	/// </remarks>
	/// <exception cref="InvalidOperationException">Thrown when the voice gateway has not sent READY for the current session.</exception>
	public Task RequestVoiceBackendVersionAsync()
	{
		ObjectDisposedException.ThrowIf(this._isDisposed, this);
		if (!this._mediaSinkReady)
			throw new InvalidOperationException("Voice backend versions can only be requested after the voice gateway sends READY.");

		return this.WsSendAsync(JsonConvert.SerializeObject(new VoiceDispatchPayload
		{
			OpCode = 16,
			Payload = new JObject()
		}, Formatting.None));
	}

	/// <summary>
	///     Disconnects and disposes this voice connection.
	/// </summary>
	public void Dispose()
	{
		ObjectDisposedException.ThrowIf(this._isDisposed, this);

		try
		{
			this._isDisposed = true;
			this._isInitialized = false;
			this._tokenSource?.Cancel();
			this._senderTokenSource?.Cancel();
			this._receiverTokenSource?.Cancel();
		}
		catch (Exception ex)
		{
			this._discord.DiagnosticsSink.CaptureException("DisCatSharp.Voice", ex);
			this._discord.Logger.LogError(ex, "{Message}", ex.Message);
		}

		try
		{
			this._voiceWs.DisconnectAsync().ConfigureAwait(false).GetAwaiter().GetResult();
			this._udpClient.Close();
		}
		catch
		{ }

		try
		{
			this._keepaliveTokenSource?.Cancel();
			this.ClearAudioSenders();
			this._tokenSource?.Dispose();
			this._senderTokenSource?.Dispose();
			this._receiverTokenSource?.Dispose();
			this._keepaliveTokenSource?.Dispose();
			this._opus?.Dispose();
			this._opus = null;
			this._sodium?.Dispose();
			this._sodium = null;
			this._daveSession?.Dispose();
			this._daveSession = null;
			this.PublishDaveStateChanged(DaveConnectionState.NotNegotiated, nameof(Dispose), "voice connection disposed", 0);
			this._rtp?.Dispose();
			this._rtp = null;
			this._reconnectSemaphore.Dispose();
			this._mediaSinkSendSemaphore.Dispose();
			this._videoStateSendSemaphore.Dispose();
		}
		catch (Exception ex)
		{
			this._discord.DiagnosticsSink.CaptureException("DisCatSharp.Voice", ex);
			this._discord.Logger.LogError(ex, "{Message}", ex.Message);
		}

		this.VoiceDisconnected?.Invoke(this._guild);
		GC.SuppressFinalize(this);
	}

	/// <summary>
	///     Triggered whenever a user speaks in the connected voice channel.
	/// </summary>
	public event AsyncEventHandler<VoiceConnection, UserSpeakingEventArgs> UserSpeaking
	{
		add => this._userSpeaking.Register(value);
		remove => this._userSpeaking.Unregister(value);
	}

	/// <summary>
	///     Triggered whenever a user joins voice in the connected guild.
	/// </summary>
	public event AsyncEventHandler<VoiceConnection, VoiceUserJoinEventArgs> UserJoined
	{
		add => this._userJoined.Register(value);
		remove => this._userJoined.Unregister(value);
	}

	/// <summary>
	///     Triggered whenever a user leaves voice in the connected guild.
	/// </summary>
	public event AsyncEventHandler<VoiceConnection, VoiceUserLeaveEventArgs> UserLeft
	{
		add => this._userLeft.Register(value);
		remove => this._userLeft.Unregister(value);
	}

	/// <summary>
	///     Triggered whenever voice data is received from the connected voice channel.
	/// </summary>
	public event AsyncEventHandler<VoiceConnection, VoiceReceiveEventArgs> VoiceReceived
	{
		add => this._voiceReceived.Register(value);
		remove => this._voiceReceived.Unregister(value);
	}

	/// <summary>
	///     Occurs when an encoded video access unit has been received, reassembled from RTP, and decrypted when DAVE is active.
	/// </summary>
	public event AsyncEventHandler<VoiceConnection, VoiceVideoFrameEventArgs> VideoFrameReceived
	{
		add => this._videoFrameReceived.Register(value);
		remove => this._videoFrameReceived.Unregister(value);
	}

	/// <summary>Occurs when Discord reports a changed paused state for this stream.</summary>
	public event AsyncEventHandler<VoiceConnection, VoiceStreamPausedEventArgs> StreamPaused
	{
		add => this._streamPaused.Register(value);
		remove => this._streamPaused.Unregister(value);
	}

	/// <summary>
	///     Triggered whenever an inbound voice packet is dropped.
	/// </summary>
	public event AsyncEventHandler<VoiceConnection, VoicePacketDroppedEventArgs> VoicePacketDropped
	{
		add => this._voicePacketDropped.Register(value);
		remove => this._voicePacketDropped.Unregister(value);
	}

	/// <summary>Updates the stream pause state from a Gateway stream object without raising an event.</summary>
	/// <param name="paused">The state reported by Discord.</param>
	internal void SetStreamPauseState(bool paused)
		=> Volatile.Write(ref this._streamPausedState, paused ? 1 : 0);

	/// <summary>Updates the stream pause state and notifies listeners when it changed.</summary>
	/// <param name="paused">The state reported by Discord.</param>
	/// <returns>A task representing event dispatch.</returns>
	internal Task SetStreamPauseStateAsync(bool paused)
	{
		var next = paused ? 1 : 0;
		if (Interlocked.Exchange(ref this._streamPausedState, next) == next)
			return Task.CompletedTask;

		return this._streamPaused.InvokeAsync(this, new(this._discord.ServiceProvider) { IsPaused = paused });
	}

	/// <summary>
	///     Triggered when Discord's voice server sends media preferences for outbound media.
	/// </summary>
	/// <remarks>
	///     This does not affect the connection's receive policy. The server currently uses it for video it would like
	///     the client to send.
	/// </remarks>
	public event AsyncEventHandler<VoiceConnection, VoiceMediaSinkWantsEventArgs> MediaSinkWantsReceived
	{
		add => this._mediaSinkWantsReceived.Register(value);
		remove => this._mediaSinkWantsReceived.Unregister(value);
	}

	/// <summary>
	///     Triggered when Discord's voice server reports informational backend version details.
	/// </summary>
	public event AsyncEventHandler<VoiceConnection, VoiceBackendVersionEventArgs> VoiceBackendVersionReceived
	{
		add => this._voiceBackendVersionReceived.Register(value);
		remove => this._voiceBackendVersionReceived.Unregister(value);
	}

	/// <summary>
	///     Triggered when a user's client reports its Discord Clips preferences.
	/// </summary>
	/// <remarks>
	///     The payload is client-reported and must not be treated as verified state or as consent to record voice.
	/// </remarks>
	public event AsyncEventHandler<VoiceConnection, VoiceClientFlagsEventArgs> ClientFlagsReceived
	{
		add => this._clientFlagsReceived.Register(value);
		remove => this._clientFlagsReceived.Unregister(value);
	}

	/// <summary>
	///     Triggered whenever the public DAVE state changes for this voice connection.
	/// </summary>
	public event AsyncEventHandler<VoiceConnection, DaveStateChangedEventArgs> DaveStateChanged
	{
		add => this._daveStateChanged.Register(value);
		remove => this._daveStateChanged.Unregister(value);
	}

	/// <summary>
	///     Triggered whenever a DAVE opcode is sent or received.
	/// </summary>
	public event AsyncEventHandler<VoiceConnection, DaveOpcodeEventArgs> DaveOpcodeObserved
	{
		add => this._daveOpcodeObserved.Register(value);
		remove => this._daveOpcodeObserved.Unregister(value);
	}

	/// <summary>
	///     Triggered whenever voice WebSocket throws an exception.
	/// </summary>
	public event AsyncEventHandler<VoiceConnection, SocketErrorEventArgs> VoiceSocketErrored
	{
		add => this._voiceSocketError.Register(value);
		remove => this._voiceSocketError.Unregister(value);
	}

	/// <summary>
	///     Updates the bot's self-deafen state without switching channels.
	/// </summary>
	/// <param name="deafened">Whether the bot should be deafened.</param>
	public async Task SetDeafenedAsync(bool deafened)
	{
		var vsd = new VoiceDispatchPayload
		{
			OpCode = 4,
			Payload = new VoiceStateUpdatePayload
			{
				GuildId = this._guild.Id,
				ChannelId = this.TargetChannel.Id,
				Deafened = deafened,
			}
		};
		var vsj = JsonConvert.SerializeObject(vsd, Formatting.None);
		await (this.TargetChannel.Discord as DiscordClient).WsSendAsync(vsj).ConfigureAwait(false);
	}

	/// <summary>
	///     Updates the bot's self-mute state without switching channels.
	/// </summary>
	/// <param name="muted">Whether the bot should be muted.</param>
	public async Task SetMutedAsync(bool muted)
	{
		var vsd = new VoiceDispatchPayload
		{
			OpCode = 4,
			Payload = new VoiceStateUpdatePayload
			{
				GuildId = this._guild.Id,
				ChannelId = this.TargetChannel.Id,
				Muted = muted
			}
		};
		var vsj = JsonConvert.SerializeObject(vsd, Formatting.None);
		await (this.TargetChannel.Discord as DiscordClient).WsSendAsync(vsj).ConfigureAwait(false);
	}

	/// <summary>
	///     Waits until DAVE transitions to <see cref="DaveConnectionState.Active"/> or the timeout elapses.
	/// </summary>
	/// <param name="timeout">Maximum time to wait.</param>
	/// <param name="cancellationToken">Cancellation token used to abort waiting.</param>
	/// <returns>
	///     <see langword="true"/> if DAVE became active before timeout; otherwise <see langword="false"/>.
	/// </returns>
	public async Task<bool> WaitForDaveActiveAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
	{
		if (timeout < TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
			throw new ArgumentOutOfRangeException(nameof(timeout));

		if (this.IsDaveActive)
			return true;

		if (!this.IsDaveNegotiated && this._isInitialized)
			return false;

		var timer = Stopwatch.StartNew();
		while (timeout == Timeout.InfiniteTimeSpan || timer.Elapsed < timeout)
		{
			cancellationToken.ThrowIfCancellationRequested();

			if (this.IsDaveActive)
				return true;

			if (!this.IsDaveNegotiated && this._isInitialized)
				return false;

			await Task.Delay(20, cancellationToken).ConfigureAwait(false);
		}

		return this.IsDaveActive;
	}

	internal event VoiceDisconnectedEventHandler VoiceDisconnected;

	~VoiceConnection()
	{
		this.Dispose();
	}

	/// <summary>
	///     Connects to the specified voice channel.
	/// </summary>
	/// <returns>A task representing the connection operation.</returns>
	internal Task ConnectAsync()
	{
		// Voice gateway URL format: wss://{host}:{port}?v=8
		// The voice gateway does NOT support encoding=json (unlike the main gateway).
		// discord.net and koe both omit it; including it causes 4006 rejections.
		var gwuri = new UriBuilder
		{
			Scheme = "wss",
			Host = this.WebSocketEndpoint.Hostname,
			Port = this.WebSocketEndpoint.Port,
			Query = "v=8"
		};

		this._voiceLogger.VoiceDebug(VoiceEvents.VoiceHandshake, "[Voice] Connecting to voice WS: {Uri}", gwuri.Uri);
		return this._voiceWs.ConnectAsync(gwuri.Uri);
	}

	/// <summary>
	///     Reconnects the voice WebSocket using either resume or a fresh identify flow.
	/// </summary>
	/// <returns>A Task.</returns>
	internal async Task ReconnectAsync()
	{
		if (this._isDisposed)
			return;

		try
		{
			await this._reconnectSemaphore.WaitAsync().ConfigureAwait(false);
		}
		catch (ObjectDisposedException)
		{
			return;
		}

		try
		{
			if (this._isDisposed)
				return;

			// Fresh session (e.g. channel/server move) should connect immediately.
			// Resume=true path intentionally closes first so SocketClosed can rebuild/reconnect.
			if (this.Resume)
				await this._voiceWs.DisconnectAsync().ConfigureAwait(false);
			else
				await this.ConnectAsync().ConfigureAwait(false);
		}
		finally
		{
			this._reconnectSemaphore.Release();
		}
	}

	/// <summary>
	///     Closes the current stream RTC WebSocket while suppressing automatic reconnect during server reallocation.
	/// </summary>
	/// <returns>A task representing the server migration disconnect.</returns>
	internal Task DisconnectForStreamServerReallocationAsync()
	{
		this.Resume = false;
		return this._voiceWs.DisconnectAsync();
	}

	/// <summary>
	///     Sends either IDENTIFY (OP0) or RESUME (OP7) on the voice WebSocket.
	/// </summary>
	/// <returns>A Task.</returns>
	internal async Task StartAsync()
	{
		var vdp = new VoiceDispatchPayload();

		// Capture whether this is a fresh session BEFORE mutating this.Resume,
		// so the log message below is correct.
		var isNewSession = !this.Resume;

		if (isNewSession)
		{
			Interlocked.Exchange(ref this._protocolSelectionStarted, 0);
			this._voiceGatewayMembers.Clear();
			vdp.OpCode = 0;
			this._lastSeq = -1;
			vdp.Payload = new VoiceIdentifyPayload
			{
				ServerId = this.ServerData.GuildId,
				ChannelId = this._streamContext?.RtcChannelId,
				UserId = this.StateData.UserId.Value,
				SessionId = this.StateData.SessionId,
				Token = this.ServerData.Token,
				MaxDaveProtocolVersion = this._configuration.MaxDaveProtocolVersion,
				Video = this._configuration.EnableVideo || this._configuration.VideoStreams.Count > 0 ? true : null,
				Streams = this._configuration.VideoStreams.Count > 0
					? this._configuration.VideoStreams.Select(stream => new VoiceMediaStreamPayload
					{
						Type = this._streamContext is null ? "video" : "screen",
						Rid = stream.Rid,
						Quality = stream.Quality,
						MaxFramerate = stream.MaxFramerate,
						MaxBitrate = stream.MaxBitrate,
						MaxResolution = stream.MaxResolution is { } resolution
							? new() { Type = "fixed", Width = resolution.Width, Height = resolution.Height }
							: null
					}).ToArray()
					: null
				// seq_ack is NOT included in Identify (OP0)
			};
			this.Resume = true;
		}
		else
		{
			vdp.OpCode = 7;
			vdp.Payload = new VoiceIdentifyPayload
			{
				ServerId = this.ServerData.GuildId,
				SessionId = this.StateData.SessionId,
				Token = this.ServerData.Token,
				MaxDaveProtocolVersion = this._configuration.MaxDaveProtocolVersion,
				// Voice gateway v8: Resume must include seq_ack for buffered-resume support.
				SequenceAck = this._lastSeq
			};
		}

		var vdj = JsonConvert.SerializeObject(vdp, Formatting.None);
		this._voiceLogger.VoiceDebug(VoiceEvents.VoiceHandshake, "[Voice] Sending {Op}: {Payload}", isNewSession ? "IDENTIFY (OP0)" : "RESUME (OP7)", vdj);
		await this.WsSendAsync(vdj).ConfigureAwait(false);
	}

	/// <summary>
	///     Waits until the voice connection has completed handshake readiness.
	/// </summary>
	/// <returns>A task that completes once voice transport is ready.</returns>
	internal Task WaitForReadyAsync()
		=> this._readyWait.Task.WaitAsync(TimeSpan.FromSeconds(30));

	/// <summary>
	///     Enqueues a raw PCM packet for outbound transmission.
	/// </summary>
	/// <param name="packet">PCM packet payload and timing metadata.</param>
	/// <param name="token">Cancellation token for queue write.</param>
	/// <returns>A task representing the queue write operation.</returns>
	internal async Task EnqueuePacketAsync(RawVoicePacket packet, CancellationToken token = default)
	{
		await this._transmitChannel.Writer.WriteAsync(packet, token).ConfigureAwait(false);
		this._queueCount++;
	}

	/// <summary>
	///     Encodes, encrypts, and serializes an outbound RTP packet from PCM input.
	/// </summary>
	/// <param name="pcm">PCM frame buffer to encode.</param>
	/// <param name="target">Rented output buffer containing the serialized packet on success.</param>
	/// <param name="length">Valid byte length in <paramref name="target"/> on success.</param>
	/// <returns><see langword="true"/> when a packet was prepared; otherwise <see langword="false"/>.</returns>
	internal bool PreparePacket(ReadOnlySpan<byte> pcm, [NotNullWhen(true)] out byte[]? target, out int length)
	{
		target = null;
		length = 0;

		if (this._isDisposed)
		{
			this._voiceLogger.VoiceDebug(VoiceEvents.VoiceSendFailure, "[VoiceSend] PreparePacket early exit: {Reason}", "connection disposed");
			return false;
		}

		var audioFormat = this.AudioFormat;

		var packetArray = ArrayPool<byte>.Shared.Rent(this._rtp.CalculatePacketSize(audioFormat.SampleCountToSampleSize(audioFormat.CalculateMaximumFrameSize()), this._selectedEncryptionMode));
		var packet = packetArray.AsSpan();

		this._rtp.EncodeHeader(this._sequence, this._timestamp, this._ssrc, packet);
		var opus = packet.Slice(Rtp.HEADER_SIZE, pcm.Length);
		this._opus.Encode(pcm, ref opus);

		// DAVE E2EE: encrypt the Opus frame when the session is active.
		// Pass this._ssrc so the encryptor can embed the correct sender SSRC in the SFrame header.

		// One-shot DAVE encrypt diagnostic: logs session state before the first TryEncrypt attempt.
		if (this._daveSession is not null && Interlocked.CompareExchange(ref this._davePrepDiagLogged, 1, 0) == 0)
		{
			this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake,
				"[DAVE] PreparePacket DAVE state: sessionNull={Null} state={State} isActive={Active}",
				false, this._daveSession.State, this._daveSession.IsActive);
		}

		if (this._daveSession is not null && !this._daveSession.IsMediaReady)
		{
			switch (this._configuration.DavePendingAudioBehavior)
			{
				case DavePendingAudioBehavior.Drop:
					if (Interlocked.CompareExchange(ref this._daveInactiveDropDiagLogged, 1, 0) == 0)
						this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake,
							"[DAVE] Dropping outbound frame while session is pending (DavePendingAudioBehavior=Drop)");

					ArrayPool<byte>.Shared.Return(packetArray);
					return false;

				case DavePendingAudioBehavior.Throw:
					ArrayPool<byte>.Shared.Return(packetArray);
					throw new InvalidOperationException($"DAVE media is not ready (state={this._daveSession.State}); outbound audio cannot be sent with DavePendingAudioBehavior.Throw.");
			}
		}

		byte[]? daveEncrypted = null;
		var daveEncryptSucceeded = false;
		var daveEncryptedLen = 0;
		try
		{
			if (this._daveSession is { IsActive: true }
				&& this._daveSession.TryEncrypt(opus, this._ssrc, out daveEncrypted, out var daveLen)
				&& daveLen <= packetArray.Length - Rtp.HEADER_SIZE)
			{
				daveEncryptSucceeded = true;
				daveEncryptedLen = daveLen;
				opus = packet.Slice(Rtp.HEADER_SIZE, daveLen);
				daveEncrypted.AsSpan(0, daveLen).CopyTo(opus);
			}
		}
		finally
		{
			if (daveEncrypted != null && daveEncrypted.Length > 0)
				ArrayPool<byte>.Shared.Return(daveEncrypted);
		}

		if (this._davePrepDiagLogged == 1)
		{
			this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake,
				"[DAVE] PreparePacket encrypt result: encryptCalled={Called} encryptedLen={Len}",
				daveEncryptSucceeded, daveEncryptedLen);
			this._davePrepDiagLogged = 2; // suppress further logs from this second one-shot
		}

		this._sequence++;
		this._timestamp += (uint)audioFormat.CalculateFrameSize(audioFormat.CalculateSampleDuration(pcm.Length));

		// AEAD transport encryption (aead_aes256_gcm_rtpsize / aead_xchacha20_poly1305_rtpsize)
		// Packet layout: [RTP header (AAD)] [ciphertext] [16-byte AEAD tag] [4-byte LE nonce counter]
		// Discord *_rtpsize AAD = exactly the fixed 12-byte RTP header. No CSRC entries.
		// Extension bytes are NOT in AAD — they are inside ciphertext.
		if (Sodium.IsAeadMode(this._selectedEncryptionMode))
		{
			var sendHeaderLength = Rtp.HEADER_SIZE; // Discord *_rtpsize: AAD is always the fixed 12-byte RTP header

			// Write the little-endian nonce counter into a 4-byte span and append it to the packet.
			// Discord appends the counter in little-endian byte order (confirmed via live packet capture:
			// counter value 2 arrives as [02 00 00 00], not [00 00 00 02]).
			Span<byte> nonceCounter4 = stackalloc byte[Sodium.AEAD_NONCE_SUFFIX_SIZE];
			BinaryPrimitives.WriteUInt32LittleEndian(nonceCounter4, this.GetNextNonce());

			// Ciphertext overwrites the opus region in-place (same length as plaintext).
			var ciphertextDest = packet.Slice(sendHeaderLength, opus.Length);

			// Tag and counter suffix sit immediately after ciphertext.
			Span<byte> tag = stackalloc byte[Sodium.AES_GCM_TAG_SIZE];

			// Fixed 12-byte RTP header is the AAD — authenticated but not encrypted.
			this._sodium.EncryptAead(opus, ciphertextDest, tag, nonceCounter4, packet[..sendHeaderLength], this._selectedEncryptionMode);

			// Write [16-byte AEAD tag][4-byte LE nonce counter] after the ciphertext.
			var afterCipher = packet[(sendHeaderLength + opus.Length)..];
			tag.CopyTo(afterCipher);                                              // tag first (16 bytes)
			nonceCounter4.CopyTo(afterCipher[Sodium.AES_GCM_TAG_SIZE..]);        // counter after tag (4 bytes)

			// One-shot send-path diagnostic: log AEAD layout for the first outgoing AEAD packet.
			if (Interlocked.CompareExchange(ref this._sendAeadDiagLogged, 1, 0) == 0)
			{
				var counterVal = BinaryPrimitives.ReadUInt32LittleEndian(nonceCounter4);
				Span<byte> diagNonce = stackalloc byte[12];
				BinaryPrimitives.WriteUInt32LittleEndian(diagNonce, counterVal);

				// First 8 bytes of ciphertext (starts at sendHeaderLength in packet)
				var diagCipher = packet.Slice(sendHeaderLength, Math.Min(8, opus.Length));
				// Last 20 bytes of assembled packet: [16-byte tag][4-byte counter]
				var totalLen = sendHeaderLength + opus.Length + Sodium.AES_GCM_TAG_SIZE + Sodium.AEAD_NONCE_SUFFIX_SIZE;
				var diagLast20 = packet.Slice(totalLen - 20, 20);

#pragma warning disable CA1872 // Prefer 'Convert.ToHexString' and 'Convert.ToHexStringLower' over call chains based on 'BitConverter.ToString'
				this._voiceLogger.VoiceDebug(VoiceEvents.VoiceHandshake,
					"[AEAD send diag] mode={Mode} packetLen={PktLen} aeadHdrLen={HdrLen} ciphertextLen={CLen} tagLen=16 counterValue={CVal} counter=[{CBytes}] nonce=[{NBytes}]",
					this._selectedEncryptionMode, totalLen, sendHeaderLength, opus.Length,
					counterVal,
					BitConverter.ToString(nonceCounter4.ToArray()).Replace("-", ""),
					BitConverter.ToString(diagNonce.ToArray()).Replace("-", ""));
#pragma warning restore CA1872 // Prefer 'Convert.ToHexString' and 'Convert.ToHexStringLower' over call chains based on 'BitConverter.ToString'
				this._voiceLogger.VoiceDebug(VoiceEvents.VoiceHandshake,
					"[AEAD send diag] ciphertext first 8 bytes: {Bytes}",
					BitConverter.ToString(diagCipher.ToArray()));
				this._voiceLogger.VoiceDebug(VoiceEvents.VoiceHandshake,
					"[AEAD send diag] packet last 20 bytes (tag+counter): {Bytes}",
					BitConverter.ToString(diagLast20.ToArray()));
			}

			target = packetArray;
			length = sendHeaderLength + opus.Length + Sodium.AES_GCM_TAG_SIZE + Sodium.AEAD_NONCE_SUFFIX_SIZE;
			return true;
		}

		// Legacy XSalsa20 transport encryption
		Span<byte> nonce = stackalloc byte[Sodium.NonceSize];
		switch (this._selectedEncryptionMode)
		{
			case SodiumEncryptionMode.XSalsa20Poly1305:
				this._sodium.GenerateNonce(packet[..Rtp.HEADER_SIZE], nonce);
				break;

			case SodiumEncryptionMode.XSalsa20Poly1305Suffix:
				this._sodium.GenerateNonce(nonce);
				break;

			case SodiumEncryptionMode.XSalsa20Poly1305Lite:
				this._sodium.GenerateNonce(this.GetNextNonce(), nonce);
				break;

			default:
				ArrayPool<byte>.Shared.Return(packetArray);
				throw new("Unsupported encryption mode.");
		}

		Span<byte> encrypted = stackalloc byte[Sodium.CalculateTargetSize(opus)];
		this._sodium.Encrypt(opus, encrypted, nonce);
		encrypted.CopyTo(packet[Rtp.HEADER_SIZE..]);
		packet = packet[..this._rtp.CalculatePacketSize(encrypted.Length, this._selectedEncryptionMode)];
		this._sodium.AppendNonce(nonce, packet, this._selectedEncryptionMode);

		target = packetArray;
		length = packet.Length;
		return true;
	}

	/// <summary>
	///     Prepares a transport-ready packet from a pre-encoded Opus frame.
	///     Skips the internal Opus encoder but applies RTP framing, DAVE E2EE, and AEAD transport encryption.
	/// </summary>
	/// <param name="opusPayload">The pre-encoded Opus frame bytes.</param>
	/// <param name="duration">Frame duration in milliseconds.</param>
	/// <param name="target">The assembled packet buffer (rented from ArrayPool).</param>
	/// <param name="length">The total packet length.</param>
	/// <returns><see langword="true" /> if the packet was successfully prepared.</returns>
	internal bool PreparePacketFromOpus(ReadOnlySpan<byte> opusPayload, int duration, [NotNullWhen(true)] out byte[]? target, out int length)
	{
		target = null;
		length = 0;

		if (this._isDisposed)
		{
			this._voiceLogger.VoiceDebug(VoiceEvents.VoiceSendFailure, "[VoiceSend] PreparePacketFromOpus early exit: {Reason}", "connection disposed");
			return false;
		}

		var packetArray = ArrayPool<byte>.Shared.Rent(Rtp.HEADER_SIZE + opusPayload.Length + 256);
		var packet = packetArray.AsSpan();

		this._rtp.EncodeHeader(this._sequence, this._timestamp, this._ssrc, packet);
		var opus = packet.Slice(Rtp.HEADER_SIZE, opusPayload.Length);
		opusPayload.CopyTo(opus);

		// DAVE E2EE: encrypt the Opus frame when the session is active.
		if (this._daveSession is not null && Interlocked.CompareExchange(ref this._davePrepDiagLogged, 1, 0) == 0)
		{
			this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake,
				"[DAVE] PreparePacketFromOpus DAVE state: sessionNull={Null} state={State} isActive={Active}",
				false, this._daveSession.State, this._daveSession.IsActive);
		}

		if (this._daveSession is not null && !this._daveSession.IsMediaReady)
		{
			switch (this._configuration.DavePendingAudioBehavior)
			{
				case DavePendingAudioBehavior.Drop:
					if (Interlocked.CompareExchange(ref this._daveInactiveDropDiagLogged, 1, 0) == 0)
						this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake,
							"[DAVE] Dropping outbound frame while session is pending (DavePendingAudioBehavior=Drop)");

					ArrayPool<byte>.Shared.Return(packetArray);
					return false;

				case DavePendingAudioBehavior.Throw:
					ArrayPool<byte>.Shared.Return(packetArray);
					throw new InvalidOperationException($"DAVE media is not ready (state={this._daveSession.State}); outbound audio cannot be sent with DavePendingAudioBehavior.Throw.");
			}
		}

		byte[]? daveEncrypted = null;
		var daveEncryptSucceeded = false;
		var daveEncryptedLen = 0;
		try
		{
			if (this._daveSession is { IsActive: true }
				&& this._daveSession.TryEncrypt(opus, this._ssrc, out daveEncrypted, out var daveLen)
				&& daveLen <= packetArray.Length - Rtp.HEADER_SIZE)
			{
				daveEncryptSucceeded = true;
				daveEncryptedLen = daveLen;
				opus = packet.Slice(Rtp.HEADER_SIZE, daveLen);
				daveEncrypted.AsSpan(0, daveLen).CopyTo(opus);
			}
		}
		finally
		{
			if (daveEncrypted != null && daveEncrypted.Length > 0)
				ArrayPool<byte>.Shared.Return(daveEncrypted);
		}

		if (this._davePrepDiagLogged == 1)
		{
			this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake,
				"[DAVE] PreparePacketFromOpus encrypt result: encryptCalled={Called} encryptedLen={Len}",
				daveEncryptSucceeded, daveEncryptedLen);
			this._davePrepDiagLogged = 2;
		}

		this._sequence++;
		this._timestamp += (uint)(this.AudioFormat.SampleRate / 1000 * duration);

		// AEAD transport encryption (aead_aes256_gcm_rtpsize / aead_xchacha20_poly1305_rtpsize)
		if (Sodium.IsAeadMode(this._selectedEncryptionMode))
		{
			var sendHeaderLength = Rtp.HEADER_SIZE;

			Span<byte> nonceCounter4 = stackalloc byte[Sodium.AEAD_NONCE_SUFFIX_SIZE];
			BinaryPrimitives.WriteUInt32LittleEndian(nonceCounter4, this.GetNextNonce());

			var ciphertextDest = packet.Slice(sendHeaderLength, opus.Length);

			Span<byte> tag = stackalloc byte[Sodium.AES_GCM_TAG_SIZE];

			this._sodium.EncryptAead(opus, ciphertextDest, tag, nonceCounter4, packet[..sendHeaderLength], this._selectedEncryptionMode);

			var afterCipher = packet[(sendHeaderLength + opus.Length)..];
			tag.CopyTo(afterCipher);
			nonceCounter4.CopyTo(afterCipher[Sodium.AES_GCM_TAG_SIZE..]);

			if (Interlocked.CompareExchange(ref this._sendAeadDiagLogged, 1, 0) == 0)
			{
				var counterVal = BinaryPrimitives.ReadUInt32LittleEndian(nonceCounter4);
				Span<byte> diagNonce = stackalloc byte[12];
				BinaryPrimitives.WriteUInt32LittleEndian(diagNonce, counterVal);

				var diagCipher = packet.Slice(sendHeaderLength, Math.Min(8, opus.Length));
				var totalLen = sendHeaderLength + opus.Length + Sodium.AES_GCM_TAG_SIZE + Sodium.AEAD_NONCE_SUFFIX_SIZE;
				var diagLast20 = packet.Slice(totalLen - 20, 20);

#pragma warning disable CA1872 // Prefer 'Convert.ToHexString' and 'Convert.ToHexStringLower' over call chains based on 'BitConverter.ToString'
				this._voiceLogger.VoiceDebug(VoiceEvents.VoiceHandshake,
					"[AEAD send diag] mode={Mode} packetLen={PktLen} aeadHdrLen={HdrLen} ciphertextLen={CLen} tagLen=16 counterValue={CVal} counter=[{CBytes}] nonce=[{NBytes}]",
					this._selectedEncryptionMode, totalLen, sendHeaderLength, opus.Length,
					counterVal,
					BitConverter.ToString(nonceCounter4.ToArray()).Replace("-", ""),
					BitConverter.ToString(diagNonce.ToArray()).Replace("-", ""));
#pragma warning restore CA1872 // Prefer 'Convert.ToHexString' and 'Convert.ToHexStringLower' over call chains based on 'BitConverter.ToString'
				this._voiceLogger.VoiceDebug(VoiceEvents.VoiceHandshake,
					"[AEAD send diag] ciphertext first 8 bytes: {Bytes}",
					BitConverter.ToString(diagCipher.ToArray()));
				this._voiceLogger.VoiceDebug(VoiceEvents.VoiceHandshake,
					"[AEAD send diag] packet last 20 bytes (tag+counter): {Bytes}",
					BitConverter.ToString(diagLast20.ToArray()));
			}

			target = packetArray;
			length = sendHeaderLength + opus.Length + Sodium.AES_GCM_TAG_SIZE + Sodium.AEAD_NONCE_SUFFIX_SIZE;
			return true;
		}

		// Legacy XSalsa20 transport encryption
		Span<byte> nonce = stackalloc byte[Sodium.NonceSize];
		switch (this._selectedEncryptionMode)
		{
			case SodiumEncryptionMode.XSalsa20Poly1305:
				this._sodium.GenerateNonce(packet[..Rtp.HEADER_SIZE], nonce);
				break;

			case SodiumEncryptionMode.XSalsa20Poly1305Suffix:
				this._sodium.GenerateNonce(nonce);
				break;

			case SodiumEncryptionMode.XSalsa20Poly1305Lite:
				this._sodium.GenerateNonce(this.GetNextNonce(), nonce);
				break;

			default:
				ArrayPool<byte>.Shared.Return(packetArray);
				throw new("Unsupported encryption mode.");
		}

		Span<byte> encrypted = stackalloc byte[Sodium.CalculateTargetSize(opus)];
		this._sodium.Encrypt(opus, encrypted, nonce);
		encrypted.CopyTo(packet[Rtp.HEADER_SIZE..]);
		packet = packet[..this._rtp.CalculatePacketSize(encrypted.Length, this._selectedEncryptionMode)];
		this._sodium.AppendNonce(nonce, packet, this._selectedEncryptionMode);

		target = packetArray;
		length = packet.Length;
		return true;
	}

	/// <summary>
	///     Runs the outbound audio sender loop.
	/// </summary>
	/// <returns>A Task.</returns>
	private async Task VoiceSenderTask()
	{
		var token = this.SENDER_TOKEN;
		var reader = this._transmitChannel.Reader;

		byte[]? data = null;
		var length = 0;

		var synchronizerTicks = (double)Stopwatch.GetTimestamp();
		var synchronizerResolution = Stopwatch.Frequency * 0.005;
		var tickResolution = 10_000_000.0 / Stopwatch.Frequency;
		this._voiceLogger.VoiceDebug(VoiceEvents.Misc, "Timer accuracy: {Frequency}/{SynchronizerResolution} (high resolution? {IsHighResolution})", Stopwatch.Frequency, synchronizerResolution, Stopwatch.IsHighResolution);

		while (!token.IsCancellationRequested)
		{
			try
			{
				await this._pauseEvent.WaitAsync().WaitAsync(token).ConfigureAwait(false);
				token.ThrowIfCancellationRequested();
				var hasPacket = reader.TryRead(out var rawPacket);
				if (hasPacket)
				{
					this._queueCount--;

					if (this._playingWait == null || this._playingWait.Task.IsCompleted)
						this._playingWait = new(TaskCreationOptions.RunContinuationsAsynchronously);

					if (Interlocked.CompareExchange(ref this._sendDiagLogged, 1, 0) == 0)
						this._voiceLogger.VoiceDebug(VoiceEvents.Misc, "[VoiceSend] Dequeued PCM frame pcmLen={PcmLen}", rawPacket.Bytes.Length);
				}

				if (hasPacket)
				{
					if (rawPacket.IsPreEncodedOpus)
					{
						hasPacket = this.PreparePacketFromOpus(rawPacket.Bytes.Span, rawPacket.Duration, out data, out length);
					}
					else
					{
						var pcmLenBeforePrepare = rawPacket.Bytes.Length;
						hasPacket = this.PreparePacket(rawPacket.Bytes.Span, out data, out length);

						if (this._sendDiagLogged == 1)
						{
							if (hasPacket)
								this._voiceLogger.VoiceDebug(VoiceEvents.Misc, "[VoiceSend] PreparePacket result={Result} packetLen={PacketLen}", hasPacket, length);
							else
								this._voiceLogger.VoiceDebug(VoiceEvents.VoiceSendFailure, "[VoiceSend] PreparePacket returned false — mode={Mode} pcmLen={PcmLen}", this._selectedEncryptionMode, pcmLenBeforePrepare);
						}
					}

					if (rawPacket.RentedBuffer is not null)
						ArrayPool<byte>.Shared.Return(rawPacket.RentedBuffer);
				}

				var durationModifier = hasPacket ? rawPacket.Duration / 5 : 4;
				var cts = Math.Max(Stopwatch.GetTimestamp() - synchronizerTicks, 0);
				if (cts < synchronizerResolution * durationModifier)
					await Task.Delay(TimeSpan.FromTicks((long)(((synchronizerResolution * durationModifier) - cts) * tickResolution)), CancellationToken.None).ConfigureAwait(false);

				synchronizerTicks += synchronizerResolution * durationModifier;

				if (!hasPacket)
					continue;

				await this.SendSpeakingAsync(this._speakingFlags is not SpeakingFlags.NotSpeaking ? this._speakingFlags : SpeakingFlags.Microphone).ConfigureAwait(false);
				ArgumentNullException.ThrowIfNull(data);
				if (this._sendDiagLogged == 1)
					this._voiceLogger.VoiceDebug(VoiceEvents.Misc, "[VoiceSend] UDP SendAsync packetLen={PacketLen} ssrc={Ssrc}", length, this._ssrc);
				await this._udpClient.SendAsync(data, length).ConfigureAwait(false);
			Interlocked.Increment(ref this._audioSenderPacketCount);
			Interlocked.Add(ref this._audioSenderOctetCount, CalculateAudioPayloadLength(length, this._selectedEncryptionMode));
				ArrayPool<byte>.Shared.Return(data);
				data = null;

				if (!rawPacket.Silence && this._queueCount is 0)
				{
					var nullpcm = new byte[this.AudioFormat.CalculateSampleSize(20)];
					for (var i = 0; i < 3; i++)
					{
						var nullpacket = new byte[nullpcm.Length];
						var nullpacketmem = nullpacket.AsMemory();
						await this.EnqueuePacketAsync(new(nullpacketmem, 20, true), token).ConfigureAwait(false);
					}
				}
				else if (this._queueCount is 0)
				{
					this._speakingFlags = SpeakingFlags.NotSpeaking;
					await this.SendSpeakingAsync(this._speakingFlags).ConfigureAwait(false);
					this._playingWait?.SetResult(true);
				}
			}
			catch (OperationCanceledException) when (token.IsCancellationRequested)
			{
				break;
			}
			catch (Exception ex)
			{
				this._discord.DiagnosticsSink.CaptureException("DisCatSharp.Voice", ex);
				// Return any rented packet buffer before logging to avoid a pool leak.
				if (data != null)
				{
					ArrayPool<byte>.Shared.Return(data);
					data = null;
				}

				this._discord.Logger.LogError(VoiceEvents.VoiceSendFailure, ex, "Exception in voice sender task");
			}
		}
	}

	/// <summary>
	///     Decrypts and decodes a received RTP packet into PCM.
	/// </summary>
	/// <param name="data">Raw RTP packet bytes from UDP.</param>
	/// <param name="opus">Scratch buffer used for decoded Opus payload data.</param>
	/// <param name="pcm">Scratch buffer used for decoded PCM data.</param>
	/// <param name="pcmPackets">Output list containing concealment frames plus the decoded frame.</param>
	/// <param name="voiceSender">Resolved sender state for this packet.</param>
	/// <param name="outputFormat">Output PCM format for decoded frames.</param>
	/// <param name="missingFrames">Number of missing frames detected before the decoded packet.</param>
	/// <param name="sequence">Unwrapped sequence number for the decoded packet.</param>
	/// <returns><see langword="true"/> when decode succeeded; otherwise <see langword="false"/>.</returns>
	private bool ProcessPacket(ReadOnlySpan<byte> data, ref Memory<byte> opus, ref Memory<byte> pcm, List<ReadOnlyMemory<byte>> pcmPackets,
		[NotNullWhen(true)] out AudioSender? voiceSender, out AudioFormat outputFormat, out int missingFrames, out ulong sequence)
	{
		voiceSender = null;
		outputFormat = default;
		missingFrames = 0;
		sequence = 0;

		if (Rtp.IsOtherMedia(data))
			return false;

		if (!this._rtp.IsRtpHeader(data))
		{
			this.PublishVoicePacketDropped(VoicePacketDropReason.MalformedRtp, 0, null, null, "invalid RTP header");
			return false;
		}

		this._rtp.DecodeHeader(data, out var shortSequence, out _, out var ssrc, out var hasExtension);

		if (!this._transmittingSsrCs.TryGetValue(ssrc, out var vtx))
		{
			var decoder = this._opus.CreateDecoder();

			vtx = new(ssrc, decoder)
			{
				// user isn't present as we haven't received a speaking event yet.
				User = null
			};

			this._transmittingSsrCs.TryAdd(ssrc, vtx);
		}

		voiceSender = vtx;
		sequence = vtx.GetTrueSequenceAfterWrapping(shortSequence);
		ushort gap = 0;
		if (vtx.LastTrueSequence is { } lastTrueSequence)
		{
			if (sequence <= lastTrueSequence) // out-of-order packet; discard
			{
				this.PublishVoicePacketDropped(VoicePacketDropReason.OutOfOrder, ssrc, sequence, vtx, "sequence older than last accepted packet");
				return false;
			}

			gap = (ushort)(sequence - 1 - lastTrueSequence);
			missingFrames = gap;
			if (gap >= 5)
				this._discord.Logger.LogWarning(VoiceEvents.VoiceReceiveFailure, "5 or more voice packets were dropped when receiving");
		}

		var opusSpan = Span<byte>.Empty;
		byte[]? daveDecrypted = null;
		try
		{
			var extensionLength = 0;
			if (Sodium.IsAeadMode(this._selectedEncryptionMode))
			{
				if (!Rtp.TryGetAeadLayout(data, out var headerLength, out extensionLength))
				{
					this.PublishVoicePacketDropped(VoicePacketDropReason.MalformedRtp, ssrc, sequence, vtx, "AEAD packet too small");
					return false;
				}

				var tagOffset = data.Length - Sodium.AES_GCM_TAG_SIZE - Sodium.AEAD_NONCE_SUFFIX_SIZE;
				var ciphertextLength = tagOffset - headerLength;
				opusSpan = opus.Span[..ciphertextLength];
				this._sodium.DecryptAead(data[headerLength..tagOffset], opusSpan,
					data.Slice(tagOffset, Sodium.AES_GCM_TAG_SIZE), data[^Sodium.AEAD_NONCE_SUFFIX_SIZE..],
					data[..headerLength], this._selectedEncryptionMode);

				if (Interlocked.CompareExchange(ref this._aeadDiagLogged, 1, 0) == 0)
					this._voiceLogger.VoiceDebug(VoiceEvents.VoiceDispatch,
						"[AEAD recv diag] mode={Mode} pktLen={PacketLength} headerLen={HeaderLength} extensionLen={ExtensionLength}",
						this._selectedEncryptionMode, data.Length, headerLength, extensionLength);
			}
			else
			{
				// Legacy modes encrypt the entire extension, including its preamble.
				var csrcLength = (data[0] & 0x0F) * 4;
				if (Rtp.HEADER_SIZE + csrcLength > data.Length)
				{
					this.PublishVoicePacketDropped(VoicePacketDropReason.MalformedRtp, ssrc, sequence, vtx, "truncated CSRC list");
					return false;
				}

				Span<byte> nonce = stackalloc byte[Sodium.NonceSize];
				this._sodium.GetNonce(data, nonce, this._selectedEncryptionMode);
				this._rtp.GetDataFromPacket(data, out var encryptedOpus, this._selectedEncryptionMode);
				opusSpan = opus.Span[..Sodium.CalculateSourceSize(encryptedOpus)];
				this._sodium.Decrypt(encryptedOpus, opusSpan, nonce);
				extensionLength = csrcLength;
				if (hasExtension)
				{
					if (opusSpan.Length < csrcLength + 4)
					{
						this.PublishVoicePacketDropped(VoicePacketDropReason.MalformedExtension, ssrc, sequence, vtx, "truncated legacy RTP extension");
						return false;
					}

					var extensionPreamble = opusSpan.Slice(csrcLength, 4);
					if (BinaryPrimitives.ReadUInt16BigEndian(extensionPreamble) != 0xBEDE)
					{
						this.PublishVoicePacketDropped(VoicePacketDropReason.MalformedExtension, ssrc, sequence, vtx, "unsupported legacy RTP extension profile");
						return false;
					}

					extensionLength += 4 + BinaryPrimitives.ReadUInt16BigEndian(extensionPreamble[2..]) * 4;
				}
			}

			if (!Rtp.TryStripPayloadFraming(ref opusSpan, extensionLength, (data[0] & 0x20) != 0))
			{
				this.PublishVoicePacketDropped(VoicePacketDropReason.MalformedExtension, ssrc, sequence, vtx, "invalid RTP extension or padding length");
				return false;
			}

			// DAVE E2EE: once DAVE is negotiated, we should only attempt Opus decode on successfully
			// decrypted SFrame payloads. Passing encrypted bytes to Opus causes invalid packets and
			// can destabilize receive.
			if (this._daveSession is not null && !DaveFrameProcessor.IsSignalFrame(opusSpan))
			{
				if (!this._daveSession.IsMediaReady)
				{
					if (Interlocked.CompareExchange(ref this._daveRecvPendingDropDiagLogged, 1, 0) == 0)
						this._voiceLogger.VoiceDebug(VoiceEvents.VoiceReceiveFailure,
							"[DAVE] Dropping inbound packet while session is pending");

					this.PublishVoicePacketDropped(VoicePacketDropReason.DavePending, ssrc, sequence, vtx, "dave media is not ready");
					return false;
				}

				if (vtx.Id == 0)
				{
					if (Interlocked.CompareExchange(ref this._daveRecvMissingSenderDropDiagLogged, 1, 0) == 0)
						this._voiceLogger.VoiceDebug(VoiceEvents.VoiceReceiveFailure,
							"[DAVE] Dropping inbound packet for SSRC {Ssrc}: sender mapping not ready", ssrc);

					this.PublishVoicePacketDropped(VoicePacketDropReason.MissingSenderMapping, ssrc, sequence, vtx, "sender mapping missing for SSRC");
					return false;
				}

				if (this._daveSession.TryDecrypt(vtx.Id, opusSpan, out daveDecrypted, out var daveLen))
					opusSpan = daveDecrypted.AsSpan(0, daveLen);
				else
				{
					if (Interlocked.CompareExchange(ref this._daveRecvMissingRatchetDropDiagLogged, 1, 0) == 0)
						this._voiceLogger.VoiceDebug(VoiceEvents.VoiceReceiveFailure,
							"[DAVE] Dropping inbound packet for SSRC {Ssrc}: no decryptor mapping for user {UserId}", ssrc, vtx.Id);

					this.PublishVoicePacketDropped(VoicePacketDropReason.MissingRatchet, ssrc, sequence, vtx, $"no decryptor mapping for user {vtx.Id}");
					return false;
				}
			}

			switch (gap)
			{
				case 1:
				{
					var lastSampleCount = this._opus.GetLastPacketSampleCount(vtx.Decoder);
					var fecpcm = new byte[this.AudioFormat.SampleCountToSampleSize(lastSampleCount)];
					var fecpcmMem = fecpcm.AsSpan();
					this._opus.Decode(vtx.Decoder, opusSpan, ref fecpcmMem, true, out _);
					pcmPackets.Add(fecpcm.AsMemory(0, fecpcmMem.Length));
					break;
				}
				case > 1:
				{
					var lastSampleCount = this._opus.GetLastPacketSampleCount(vtx.Decoder);
					for (var i = 0; i < gap; i++)
					{
						var fecpcm = new byte[this.AudioFormat.SampleCountToSampleSize(lastSampleCount)];
						var fecpcmMem = fecpcm.AsSpan();
						this._opus.ProcessPacketLoss(vtx.Decoder, lastSampleCount, ref fecpcmMem);
						pcmPackets.Add(fecpcm.AsMemory(0, fecpcmMem.Length));
					}

					break;
				}
			}

			var pcmSpan = pcm.Span;
			try
			{
				this._opus.Decode(vtx.Decoder, opusSpan, ref pcmSpan, false, out outputFormat);
			}
			catch (Exception ex)
			{
				this._voiceLogger.VoiceDebug(VoiceEvents.VoiceReceiveFailure, ex,
					"[VoiceRecv] Dropping undecodable Opus packet: ssrc={Ssrc} seq={Seq} len={Len}",
					ssrc, sequence, opusSpan.Length);
				this.PublishVoicePacketDropped(VoicePacketDropReason.DecodeFailure, ssrc, sequence, vtx, ex.GetType().Name);
				return false;
			}

			opusSpan.CopyTo(opus.Span);
			opus = opus[..opusSpan.Length];
			pcm = pcm[..pcmSpan.Length];
			vtx.LastTrueSequence = sequence;
		}
		finally
		{
			if (daveDecrypted != null && daveDecrypted.Length > 0)
				ArrayPool<byte>.Shared.Return(daveDecrypted);
		}

		return true;
	}

	/// <summary>
	///     Handles a single inbound UDP voice packet and publishes decoded voice events.
	/// </summary>
	/// <param name="data">Raw UDP packet data.</param>
	/// <returns>A task representing packet handling and event dispatch.</returns>
	private async Task ProcessVoicePacket(byte[] data)
	{
		if (data.Length < 13) // minimum packet length
			return;

		try
		{
			var pcm = new byte[this.AudioFormat.CalculateMaximumFrameSize()];
			var pcmMem = pcm.AsMemory();
			var opus = new byte[pcm.Length];
			var opusMem = opus.AsMemory();
			var pcmFillers = new List<ReadOnlyMemory<byte>>();
			if (!this.ProcessPacket(data, ref opusMem, ref pcmMem, pcmFillers, out var vtx, out var audioFormat, out var missingFrames, out var sequence))
				return;

			for (var i = 0; i < pcmFillers.Count; i++)
			{
				var pcmFiller = pcmFillers[i];
				await this._voiceReceived.InvokeAsync(this, new(this._discord.ServiceProvider)
				{
					Ssrc = vtx.Ssrc,
					User = vtx.User,
					PcmData = pcmFiller,
					OpusData = Array.Empty<byte>().AsMemory(),
					AudioFormat = audioFormat,
					AudioDuration = audioFormat.CalculateSampleDuration(pcmFiller.Length),
					Sequence = sequence >= (ulong)(pcmFillers.Count - i) ? sequence - (ulong)(pcmFillers.Count - i) : 0,
					MissingFrames = 1,
					IsConcealmentFrame = true
				}).ConfigureAwait(false);
			}

			await this._voiceReceived.InvokeAsync(this, new(this._discord.ServiceProvider)
			{
				Ssrc = vtx.Ssrc,
				User = vtx.User,
				PcmData = pcmMem,
				OpusData = opusMem,
				AudioFormat = audioFormat,
				AudioDuration = audioFormat.CalculateSampleDuration(pcmMem.Length),
				Sequence = sequence,
				MissingFrames = missingFrames,
				IsConcealmentFrame = false
			}).ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			this._discord.DiagnosticsSink.CaptureException("DisCatSharp.Voice", ex);
			this._discord.Logger.LogError(VoiceEvents.VoiceReceiveFailure, ex, "Exception occurred when decoding incoming audio data");
		}
	}

	/// <summary>
	///     Handles an incoming UDP keepalive response and updates ping metrics.
	/// </summary>
	/// <param name="data">Raw 8-byte UDP keepalive payload.</param>
	private void ProcessKeepalive(byte[] data)
	{
		try
		{
			var keepalive = BinaryPrimitives.ReadUInt64LittleEndian(data);

			if (!this._keepaliveTimestamps.TryRemove(keepalive, out var timestamp))
				return;

			var tdelta = (int)((Stopwatch.GetTimestamp() - timestamp) / (double)Stopwatch.Frequency * 1000);
			this._voiceLogger.VoiceDebug(VoiceEvents.VoiceKeepalive, "Received UDP keepalive {KeepAlive} (ping {TimeDelta}ms)", keepalive, tdelta);
			Volatile.Write(ref this._udpPing, tdelta);
		}
		catch (Exception ex)
		{
			this._discord.DiagnosticsSink.CaptureException("DisCatSharp.Voice", ex);
			this._discord.Logger.LogError(VoiceEvents.VoiceKeepalive, ex, "Exception occurred when handling keepalive");
		}
	}

	/// <summary>
	///     Runs the UDP receive loop for voice RTP and keepalive packets.
	/// </summary>
	/// <returns>A task representing the lifetime of the receiver loop.</returns>
	private async Task UdpReceiverTask()
	{
		var token = this.RECEIVER_TOKEN;

		while (!token.IsCancellationRequested)
		{
			try
			{
				var data = await this._udpClient.ReceiveAsync(token).ConfigureAwait(false);
				token.ThrowIfCancellationRequested();
				if (data.Length is 8)
					this.ProcessKeepalive(data);
				else if (this._isInitialized)
				{
					if (IsRtcpPacket(data))
						await this.ProcessRtcpPacketAsync(data).ConfigureAwait(false);
					else
					{
						var payloadType = data.Length >= 2 ? data[1] & 0x7F : -1;
						var videoCodec = this._configuration.VideoCodecs.FirstOrDefault(codec => codec.Decode
							&& (codec.PayloadType == payloadType || codec.RtxPayloadType == payloadType));
						if (this._configuration.EnableVideo && videoCodec is not null)
							await this.ProcessVideoPacket(data, videoCodec).ConfigureAwait(false);
						else if (this._configuration.EnableIncoming)
							await this.ProcessVoicePacket(data).ConfigureAwait(false);
					}
				}
			}
			catch (OperationCanceledException) when (token.IsCancellationRequested)
			{
				break;
			}
			catch (Exception ex)
			{
				this._discord.DiagnosticsSink.CaptureException("DisCatSharp.Voice", ex);
				this._discord.Logger.LogError(VoiceEvents.VoiceReceiveFailure, ex, "Exception in UDP receiver task");
			}
		}
	}

	/// <summary>
	///     Decrypts transport protection, reorders and depacketizes an encoded video access unit, applies DAVE decryption, and raises its event.
	/// </summary>
	/// <param name="data">Raw UDP datagram.</param>
	/// <param name="codec">The configured codec selected by the RTP payload type.</param>
	private async Task ProcessVideoPacket(byte[] data, VoiceVideoCodecConfiguration codec)
	{
		if (data.Length < Rtp.HEADER_SIZE + 1 || (data[0] & 0xC0) != 0x80
			|| !string.Equals(codec.Name, "H264", StringComparison.OrdinalIgnoreCase)
			&& !string.Equals(codec.Name, "VP8", StringComparison.OrdinalIgnoreCase)
			&& !string.Equals(codec.Name, "VP9", StringComparison.OrdinalIgnoreCase)
			&& !string.Equals(codec.Name, "H265", StringComparison.OrdinalIgnoreCase)
			&& !string.Equals(codec.Name, "AV1", StringComparison.OrdinalIgnoreCase))
			return;

		var sequence = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(2));
		var timestamp = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4));
		var ssrc = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(8));
		if (!this._remoteVideoStreams.TryGetValue(ssrc, out var userId))
			return;
		var isRtx = this._remoteVideoRtxStreams.TryGetValue(ssrc, out var primarySsrc);
		if (isRtx != (codec.RtxPayloadType == (data[1] & 0x7F)))
			return;
		if (!isRtx)
			primarySsrc = ssrc;

		var payloadBuffer = ArrayPool<byte>.Shared.Rent(data.Length);
		try
		{
			var extensionLength = 0;
			var payloadLength = 0;
			if (Sodium.IsAeadMode(this._selectedEncryptionMode))
			{
				if (!Rtp.TryGetAeadLayout(data, out var headerLength, out extensionLength))
					return;
				var tagOffset = data.Length - Sodium.AES_GCM_TAG_SIZE - Sodium.AEAD_NONCE_SUFFIX_SIZE;
				var ciphertextLength = tagOffset - headerLength;
				if (ciphertextLength <= 0 || ciphertextLength > payloadBuffer.Length)
					return;
				this._sodium!.DecryptAead(data.AsSpan(headerLength, ciphertextLength), payloadBuffer.AsSpan(0, ciphertextLength),
					data.AsSpan(tagOffset, Sodium.AES_GCM_TAG_SIZE), data.AsSpan(data.Length - Sodium.AEAD_NONCE_SUFFIX_SIZE),
					data.AsSpan(0, headerLength), this._selectedEncryptionMode);
				payloadLength = ciphertextLength;
			}
			else
			{
				var csrcLength = (data[0] & 0x0F) * 4;
				if (Rtp.HEADER_SIZE + csrcLength > data.Length)
					return;
				Span<byte> nonce = stackalloc byte[Sodium.NonceSize];
				this._sodium!.GetNonce(data, nonce, this._selectedEncryptionMode);
				this._rtp.GetDataFromPacket(data, out var encryptedMedia, this._selectedEncryptionMode);
				var clearLength = Sodium.CalculateSourceSize(encryptedMedia);
				if (clearLength <= 0 || clearLength > payloadBuffer.Length)
					return;
				this._sodium.Decrypt(encryptedMedia, payloadBuffer.AsSpan(0, clearLength), nonce);
				payloadLength = clearLength;
				extensionLength = csrcLength;
				if ((data[0] & 0x10) != 0)
				{
					if (payloadLength < csrcLength + 4)
						return;
					var extensionPreamble = payloadBuffer.AsSpan(csrcLength, 4);
					if (BinaryPrimitives.ReadUInt16BigEndian(extensionPreamble) != 0xBEDE)
						return;
					extensionLength += 4 + BinaryPrimitives.ReadUInt16BigEndian(extensionPreamble[2..]) * 4;
				}
			}

			var payload = payloadBuffer.AsSpan(0, payloadLength);
			if (!Rtp.TryStripPayloadFraming(ref payload, extensionLength, (data[0] & 0x20) != 0))
				return;
			if (isRtx)
			{
				// RFC 4588 RTX payloads prefix the original media sequence number before the original payload.
				if (payload.Length <= sizeof(ushort))
					return;
				sequence = BinaryPrimitives.ReadUInt16BigEndian(payload);
				payload = payload[sizeof(ushort)..];
			}

			if (!this._videoRtpReceiveStates.TryGetValue(primarySsrc, out var receiveState))
				this._videoRtpReceiveStates[primarySsrc] = receiveState = new();
			var receivedPacket = new VideoRtpReceivedPacket(sequence, timestamp, (data[1] & 0x80) != 0, payload.ToArray());
			if (!receiveState.Push(receivedPacket, out var readyPackets, out var missingSequences))
				return;
			if (missingSequences.Count > 0)
				await this.SendGenericNackAsync(primarySsrc, missingSequences).ConfigureAwait(false);

			foreach (var readyPacket in readyPackets)
				await this.ProcessOrderedVideoPacketAsync(readyPacket, codec, userId, primarySsrc).ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			this._discord.DiagnosticsSink.CaptureException("DisCatSharp.Voice", ex);
			this._discord.Logger.LogError(VoiceEvents.VoiceReceiveFailure, ex, "Exception occurred while receiving video data");
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(payloadBuffer);
		}
	}

	/// <summary>
	///     Depacketizes one packet after sequence reordering, decrypts a complete DAVE frame, and dispatches it.
	/// </summary>
	/// <param name="packet">The next ordered packet for the remote video stream.</param>
	/// <param name="codec">The negotiated codec for the stream.</param>
	/// <param name="userId">The remote stream owner.</param>
	/// <param name="primarySsrc">The primary media SSRC, including when the input arrived over RTX.</param>
	/// <returns>A task representing depacketization and frame dispatch.</returns>
	private async Task ProcessOrderedVideoPacketAsync(VideoRtpReceivedPacket packet, VoiceVideoCodecConfiguration codec, ulong userId, uint primarySsrc)
	{
		var payload = packet.Payload.AsSpan();
		byte[]? accessUnit;
		if (string.Equals(codec.Name, "H264", StringComparison.OrdinalIgnoreCase))
		{
			if (!this._videoDepacketizers.TryGetValue(primarySsrc, out var depacketizer))
				this._videoDepacketizers[primarySsrc] = depacketizer = new();
			if (!depacketizer.TryPush(payload, packet.Timestamp, packet.Sequence, packet.Marker, out accessUnit))
				return;
		}
		else if (string.Equals(codec.Name, "H265", StringComparison.OrdinalIgnoreCase))
		{
			if (!this._h265Depacketizers.TryGetValue(primarySsrc, out var depacketizer))
				this._h265Depacketizers[primarySsrc] = depacketizer = new();
			if (!depacketizer.TryPush(payload, packet.Timestamp, packet.Sequence, packet.Marker, out accessUnit))
				return;
		}
		else if (string.Equals(codec.Name, "VP9", StringComparison.OrdinalIgnoreCase))
		{
			if (!this._vp9Depacketizers.TryGetValue(primarySsrc, out var depacketizer))
				this._vp9Depacketizers[primarySsrc] = depacketizer = new();
			if (!depacketizer.TryPush(payload, packet.Timestamp, packet.Sequence, packet.Marker, out accessUnit))
				return;
		}
		else if (string.Equals(codec.Name, "AV1", StringComparison.OrdinalIgnoreCase))
		{
			if (!this._av1Depacketizers.TryGetValue(primarySsrc, out var depacketizer))
				this._av1Depacketizers[primarySsrc] = depacketizer = new();
			if (!depacketizer.TryPush(payload, packet.Timestamp, packet.Sequence, packet.Marker, out accessUnit))
				return;
		}
		else
		{
			if (!this._vp8Depacketizers.TryGetValue(primarySsrc, out var depacketizer))
				this._vp8Depacketizers[primarySsrc] = depacketizer = new();
			if (!depacketizer.TryPush(payload, packet.Timestamp, packet.Sequence, packet.Marker, out accessUnit))
				return;
		}

		var frame = accessUnit!;
		byte[]? decryptedFrame = null;
		try
		{
			if (this._daveSession is { IsActive: true })
			{
				if (!this._daveSession.IsMediaReady || !this._daveSession.TryDecrypt(userId, frame, 1, out decryptedFrame, out var decryptedLength))
					return;
				frame = decryptedFrame.AsSpan(0, decryptedLength).ToArray();
			}

			await this._videoFrameReceived.InvokeAsync(this, new(this._discord.ServiceProvider)
			{
				UserId = userId,
				Ssrc = primarySsrc,
				Timestamp = packet.Timestamp,
				Codec = codec.Name,
				EncodedData = frame
			}).ConfigureAwait(false);
		}
		finally
		{
			if (decryptedFrame is { Length: > 0 })
				ArrayPool<byte>.Shared.Return(decryptedFrame);
		}
	}

	/// <summary>
	///     Authenticates and handles one RTP-size AEAD protected RTCP packet.
	/// </summary>
	/// <param name="data">The protected RTCP datagram.</param>
	/// <returns>A task representing RTCP processing.</returns>
	private async Task ProcessRtcpPacketAsync(byte[] data)
	{
		if (!Sodium.IsAeadMode(this._selectedEncryptionMode) || this._sodium is null
			|| data.Length < 4 + Sodium.AES_GCM_TAG_SIZE + Sodium.AEAD_NONCE_SUFFIX_SIZE)
			return;

		var tagOffset = data.Length - Sodium.AES_GCM_TAG_SIZE - Sodium.AEAD_NONCE_SUFFIX_SIZE;
		var encryptedLength = tagOffset - 4;
		if (encryptedLength <= 0)
			return;

		var plain = new byte[4 + encryptedLength];
		data.AsSpan(0, 4).CopyTo(plain);
		this._sodium.DecryptAead(data.AsSpan(4, encryptedLength), plain.AsSpan(4),
			data.AsSpan(tagOffset, Sodium.AES_GCM_TAG_SIZE), data.AsSpan(data.Length - Sodium.AEAD_NONCE_SUFFIX_SIZE),
			data.AsSpan(0, 4), this._selectedEncryptionMode);

		if ((plain.Length & 3) != 0 || (plain[0] & 0xC0) != 0x80 || plain[1] is < 200 or > 206)
			return;
		BinaryPrimitives.WriteUInt16BigEndian(plain.AsSpan(2), checked((ushort)(plain.Length / 4 - 1)));

		var packetType = plain[1];
		var count = plain[0] & 0x1F;
		if (packetType == 201)
		{
			this._voiceLogger.VoiceDebug(VoiceEvents.Misc,
				"[Voice RTCP] Received authenticated Receiver Report: reportBlocks={ReportBlocks} senderSsrc={SenderSsrc}",
				count, plain.Length >= 8 ? BinaryPrimitives.ReadUInt32BigEndian(plain.AsSpan(4)) : 0);
			return;
		}

		// RTPFB with FMT=1 is Generic NACK. Each FCI entry contains a PID and a 16-bit BLP.
		if (packetType != 205 || count != 1 || plain.Length < 16)
			return;

		var mediaSsrc = BinaryPrimitives.ReadUInt32BigEndian(plain.AsSpan(8));
		var paddingLength = (plain[0] & 0x20) != 0 ? plain[^1] : 0;
		if ((plain[0] & 0x20) != 0 && (paddingLength == 0 || paddingLength > plain.Length - 12))
			return;
		var fciEnd = plain.Length - paddingLength;
		if (fciEnd < 16 || ((fciEnd - 12) & 3) != 0)
			return;

		for (var cursor = 12; cursor + 4 <= fciEnd; cursor += 4)
		{
			var packetId = BinaryPrimitives.ReadUInt16BigEndian(plain.AsSpan(cursor));
			var bitmask = BinaryPrimitives.ReadUInt16BigEndian(plain.AsSpan(cursor + 2));
			await this.RetransmitVideoPacketAsync(mediaSsrc, packetId).ConfigureAwait(false);
			for (var bit = 0; bit < 16; bit++)
				if ((bitmask & (1 << bit)) != 0)
					await this.RetransmitVideoPacketAsync(mediaSsrc, unchecked((ushort)(packetId + bit + 1))).ConfigureAwait(false);
		}
	}

	/// <summary>
	///     Sends authenticated Generic NACK feedback for a bounded set of missing video RTP packets.
	/// </summary>
	/// <param name="mediaSsrc">The primary remote video SSRC with missing packets.</param>
	/// <param name="missingSequences">Missing original media sequence numbers in receive order.</param>
	/// <returns>A task representing the protected RTCP send, when supported by the selected transport mode.</returns>
	private async Task SendGenericNackAsync(uint mediaSsrc, IReadOnlyList<ushort> missingSequences)
	{
		if (!Sodium.IsAeadMode(this._selectedEncryptionMode) || this._sodium is null || this._ssrc == 0 || missingSequences.Count == 0)
			return;

		var groups = new List<(ushort PacketId, ushort Bitmask)>();
		for (var index = 0; index < missingSequences.Count;)
		{
			var packetId = missingSequences[index++];
			ushort bitmask = 0;
			while (index < missingSequences.Count)
			{
				var distance = unchecked((ushort)(missingSequences[index] - packetId));
				if (distance is 0 or > 16)
					break;
				bitmask |= (ushort)(1 << (distance - 1));
				index++;
			}
			groups.Add((packetId, bitmask));
		}

		var plaintextLength = 12 + groups.Count * 4;
		var report = new byte[plaintextLength + Sodium.AES_GCM_TAG_SIZE + Sodium.AEAD_NONCE_SUFFIX_SIZE];
		report[0] = 0x81; // V=2, FMT=1 (Generic NACK)
		report[1] = 205; // RTPFB
		BinaryPrimitives.WriteUInt16BigEndian(report.AsSpan(2), checked((ushort)(plaintextLength / 4 - 1)));
		BinaryPrimitives.WriteUInt32BigEndian(report.AsSpan(4), this._ssrc);
		BinaryPrimitives.WriteUInt32BigEndian(report.AsSpan(8), mediaSsrc);
		var cursor = 12;
		foreach (var (packetId, bitmask) in groups)
		{
			BinaryPrimitives.WriteUInt16BigEndian(report.AsSpan(cursor), packetId);
			BinaryPrimitives.WriteUInt16BigEndian(report.AsSpan(cursor + 2), bitmask);
			cursor += 4;
		}

		var header = report.AsSpan(0, 4);
		var body = report.AsSpan(4, plaintextLength - 4);
		var counter = report.AsSpan(report.Length - Sodium.AEAD_NONCE_SUFFIX_SIZE);
		BinaryPrimitives.WriteUInt32LittleEndian(counter, this.GetNextNonce());
		var tag = report.AsSpan(report.Length - Sodium.AEAD_NONCE_SUFFIX_SIZE - Sodium.AES_GCM_TAG_SIZE, Sodium.AES_GCM_TAG_SIZE);
		this._sodium.EncryptAead(body, body, tag, counter, header, this._selectedEncryptionMode);
		await this._udpClient.SendAsync(report, report.Length).ConfigureAwait(false);
		this._voiceLogger.VoiceTrace(VoiceEvents.Misc,
			"[Voice RTCP] Sent Generic NACK: mediaSsrc={MediaSsrc} requestedPackets={RequestedPackets}",
			mediaSsrc, missingSequences.Count);
	}

	/// <summary>
	///     Retransmits a retained video packet using RFC 4588 RTX framing when negotiated.
	/// </summary>
	/// <param name="mediaSsrc">The primary video SSRC named by the feedback packet.</param>
	/// <param name="originalSequence">The missing primary RTP sequence number.</param>
	/// <returns>A task representing retransmission.</returns>
	private async Task RetransmitVideoPacketAsync(uint mediaSsrc, ushort originalSequence)
	{
		var stream = this._localVideoStreams.Values.FirstOrDefault(candidate => candidate.Ssrc == mediaSsrc);
		var rtxSsrc = stream is null ? null : GetRtxSsrc(stream);
		var codec = this._configuration.VideoCodecs.FirstOrDefault(candidate => candidate.RtxPayloadType.HasValue
			&& string.Equals(candidate.Name, this._negotiatedVideoCodec, StringComparison.OrdinalIgnoreCase));
		if (stream is null || rtxSsrc is not > 0 || codec?.RtxPayloadType is not { } rtxPayloadType
			|| !this._videoRtpStates.TryGetValue(stream.Rid, out var state))
			return;

		await this._videoSendSemaphore.WaitAsync(this.RECEIVER_TOKEN).ConfigureAwait(false);
		try
		{
			if (!state.TryGet(originalSequence, out var originalPayload, out var timestamp, out var marker))
				return;

			var rtxPayload = new byte[sizeof(ushort) + originalPayload.Length];
			BinaryPrimitives.WriteUInt16BigEndian(rtxPayload, originalSequence);
			originalPayload.CopyTo(rtxPayload, sizeof(ushort));
			var packet = this.PrepareVideoRtpPacket(rtxPayload, rtxPayloadType, rtxSsrc.Value, stream.Rid,
				state.RtxSequence++, timestamp, marker, out var packetLength, repaired: true);
			try
			{
				await this._udpClient.SendAsync(packet, packetLength).ConfigureAwait(false);
				this._voiceLogger.VoiceTrace(VoiceEvents.Misc,
					"[Voice RTCP] Sent RTX packet: mediaSsrc={MediaSsrc} rtxSsrc={RtxSsrc} originalSequence={OriginalSequence}",
					mediaSsrc, rtxSsrc.Value, originalSequence);
			}
			finally
			{
				ArrayPool<byte>.Shared.Return(packet);
			}
		}
		finally
		{
			this._videoSendSemaphore.Release();
		}
	}

	/// <summary>
	///     Sends protected RTCP Sender Reports for outbound audio and initialized video streams.
	/// </summary>
	/// <returns>A task representing the Sender Report sends.</returns>
	private async Task SendSenderReportsAsync()
	{
		if (!this._isInitialized || !Sodium.IsAeadMode(this._selectedEncryptionMode) || this._sodium is null)
			return;

		await this._videoSendSemaphore.WaitAsync(this.KEEPALIVE_TOKEN).ConfigureAwait(false);
		try
		{
			if (this._ssrc > 0 && Interlocked.Read(ref this._audioSenderPacketCount) > 0)
				await this.SendSenderReportAsync(this._ssrc, this._timestamp,
					unchecked((uint)Interlocked.Read(ref this._audioSenderPacketCount)),
					unchecked((uint)Interlocked.Read(ref this._audioSenderOctetCount))).ConfigureAwait(false);

			foreach (var stream in this._localVideoStreams.Values)
			{
				if (stream.Ssrc is not > 0 || !this._videoRtpStates.TryGetValue(stream.Rid, out var state))
					continue;
				await this.SendSenderReportAsync(stream.Ssrc.Value, state.Timestamp, state.PacketCount, state.OctetCount).ConfigureAwait(false);
			}
		}
		finally
		{
			this._videoSendSemaphore.Release();
		}
	}

	/// <summary>Builds and sends one RTP-size AEAD protected RTCP Sender Report.</summary>
	/// <param name="ssrc">The RTP synchronization source covered by the report.</param>
	/// <param name="rtpTimestamp">The current media RTP timestamp.</param>
	/// <param name="packetCount">Number of media packets sent.</param>
	/// <param name="octetCount">Number of media payload octets sent.</param>
	/// <returns>A task representing the report send.</returns>
	private async Task SendSenderReportAsync(uint ssrc, uint rtpTimestamp, uint packetCount, uint octetCount)
	{
		var report = new byte[4 + 24 + Sodium.AES_GCM_TAG_SIZE + Sodium.AEAD_NONCE_SUFFIX_SIZE];
		report[0] = 0x80;
		report[1] = 200;
		BinaryPrimitives.WriteUInt16BigEndian(report.AsSpan(2), checked((ushort)(report.Length / 4 - 1)));
		var body = report.AsSpan(4, 24);
		BinaryPrimitives.WriteUInt32BigEndian(body, ssrc);
		var now = DateTimeOffset.UtcNow;
		var ntpSeconds = unchecked((uint)(now.ToUnixTimeSeconds() + 2_208_988_800L));
		var ntpFraction = (uint)((now.Ticks % TimeSpan.TicksPerSecond) * (4_294_967_296d / TimeSpan.TicksPerSecond));
		BinaryPrimitives.WriteUInt32BigEndian(body[4..], ntpSeconds);
		BinaryPrimitives.WriteUInt32BigEndian(body[8..], ntpFraction);
		BinaryPrimitives.WriteUInt32BigEndian(body[12..], rtpTimestamp);
		BinaryPrimitives.WriteUInt32BigEndian(body[16..], packetCount);
		BinaryPrimitives.WriteUInt32BigEndian(body[20..], octetCount);
		var counter = report.AsSpan(report.Length - Sodium.AEAD_NONCE_SUFFIX_SIZE);
		BinaryPrimitives.WriteUInt32LittleEndian(counter, this.GetNextNonce());
		var tag = report.AsSpan(report.Length - Sodium.AEAD_NONCE_SUFFIX_SIZE - Sodium.AES_GCM_TAG_SIZE, Sodium.AES_GCM_TAG_SIZE);
		this._sodium!.EncryptAead(body, body, tag, counter, report.AsSpan(0, 4), this._selectedEncryptionMode);
		await this._udpClient.SendAsync(report, report.Length).ConfigureAwait(false);
	}

	/// <summary>Calculates the clear RTP payload length from an already protected audio packet.</summary>
	/// <param name="packetLength">Length of the complete transmitted RTP datagram.</param>
	/// <param name="mode">Negotiated transport encryption mode.</param>
	/// <returns>RTP media payload length before transport encryption.</returns>
	private static long CalculateAudioPayloadLength(int packetLength, SodiumEncryptionMode mode)
	{
		var overhead = mode switch
		{
			SodiumEncryptionMode.AeadAes256GcmRtpSize or SodiumEncryptionMode.AeadXChaCha20Poly1305RtpSize => Sodium.AES_GCM_TAG_SIZE + Sodium.AEAD_NONCE_SUFFIX_SIZE,
			SodiumEncryptionMode.XSalsa20Poly1305 => 16,
			SodiumEncryptionMode.XSalsa20Poly1305Suffix => 16 + Sodium.NonceSize,
			SodiumEncryptionMode.XSalsa20Poly1305Lite => 16 + 4,
			_ => packetLength
		};
		return Math.Max(0, packetLength - Rtp.HEADER_SIZE - overhead);
	}

	/// <summary>Determines whether a datagram uses the RTP/RTCP-multiplexed packet type range.</summary>
	/// <param name="data">The received UDP datagram.</param>
	/// <returns>Whether the datagram looks like an RTCP packet.</returns>
	private static bool IsRtcpPacket(ReadOnlySpan<byte> data)
		=> data.Length >= 4 && (data[0] & 0xC0) == 0x80 && data[1] is >= 200 and <= 206;

	/// <summary>
	///     Sends a speaking status to the connected voice channel.
	/// </summary>
	/// <param name="flags">Set the speaking flags.</param>
	/// <returns>A task representing the sending operation.</returns>
	public async Task SendSpeakingAsync(SpeakingFlags flags = SpeakingFlags.Microphone)
	{
		if (!this._isInitialized)
			throw new InvalidOperationException("The connection is not initialized");

		if (this._speakingFlags != flags)
		{
			this._speakingFlags = flags;
			var pld = new VoiceDispatchPayload
			{
				OpCode = 5,
				Payload = new VoiceSpeakingPayload
				{
					Speaking = flags,
					Delay = 0,
					Ssrc = this._ssrc
				}
			};

			var plj = JsonConvert.SerializeObject(pld, Formatting.None);
			await this.WsSendAsync(plj).ConfigureAwait(false);
			this._voiceLogger.VoiceDebug(VoiceEvents.VoiceHandshake, "[Voice] Sent Speaking payload: speaking={Flags} ssrc={Ssrc}", flags, this._ssrc);
		}
	}

	/// <summary>
	///     Announces whether one negotiated camera simulcast layer is active.
	/// </summary>
	/// <param name="rid">The RTP stream ID offered in <see cref="VoiceConfiguration.VideoStreams"/>.</param>
	/// <param name="active">Whether the layer is sending video frames.</param>
	/// <exception cref="InvalidOperationException">The connection is not ready or the layer was not negotiated.</exception>
	public async Task SetVideoStreamActiveAsync(string rid, bool active)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(rid);
		if (!this._isInitialized)
			throw new InvalidOperationException("The voice connection is not initialized.");
		if (!this._localVideoStreams.TryGetValue(rid, out var selectedStream) || selectedStream.Ssrc is not > 0)
			throw new InvalidOperationException($"Video stream RID '{rid}' was not negotiated on this connection.");

		lock (this._videoStateLock)
		{
			var activeRids = this._videoRidsBeforeStreamPause ?? this._activeVideoRids;
			if (active)
				activeRids.Add(rid);
			else
				activeRids.Remove(rid);
		}

		await this.SendVideoStateAsync().ConfigureAwait(false);
	}

	/// <summary>Pauses or resumes all currently active local video layers for an owner stream.</summary>
	/// <param name="paused">Whether local video should be paused.</param>
	/// <returns>A task representing the voice gateway state update.</returns>
	internal async Task SetLocalVideoPausedAsync(bool paused)
	{
		if (this._streamContext is not { IsOwner: true })
			return;

		lock (this._videoStateLock)
		{
			if (paused)
			{
				this._videoRidsBeforeStreamPause ??= new(this._activeVideoRids, StringComparer.Ordinal);
				this._activeVideoRids.Clear();
			}
			else if (this._videoRidsBeforeStreamPause is { } activeBeforePause)
			{
				this._activeVideoRids.UnionWith(activeBeforePause);
				this._videoRidsBeforeStreamPause = null;
			}
		}

		await this.SendVideoStateAsync().ConfigureAwait(false);
	}

	/// <summary>Sends a complete video state snapshot to the voice gateway.</summary>
	private async Task SendVideoStateAsync()
	{
		await this._videoStateSendSemaphore.WaitAsync().ConfigureAwait(false);
		try
		{
			VoiceMediaStreamPayload[] streams;
			lock (this._videoStateLock)
			{
				streams = this._configuration.VideoStreams
					.Where(stream => this._localVideoStreams.ContainsKey(stream.Rid))
					.Select(stream =>
					{
						var negotiated = this._localVideoStreams[stream.Rid];
						return new VoiceMediaStreamPayload
						{
							Type = "video",
							Rid = stream.Rid,
							Quality = stream.Quality,
							Ssrc = negotiated.Ssrc,
							RtxSsrc = GetRtxSsrc(negotiated),
							Active = this._activeVideoRids.Contains(stream.Rid),
							MaxBitrate = stream.MaxBitrate,
							MaxFramerate = stream.MaxFramerate,
							MaxResolution = stream.MaxResolution is { } resolution
								? new() { Type = "fixed", Width = resolution.Width, Height = resolution.Height }
								: null
						};
					})
					.ToArray();
			}

			var primary = streams.FirstOrDefault(stream => stream.Active is true);
			var dispatch = new VoiceDispatchPayload
			{
				OpCode = 12,
				Payload = new VoiceVideoStatePayload
				{
					AudioSsrc = this._ssrc,
					VideoSsrc = primary?.Ssrc ?? 0,
					RtxSsrc = primary?.RtxSsrc ?? 0,
					Streams = streams
				}
			};
			await this.WsSendAsync(JsonConvert.SerializeObject(dispatch, Formatting.None)).ConfigureAwait(false);
		}
		finally
		{
			this._videoStateSendSemaphore.Release();
		}
	}

	/// <summary>
	///     Sends one pre-encoded H.264, H.265, VP8, or VP9 frame through a negotiated camera stream.
	/// </summary>
	/// <param name="rid">The negotiated simulcast RID to use.</param>
	/// <param name="accessUnit">An encoded frame for the negotiated codec: Annex B for H.264/H.265 or raw VP8/VP9 frame bytes.</param>
	/// <param name="cancellationToken">Token used to cancel packet transmission.</param>
	/// <returns>A task representing video packet transmission.</returns>
	/// <remarks>
	///     This method does not encode pixels. The caller supplies encoded H.264, H.265, VP8, or VP9 frames and should activate the
	///     stream with <see cref="SetVideoStreamActiveAsync"/> before sending. DAVE encrypts each complete frame
	///     before RTP fragmentation, and Discord transport encryption is applied to each RTP packet.
	/// </remarks>
	/// <exception cref="InvalidOperationException">The connection, stream, or negotiated codec is not ready.</exception>
	/// <exception cref="NotSupportedException">The negotiated codec does not have an implemented packetizer.</exception>
	public async Task SendVideoFrameAsync(string rid, ReadOnlyMemory<byte> accessUnit, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(rid);
		if (accessUnit.IsEmpty)
			throw new ArgumentException("The encoded video access unit cannot be empty.", nameof(accessUnit));
		if (!this._isInitialized || this._sodium is null)
			throw new InvalidOperationException("The voice connection is not initialized.");
		if (!this._localVideoStreams.TryGetValue(rid, out var negotiatedStream) || negotiatedStream.Ssrc is not > 0)
			throw new InvalidOperationException($"Video stream RID '{rid}' was not negotiated on this connection.");
		bool isActive;
		lock (this._videoStateLock)
			isActive = this._activeVideoRids.Contains(rid);
		if (!isActive)
			throw new InvalidOperationException($"Video stream RID '{rid}' is not active. Call SetVideoStreamActiveAsync first.");

		var codec = this._configuration.VideoCodecs.FirstOrDefault(candidate =>
			candidate.Encode && string.Equals(candidate.Name, this._negotiatedVideoCodec, StringComparison.OrdinalIgnoreCase));
		if (codec is null)
			throw new InvalidOperationException("The voice session did not negotiate an outbound video codec supported by this client.");
		if (!string.Equals(codec.Name, "H264", StringComparison.OrdinalIgnoreCase)
			&& !string.Equals(codec.Name, "VP8", StringComparison.OrdinalIgnoreCase)
			&& !string.Equals(codec.Name, "VP9", StringComparison.OrdinalIgnoreCase)
			&& !string.Equals(codec.Name, "H265", StringComparison.OrdinalIgnoreCase)
			&& !string.Equals(codec.Name, "AV1", StringComparison.OrdinalIgnoreCase))
			throw new NotSupportedException($"Outbound packetization is currently implemented for H.264, H.265, VP8, VP9, and AV1; negotiated codec was '{codec.Name}'.");

		await this._videoSendSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			if (this._daveSession is { IsMediaReady: false })
				throw new InvalidOperationException("DAVE media is not ready; video frames cannot be sent yet.");

			var frameBytes = accessUnit.ToArray();
			byte[]? encryptedFrame = null;
			var encryptedLength = 0;
			try
			{
				var daveCodec = codec.Name.ToUpperInvariant() switch
				{
					"H264" => DaveCodec.H264,
					"H265" => DaveCodec.H265,
					"VP9" => DaveCodec.VP9,
					"AV1" => DaveCodec.AV1,
					_ => DaveCodec.VP8
				};
				if (this._daveSession is { IsActive: true })
				{
					if (!this._daveSession.TryEncrypt(frameBytes, negotiatedStream.Ssrc.Value, daveCodec, out encryptedFrame, out encryptedLength))
						throw new CryptographicException($"DAVE failed to encrypt the outbound {codec.Name} frame.");
					frameBytes = encryptedFrame.AsSpan(0, encryptedLength).ToArray();
				}

				var payloads = codec.Name.ToUpperInvariant() switch
				{
					"H264" => H264RtpPacketizer.Packetize(frameBytes, 1100),
					"H265" => H265RtpPacketizer.Packetize(frameBytes, 1100),
					"VP9" => Vp9RtpPacketizer.Packetize(frameBytes, 1100),
					"AV1" => Av1RtpPacketizer.Packetize(frameBytes, 1100),
					_ => Vp8RtpPacketizer.Packetize(frameBytes, 1100)
				};
				if (!this._videoRtpStates.TryGetValue(rid, out var state))
					this._videoRtpStates[rid] = state = new();

				for (var index = 0; index < payloads.Count; index++)
				{
					cancellationToken.ThrowIfCancellationRequested();
					var sequence = state.Sequence++;
					var marker = index == payloads.Count - 1;
					var packet = this.PrepareVideoRtpPacket(payloads[index], codec.PayloadType, negotiatedStream.Ssrc.Value, rid,
						sequence, state.Timestamp, marker, out var packetLength);
					try
					{
						await this._udpClient.SendAsync(packet, packetLength).ConfigureAwait(false);
						state.Record(sequence, state.Timestamp, marker, payloads[index]);
					}
					finally
				{
						ArrayPool<byte>.Shared.Return(packet);
					}
				}

				var maxFramerate = this._configuration.VideoStreams.First(stream => stream.Rid == rid).MaxFramerate ?? 30;
				state.Timestamp += (uint)Math.Max(1, 90_000 / maxFramerate);
			}
			finally
			{
				if (encryptedFrame is { Length: > 0 })
					ArrayPool<byte>.Shared.Return(encryptedFrame);
			}
		}
		finally
		{
			this._videoSendSemaphore.Release();
		}
	}

	private byte[] PrepareVideoRtpPacket(ReadOnlySpan<byte> payload, int payloadType, uint ssrc, string rid, ushort sequence, uint timestamp, bool marker, out int packetLength, bool repaired = false)
	{
		var ridBytes = Encoding.ASCII.GetBytes(rid);
		var extensionBodyLength = (14 + ridBytes.Length + 3) & ~3;
		var clearHeaderLength = Rtp.HEADER_SIZE + 4;
		var extensionHeaderLength = 4 + extensionBodyLength;
		var packet = ArrayPool<byte>.Shared.Rent(Rtp.HEADER_SIZE + extensionHeaderLength + payload.Length + 64);
		var span = packet.AsSpan();
		span[0] = 0x90;
		span[1] = (byte)(payloadType | (marker ? 0x80 : 0));
		BinaryPrimitives.WriteUInt16BigEndian(span[2..], sequence);
		BinaryPrimitives.WriteUInt32BigEndian(span[4..], timestamp);
		BinaryPrimitives.WriteUInt32BigEndian(span[8..], ssrc);
		BinaryPrimitives.WriteUInt16BigEndian(span[Rtp.HEADER_SIZE..], 0xBEDE);
		BinaryPrimitives.WriteUInt16BigEndian(span[(Rtp.HEADER_SIZE + 2)..], (ushort)(extensionBodyLength / 4));
		var extensionBody = span[clearHeaderLength..(clearHeaderLength + extensionBodyLength)];
		extensionBody.Clear();
		var extOffset = 0;
		WriteRtpExtension(extensionBody, ref extOffset, 3, GetAbsSendTime());
		WriteRtpExtension(extensionBody, ref extOffset, 5, unchecked((ushort)Interlocked.Increment(ref this._videoTransportSequence)));
		WriteRtpExtension(extensionBody, ref extOffset, 6, new byte[] { 0, 0, 0 });
		WriteRtpExtension(extensionBody, ref extOffset, 7, new byte[] { 0 });
		WriteRtpExtension(extensionBody, ref extOffset, (byte)(repaired ? 12 : 11), ridBytes);
		payload.CopyTo(span[(clearHeaderLength + extensionBodyLength)..]);

		if (Sodium.IsAeadMode(this._selectedEncryptionMode))
		{
			var header = span[..clearHeaderLength];
			var media = span[clearHeaderLength..(clearHeaderLength + extensionBodyLength + payload.Length)];
			Span<byte> counter = stackalloc byte[Sodium.AEAD_NONCE_SUFFIX_SIZE];
			BinaryPrimitives.WriteUInt32LittleEndian(counter, this.GetNextNonce());
			Span<byte> tag = stackalloc byte[Sodium.AES_GCM_TAG_SIZE];
			this._sodium!.EncryptAead(media, media, tag, counter, header, this._selectedEncryptionMode);
			tag.CopyTo(span[(clearHeaderLength + extensionBodyLength + payload.Length)..]);
			counter.CopyTo(span[(clearHeaderLength + extensionBodyLength + payload.Length + Sodium.AES_GCM_TAG_SIZE)..]);
			packetLength = clearHeaderLength + extensionBodyLength + payload.Length + Sodium.AES_GCM_TAG_SIZE + Sodium.AEAD_NONCE_SUFFIX_SIZE;
			return packet;
		}

		Span<byte> nonce = stackalloc byte[Sodium.NonceSize];
		var legacyMedia = span[Rtp.HEADER_SIZE..(Rtp.HEADER_SIZE + 4 + extensionBodyLength + payload.Length)];
		switch (this._selectedEncryptionMode)
		{
			case SodiumEncryptionMode.XSalsa20Poly1305:
				this._sodium!.GenerateNonce(span[..Rtp.HEADER_SIZE], nonce);
				break;
			case SodiumEncryptionMode.XSalsa20Poly1305Suffix:
				this._sodium!.GenerateNonce(nonce);
				break;
			case SodiumEncryptionMode.XSalsa20Poly1305Lite:
				this._sodium!.GenerateNonce(this.GetNextNonce(), nonce);
				break;
			default:
				ArrayPool<byte>.Shared.Return(packet);
				throw new InvalidOperationException("Unsupported voice transport encryption mode.");
		}

		var encryptedLength = Sodium.CalculateTargetSize(legacyMedia);
		var encrypted = ArrayPool<byte>.Shared.Rent(encryptedLength);
		try
		{
			var encryptedSpan = encrypted.AsSpan(0, encryptedLength);
			this._sodium!.Encrypt(legacyMedia, encryptedSpan, nonce);
			encryptedSpan.CopyTo(span[Rtp.HEADER_SIZE..]);
			packetLength = this._rtp.CalculatePacketSize(encryptedSpan.Length, this._selectedEncryptionMode);
			this._sodium.AppendNonce(nonce, packet.AsSpan(0, packetLength), this._selectedEncryptionMode);
			return packet;
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(encrypted);
		}
	}

	/// <summary>
	///     Gets the RTX SSRC explicitly assigned to the video stream.
	/// </summary>
	/// <param name="stream">The negotiated video stream.</param>
	/// <returns>The explicitly assigned RTX SSRC, or the documented primary SSRC plus one when omitted.</returns>
	private static uint? GetRtxSsrc(VoiceMediaStreamPayload stream)
	{
		if (stream.RtxSsrc is > 0)
			return stream.RtxSsrc;

		return stream.Ssrc is > 0 and < uint.MaxValue ? stream.Ssrc.Value + 1 : null;
	}

	/// <summary>
	///     Removes all camera and RTX mappings owned by a user whose video state is being replaced or who left voice.
	/// </summary>
	/// <param name="userId">The remote Discord user ID whose prior video state is discarded.</param>
	private void RemoveRemoteVideoStreams(ulong userId)
	{
		var staleSsrcs = this._remoteVideoStreams.Where(stream => stream.Value == userId).Select(stream => stream.Key).ToHashSet();
		foreach (var staleSsrc in staleSsrcs)
		{
			this._remoteVideoStreams.TryRemove(staleSsrc, out _);
			this._videoRtpReceiveStates.TryRemove(staleSsrc, out _);
			this._videoDepacketizers.TryRemove(staleSsrc, out _);
			this._vp8Depacketizers.TryRemove(staleSsrc, out _);
			this._vp9Depacketizers.TryRemove(staleSsrc, out _);
			this._h265Depacketizers.TryRemove(staleSsrc, out _);
			this._av1Depacketizers.TryRemove(staleSsrc, out _);
		}

		foreach (var staleRtxSsrc in this._remoteVideoRtxStreams
			.Where(stream => staleSsrcs.Contains(stream.Key) || staleSsrcs.Contains(stream.Value))
			.Select(stream => stream.Key).ToArray())
			this._remoteVideoRtxStreams.TryRemove(staleRtxSsrc, out _);
	}

	private static void WriteRtpExtension(Span<byte> destination, ref int offset, byte id, ReadOnlySpan<byte> value)
	{
		if (id is 0 or > 14 || value.IsEmpty || value.Length > 16 || offset + value.Length + 1 > destination.Length)
			throw new ArgumentOutOfRangeException(nameof(value), "Invalid one-byte RTP extension element.");
		destination[offset++] = (byte)((id << 4) | (value.Length - 1));
		value.CopyTo(destination[offset..]);
		offset += value.Length;
	}

	private static void WriteRtpExtension(Span<byte> destination, ref int offset, byte id, ushort value)
	{
		Span<byte> bytes = stackalloc byte[2];
		BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
		WriteRtpExtension(destination, ref offset, id, bytes);
	}

	private static byte[] GetAbsSendTime()
	{
		var ticks = DateTime.UtcNow.Ticks;
		var ntpSeconds = (uint)((ticks / TimeSpan.TicksPerSecond + 2_208_988_800L) & 0x3F);
		var fraction = (uint)((ticks % TimeSpan.TicksPerSecond) * (1 << 18) / TimeSpan.TicksPerSecond);
		var value = (ntpSeconds << 18) | fraction;
		return [(byte)(value >> 16), (byte)(value >> 8), (byte)value];
	}

	private uint GetNextNonce()
		=> unchecked((uint)Interlocked.Increment(ref this._nonce) - 1);

	/// <summary>
	///     Gets a transmit stream for this connection, optionally specifying a packet size to use with the stream. If a stream
	///     is already configured, it will return the existing one.
	/// </summary>
	/// <param name="sampleDuration">Duration, in ms, to use for audio packets.</param>
	/// <returns>Transmit stream.</returns>
	public VoiceTransmitSink GetTransmitSink(int sampleDuration = 20)
	{
		if (!AudioFormat.AllowedSampleDurations.Contains(sampleDuration))
			throw new ArgumentOutOfRangeException(nameof(sampleDuration), "Invalid PCM sample duration specified.");

		this._transmitStream ??= new(this, sampleDuration);

		return this._transmitStream;
	}

	/// <summary>
	///     Binds an external Opus source to this voice connection.
	///     Frames from the source bypass the internal Opus encoder but go through
	///     RTP framing, DAVE E2EE, and AEAD transport encryption.
	/// </summary>
	/// <param name="source">The external Opus source to bind.</param>
	/// <param name="cancellationToken">Token to cancel the binding.</param>
	/// <returns>A task that completes when the source stops producing frames or is cancelled.</returns>
	/// <exception cref="InvalidOperationException">
	///     Thrown when <see cref="VoiceConfiguration.EnableExternalOpus" /> is not enabled.
	/// </exception>
	public async Task BindExternalOpusSourceAsync(IExternalOpusSource source, CancellationToken cancellationToken = default)
	{
		if (!this._configuration.EnableExternalOpus)
			throw new InvalidOperationException("External Opus input is not enabled. Set VoiceConfiguration.EnableExternalOpus to true.");

		ArgumentNullException.ThrowIfNull(source);

		await foreach (var frame in source.ReadFramesAsync(cancellationToken).ConfigureAwait(false))
		{
			if (this._isDisposed)
				break;

			var payload = frame.Payload;
			if (payload.IsEmpty)
				continue;

			if (frame.IsSilence)
			{
				// Silence frame — clear speaking flag if currently speaking
				if (this._speakingFlags is not SpeakingFlags.NotSpeaking && this._isInitialized)
				{
					this._speakingFlags = SpeakingFlags.NotSpeaking;
					await this.SendSpeakingAsync(this._speakingFlags).ConfigureAwait(false);
				}

				continue;
			}

			// Real audio — ensure speaking flag is set
			if (this._speakingFlags is SpeakingFlags.NotSpeaking && this._isInitialized)
				await this.SendSpeakingAsync(SpeakingFlags.Microphone).ConfigureAwait(false);

			var rented = ArrayPool<byte>.Shared.Rent(payload.Length);
			payload.Span.CopyTo(rented);
			var packet = new RawVoicePacket(rented.AsMemory(0, payload.Length), frame.DurationMs, rented);
			await this.EnqueuePacketAsync(packet, cancellationToken).ConfigureAwait(false);
		}
	}

	/// <summary>
	///     Asynchronously waits for playback to be finished. Playback is finished when speaking = false is signaled.
	/// </summary>
	/// <returns>A task representing the waiting operation.</returns>
	public async Task WaitForPlaybackFinishAsync()
	{
		if (this._playingWait is not null)
			await this._playingWait.Task.ConfigureAwait(false);
	}

	/// <summary>
	///     Pauses playback.
	/// </summary>
	public void Pause()
		=> this._pauseEvent.Reset();

	/// <summary>
	///     Asynchronously resumes playback.
	/// </summary>
	/// <returns>A task that completes when playback is resumed.</returns>
	public async Task ResumeAsync()
		=> await this._pauseEvent.SetAsync().ConfigureAwait(false);

	/// <summary>
	///     Disconnects and disposes this voice connection.
	/// </summary>
	public void Disconnect()
		=> this.Dispose();

	/// <summary>
	///     Runs the voice WebSocket heartbeat loop (OP3).
	/// </summary>
	/// <returns>A task representing the heartbeat loop lifetime.</returns>
	private async Task HeartbeatAsync()
	{
		await Task.Yield();

		var token = this.TOKEN;
		while (true)
			try
			{
				token.ThrowIfCancellationRequested();

				var dt = DateTime.Now;
				this._voiceLogger.VoiceTrace(VoiceEvents.VoiceHeartbeat, "Sent heartbeat");

				var hbd = new VoiceDispatchPayload
				{
					OpCode = 3,
					// Voice gateway v8: heartbeat must be {"t": nonce, "seq_ack": lastSeq}
					// rather than a bare integer. seq_ack is the last sequence-numbered
					// message received from the server; -1 if none received yet.
					Payload = new VoiceHeartbeatPayload
					{
						Nonce = UnixTimestamp(dt),
						SequenceAck = this._lastSeq
					}
				};
				var hbj = JsonConvert.SerializeObject(hbd);
				await this.WsSendAsync(hbj).ConfigureAwait(false);

				this._lastHeartbeat = dt;
				await Task.Delay(this._heartbeatInterval, token).ConfigureAwait(false);
			}
			catch (OperationCanceledException)
			{
				return;
			}
	}

	/// <summary>
	///     Runs the UDP keepalive loop.
	/// </summary>
	/// <returns>A task representing the keepalive loop lifetime.</returns>
	private async Task KeepaliveAsync()
	{
		await Task.Yield();

		var token = this.KEEPALIVE_TOKEN;

		while (!token.IsCancellationRequested)
		{
			var timestamp = Stopwatch.GetTimestamp();
			var keepalive = Volatile.Read(ref this._lastKeepalive);
			Volatile.Write(ref this._lastKeepalive, keepalive + 1);
			this._keepaliveTimestamps.TryAdd(keepalive, timestamp);

			var packet = new byte[8];
			BinaryPrimitives.WriteUInt64LittleEndian(packet, keepalive);

			await this._udpClient.SendAsync(packet, packet.Length).ConfigureAwait(false);
			await this.SendSenderReportsAsync().ConfigureAwait(false);

			await Task.Delay(5000, token).ConfigureAwait(false);
		}
	}

	/// <summary>
	///     Performs UDP IP discovery and sends the voice SELECT_PROTOCOL payload (OP1).
	/// </summary>
	/// <param name="voiceReady">Voice READY payload containing UDP endpoint and supported modes.</param>
	/// <returns>A task representing stage 1 handshake work.</returns>
	private async Task Stage1(VoiceReadyPayload voiceReady)
	{
		await this.WaitForStoppedUdpTasksAsync().ConfigureAwait(false);
		this.ClearAudioSenders();
		this._daveSession?.Dispose();
		this._daveSession = null;
		var token = this.TOKEN;
		this._udpClient.Setup(this.UdpEndpoint);
		this._voiceLogger.VoiceDebug(VoiceEvents.VoiceHandshake,
			"[Voice] Stage1 UDP discovery started: endpoint={Host}:{Port}",
			this.UdpEndpoint.Hostname, this.UdpEndpoint.Port);

		var probe = VoiceUdpDiscovery.CreateProbe(this._ssrc);
		IPAddress? ip = null;
		ushort port = 0;
		for (var attempt = 1; attempt <= 3 && ip is null; attempt++)
		{
			await this._udpClient.SendAsync(probe, probe.Length).ConfigureAwait(false);
			this._voiceLogger.VoiceDebug(VoiceEvents.VoiceHandshake,
				"[Voice] Stage1 UDP discovery probe sent (attempt {Attempt}/3)", attempt);

			try
			{
				using var discoveryTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
				discoveryTimeout.CancelAfter(TimeSpan.FromSeconds(3));
				while (true)
				{
					var reply = await this._udpClient.ReceiveAsync(discoveryTimeout.Token).ConfigureAwait(false);
					discoveryTimeout.Token.ThrowIfCancellationRequested();
					if (VoiceUdpDiscovery.TryParseReply(reply, this._ssrc, out ip, out port))
						break;

					this._voiceLogger.VoiceDebug(VoiceEvents.VoiceHandshake,
						"[Voice] Ignoring invalid UDP discovery reply ({Length} bytes)", reply.Length);
				}
			}
			catch (OperationCanceledException) when (!token.IsCancellationRequested)
			{
				this._discord.Logger.LogWarning(VoiceEvents.VoiceHandshake,
					"[Voice] Stage1 UDP discovery timed out (attempt {Attempt}/3)", attempt);
			}
		}

		if (ip is null)
			throw new TimeoutException("Voice UDP endpoint discovery timed out after 3 attempts.");

		this._discoveredEndpoint = new()
		{
			Address = ip,
			Port = port
		};
		this._voiceLogger.VoiceTrace(VoiceEvents.VoiceHandshake, "Endpoint discovery finished - discovered endpoint is {IP}:{Port}", ip, port);

		var selectedEncryptionMode = Sodium.SelectMode(voiceReady.Modes);
		this._selectedEncryptionMode = selectedEncryptionMode.Value;
		this._voiceLogger.VoiceTrace(VoiceEvents.VoiceHandshake, "Selected encryption mode is {EncryptionMode}", selectedEncryptionMode.Key);
		var vsp = new VoiceDispatchPayload
		{
			OpCode = 1,
			Payload = new VoiceSelectProtocolPayload
			{
				Protocol = "udp",
				Data = new()
				{
					Address = this._discoveredEndpoint.Address.ToString(),
					Port = (ushort)this._discoveredEndpoint.Port,
					Mode = selectedEncryptionMode.Key
				},
				Codecs = this._configuration.EnableVideo || this._configuration.VideoStreams.Count > 0
					? new[] { new VoiceCodecPayload { Name = "opus", Type = "audio", Priority = 1000, PayloadType = 120, Encode = true, Decode = true } }
						.Concat(this._configuration.VideoCodecs.Select(codec => new VoiceCodecPayload
						{
							Name = codec.Name,
							Type = "video",
							Priority = codec.Priority,
							PayloadType = codec.PayloadType,
							RtxPayloadType = codec.RtxPayloadType,
							Encode = codec.Encode,
							Decode = codec.Decode
						}))
						.ToArray()
					: null
			}
		};
		var vsj = JsonConvert.SerializeObject(vsp, Formatting.None);
		await this.WsSendAsync(vsj).ConfigureAwait(false);

		this._receiverTokenSource = new();
		this._receiverTask = Task.Run(this.UdpReceiverTask, this.RECEIVER_TOKEN);
	}

	private async Task RegisterPersistentDaveKeyAsync()
	{
		if (string.IsNullOrWhiteSpace(this._staticClientSessionId))
			throw new InvalidOperationException("Discord did not provide static_client_session_id in voice READY; persistent DAVE keys cannot be registered.");

		if (!DaveNative.TryGetPersistedPublicKey(this._staticClientSessionId, 1, out var publicKey, out var signature))
			throw new InvalidOperationException("The loaded libdave does not provide a persistent key. Use a matching native build compiled with PERSISTENT_KEYS=ON and daveGetPersistedPublicKey.");

		await this._discord.ApiClient.UploadVoicePublicKeyAsync(
			Convert.ToBase64String(publicKey),
			Convert.ToBase64String(signature)).ConfigureAwait(false);
		this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE] Persistent voice public key registered.");
	}

	/// <summary>
	///     Finalizes transport setup after SESSION_DESCRIPTION (OP4).
	/// </summary>
	/// <param name="voiceSessionDescription">Voice session description with selected crypto mode and key.</param>
	/// <returns>A task representing stage 2 initialization work.</returns>
	private async Task Stage2(VoiceSessionDescriptionPayload voiceSessionDescription)
	{
		this._negotiatedVideoCodec = voiceSessionDescription.VideoCodec;
		this._selectedEncryptionMode = Sodium.SupportedModes[voiceSessionDescription.Mode.ToLowerInvariant()];
		this._voiceLogger.VoiceTrace(VoiceEvents.VoiceHandshake, "Discord updated encryption mode - new mode is {EncryptionMode}", this._selectedEncryptionMode);
		this._voiceLogger.VoiceDebug(VoiceEvents.VoiceHandshake, "[Voice] Selected encryption mode for send: {Mode}", this._selectedEncryptionMode);

		this._isInitialized = true;
		this.StartUdpSending();
		if (this._configuration.VideoStreams.Count > 0)
			await this.SendVideoStateAsync().ConfigureAwait(false);

		// send 3 packets of silence to get things going
		var nullpcm = new byte[this.AudioFormat.CalculateSampleSize(20)];
		for (var i = 0; i < 3; i++)
		{
			var nullPcm = new byte[nullpcm.Length];
			var nullpacketmem = nullPcm.AsMemory();
			await this.EnqueuePacketAsync(new(nullpacketmem, 20, true), CancellationToken.None).ConfigureAwait(false);
		}

		this._readyWait.TrySetResult(true);
	}

	/// <summary>
	///     Drains the old transport loops before assigning the socket to a new receiver.
	/// </summary>
	private async Task WaitForStoppedUdpTasksAsync()
	{
		try
		{
			await Task.WhenAll(this._receiverTask ?? Task.CompletedTask, this._senderTask ?? Task.CompletedTask,
				this._keepaliveTask ?? Task.CompletedTask).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{ }
		catch (Exception ex)
		{
			this._discord.Logger.LogWarning(VoiceEvents.VoiceReceiveFailure, ex, "Previous UDP transport loop stopped with an error");
		}

		this._receiverTokenSource?.Dispose();
		this._senderTokenSource?.Dispose();
		this._keepaliveTokenSource?.Dispose();
		this._receiverTokenSource = null;
		this._senderTokenSource = null;
		this._keepaliveTokenSource = null;
	}

	/// <summary>
	///     Starts the outbound media and keepalive loops once transport crypto is ready.
	/// </summary>
	private void StartUdpSending()
	{
		this._senderTokenSource = new();
		this._senderTask = Task.Run(this.VoiceSenderTask, this.SENDER_TOKEN);
		this._keepaliveTokenSource = new();
		this._keepaliveTask = this.KeepaliveAsync();
	}

	/// <summary>
	///     Handles a JSON voice gateway dispatch message.
	/// </summary>
	/// <param name="jo">Parsed JSON payload for a voice gateway event.</param>
	/// <returns>A task representing dispatch handling.</returns>
	private async Task HandleDispatch(JObject jo)
	{
		var opc = (int?)jo["op"];
		ArgumentNullException.ThrowIfNull(opc);
		var opp = jo["d"] as JObject;
		var dispatchPayloadLength = opp is null ? 0 : Encoding.UTF8.GetByteCount(opp.ToString(Formatting.None));

		// Voice gateway v8: track the last sequence number for seq_ack heartbeats and buffered resume.
		var msgSeq = (int?)jo["seq"];
		if (msgSeq.HasValue)
			this._lastSeq = msgSeq.Value;

		switch (opc)
		{
			case 2: // READY
				this._voiceLogger.VoiceTrace(VoiceEvents.VoiceDispatch, "Received READY (OP2)");
				ArgumentNullException.ThrowIfNull(opp);
				if (Interlocked.Exchange(ref this._protocolSelectionStarted, 1) != 0)
				{
					this._discord.Logger.LogWarning(VoiceEvents.VoiceHandshake, "Ignoring duplicate voice READY for an existing session.");
					break;
				}
				var vrp = opp.ToObject<VoiceReadyPayload>()!;
				Interlocked.Exchange(ref this._audioSenderPacketCount, 0);
				Interlocked.Exchange(ref this._audioSenderOctetCount, 0);
				this._localVideoStreams.Clear();
				this._videoRtpStates.Clear();
				this._remoteVideoStreams.Clear();
				this._remoteVideoRtxStreams.Clear();
				this._videoDepacketizers.Clear();
				this._vp8Depacketizers.Clear();
				this._vp9Depacketizers.Clear();
				this._h265Depacketizers.Clear();
				this._av1Depacketizers.Clear();
				this._videoRtpReceiveStates.Clear();
				foreach (var stream in vrp.Streams)
					if (!string.IsNullOrWhiteSpace(stream.Rid) && stream.Ssrc is > 0)
						this._localVideoStreams[stream.Rid] = stream;
				lock (this._videoStateLock)
				{
					this._activeVideoRids.IntersectWith(this._localVideoStreams.Keys);
					this._videoRidsBeforeStreamPause?.IntersectWith(this._localVideoStreams.Keys);
				}
				this._mediaSinkState.ResetMappings();
				this._lastSentMediaSinkWants = null;
				this._mediaSinkReady = true;
				this._ssrc = vrp.Ssrc;
				this._staticClientSessionId = vrp.StaticClientSessionId;
				this.UdpEndpoint = new(vrp.Address, vrp.Port);
				// Voice gateway heartbeat interval is supplied by HELLO (OP8), not READY (OP2).
				this._heartbeatTask = Task.Run(this.HeartbeatAsync, CancellationToken.None);
				await this.ApplyMediaSinkWantsAsync().ConfigureAwait(false);
				await this.Stage1(vrp).ConfigureAwait(false);
				break;

			case 4: // SESSION_DESCRIPTION
				this._voiceLogger.VoiceTrace(VoiceEvents.VoiceDispatch, "Received SESSION_DESCRIPTION (OP4)");
				ArgumentNullException.ThrowIfNull(opp);
				var vsd = opp.ToObject<VoiceSessionDescriptionPayload>()!;
				this._key = vsd.SecretKey;
				this._sodium?.Dispose();
				this._sodium = new(this._key.AsMemory(), this._voiceLogger);
				// Keep a DAVE coordinator for protocol version 0 as well so this connection can later
				// upgrade through OP24/OP21 without requiring another session description.
				this._daveSession?.Dispose();
				this._daveSession = null;
				this.PublishDaveStateChanged(DaveConnectionState.NotNegotiated, nameof(HandleDispatch), "session description re-initialization", 0);
				try
				{
					// MLS group ID must be the voice CHANNEL ID, not the guild ID.
					var voiceChannelId = this._streamContext?.DaveGroupId ?? this.TargetChannel.Id;
					if (vsd.DaveProtocolVersion > 0 && this._configuration.EnablePersistentDaveKeys)
						await this.RegisterPersistentDaveKeyAsync().ConfigureAwait(false);
					this._daveSession = new DaveSession(
						selfUserId: this.StateData.UserId ?? 0UL,
						protocolVersion: vsd.DaveProtocolVersion,
						mlsProvider: new LibDaveMlsProvider(
							authSessionId: this._configuration.EnablePersistentDaveKeys ? this._staticClientSessionId! : string.Empty,
							channelId: voiceChannelId,
							protocolVersion: vsd.DaveProtocolVersion,
							logger: this._voiceLogger),
							encryptorFactory: () => new LibDaveEncryptor(),
							decryptorFactory: () => new LibDaveDecryptor(),
							logger: this._voiceLogger,
							stateChanged: this.OnDaveSessionStateChanged);
					this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE] Session created for channel {ChannelId}, protocol version {Version}", voiceChannelId, vsd.DaveProtocolVersion);

					this._daveSession.HandleClientsConnect(new() { UserIds = [.. this._voiceGatewayMembers] });

					if (vsd.DaveProtocolVersion == 0)
					{
						this.PublishDaveStateChanged(DaveConnectionState.Inactive, nameof(HandleDispatch), "protocol version 0 passthrough", 0);
					}
					else
					{
						var initialKeyPackage = this._daveSession.PrepareKeyPackage(vsd.DaveProtocolVersion);
						if (initialKeyPackage.Length > 0)
						{
							this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE FLOW] OP26 sent");
							await this.SendDaveBinaryOpcodeAsync(26, initialKeyPackage).ConfigureAwait(false);
						}
					}
				}
				catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
				{
					this._discord.DiagnosticsSink.CaptureException("DisCatSharp.Voice", ex);
					this._daveSession?.Dispose();
					this._daveSession = null;
					if (vsd.DaveProtocolVersion > 0)
						throw new InvalidOperationException(this._configuration.EnablePersistentDaveKeys
							? "Persistent DAVE keys are enabled. Install the matching experimental DisCatSharp.Voice.Natives build with libdave 1.3.0, daveGetPersistedPublicKey, and PERSISTENT_KEYS=ON."
							: "Discord negotiated DAVE. Install the matching DisCatSharp.Voice.Natives package with libdave 1.3.0.", ex);

					this.PublishDaveStateChanged(DaveConnectionState.NotNegotiated, nameof(HandleDispatch), "libdave unavailable", 0);
					this._discord.Logger.LogError(VoiceEvents.DaveHandshake,
						"[DAVE] Native libdave library not found or entry point missing — DAVE disabled for this connection. ({ExType}: {Message})",
						ex.GetType().Name, ex.Message);
				}

				this._daveProposalRestartSent = false;
				this._daveInactiveDropDiagLogged = 0;
				this._daveRecvPendingDropDiagLogged = 0;
				this._daveRecvMissingSenderDropDiagLogged = 0;
				this._daveRecvMissingRatchetDropDiagLogged = 0;

				await this.Stage2(vsd).ConfigureAwait(false);
				break;

			case 5: // SPEAKING
				this._voiceLogger.VoiceTrace(VoiceEvents.VoiceDispatch, "Received SPEAKING (OP5)");
				ArgumentNullException.ThrowIfNull(opp);
				var spd = opp.ToObject<VoiceSpeakingPayload>()!;
				ArgumentNullException.ThrowIfNull(spd.Ssrc);
				DiscordUser? resolvedUser = null;
				if (spd.UserId.HasValue && !this._discord.TryGetCachedUserInternal(spd.UserId.Value, out resolvedUser))
					resolvedUser = await this._discord.GetUserAsync(spd.UserId.Value, true).ConfigureAwait(false);

				var spk = new UserSpeakingEventArgs(this._discord.ServiceProvider)
				{
					Speaking = spd.Speaking,
					Ssrc = spd.Ssrc.Value,
					User = resolvedUser
				};

				if (spd.UserId.HasValue && this._mediaSinkState.SetUserSsrc(spd.UserId.Value, spk.Ssrc))
					await this.ApplyMediaSinkWantsAsync().ConfigureAwait(false);

				if (this._transmittingSsrCs.TryGetValue(spk.Ssrc, out var existingSender))
				{
					// Sender can be created by inbound RTP before OP5 arrives. Bind user id now.
					if (existingSender.Id == 0 && spk.User is not null)
						existingSender.User = spk.User;
				}
				else
				{
					var opus = this._opus.CreateDecoder();
					var vtx = new AudioSender(spk.Ssrc, opus)
					{
						User = spk.User
					};

					if (!this._transmittingSsrCs.TryAdd(spk.Ssrc, vtx))
					{
						this._opus.DestroyDecoder(opus);
						if (spk.User is not null && this._transmittingSsrCs.TryGetValue(spk.Ssrc, out var racedSender) && racedSender.Id == 0)
							racedSender.User = spk.User;
					}
				}

				await this._userSpeaking.InvokeAsync(this, spk).ConfigureAwait(false);
				break;

			case 6: // HEARTBEAT ACK
				var dt = DateTime.Now;
				var ping = (int)(dt - this._lastHeartbeat).TotalMilliseconds;
				Volatile.Write(ref this._wsPing, ping);
				this._voiceLogger.VoiceTrace(VoiceEvents.VoiceDispatch, "Received HEARTBEAT_ACK (OP6, {Ping}ms)", ping);
				this._lastHeartbeat = dt;
				break;

			case 8: // HELLO
				this._voiceLogger.VoiceTrace(VoiceEvents.VoiceDispatch, "Received HELLO (OP8)");
				ArgumentNullException.ThrowIfNull(opp);
				this._heartbeatInterval = opp["heartbeat_interval"].ToObject<int>();
				break;

			case 9: // RESUMED
				this._voiceLogger.VoiceTrace(VoiceEvents.VoiceDispatch, "Received RESUMED (OP9)");
				this._heartbeatTask = Task.Run(this.HeartbeatAsync, CancellationToken.None);
				if (this._sodium is not null && this._readyWait.Task.IsCompletedSuccessfully && !this._isInitialized)
				{
					await this.WaitForStoppedUdpTasksAsync().ConfigureAwait(false);
					this._isInitialized = true;
					this._receiverTokenSource = new();
					this._receiverTask = Task.Run(this.UdpReceiverTask, this.RECEIVER_TOKEN);
					this.StartUdpSending();
					this._mediaSinkReady = true;
					await this.ApplyMediaSinkWantsAsync().ConfigureAwait(false);
				}

				break;

			case 12: // CLIENT_CONNECTED
				if (opp?.Property("video_ssrc") is not null)
				{
					this._voiceLogger.VoiceTrace(VoiceEvents.VoiceDispatch, "Received VIDEO (OP12)");
					var videoState = opp.ToObject<VoiceVideoStatePayload>()!;
					if (ulong.TryParse((string?)opp["user_id"], out var videoUserId))
					{
						this.RemoveRemoteVideoStreams(videoUserId);
						foreach (var stream in videoState.Streams)
						{
							if (stream.Ssrc is > 0)
								this._remoteVideoStreams[stream.Ssrc.Value] = videoUserId;
							var rtxSsrc = GetRtxSsrc(stream);
							if (rtxSsrc is > 0)
							{
								if (stream.Ssrc is > 0)
									this._remoteVideoRtxStreams[rtxSsrc.Value] = stream.Ssrc.Value;
								this._remoteVideoStreams[rtxSsrc.Value] = videoUserId;
							}
						}
					}
					break;
				}

				this._voiceLogger.VoiceTrace(VoiceEvents.VoiceDispatch, "Received CLIENT_CONNECTED (OP12)");
				ArgumentNullException.ThrowIfNull(opp);
				var ujpd = opp.ToObject<VoiceUserJoinPayload>()!;
				var usrj = await this._discord.GetUserAsync(ujpd.UserId, true).ConfigureAwait(false);
				if (this._mediaSinkState.SetUserSsrc(ujpd.UserId, ujpd.Ssrc))
					await this.ApplyMediaSinkWantsAsync().ConfigureAwait(false);
				{
					var opus = this._opus.CreateDecoder();
					var vtx = new AudioSender(ujpd.Ssrc, opus)
					{
						User = usrj
					};

					if (!this._transmittingSsrCs.TryAdd(vtx.Ssrc, vtx))
						this._opus.DestroyDecoder(opus);
				}

				await this._userJoined.InvokeAsync(this, new(this._discord.ServiceProvider)
				{
					User = usrj,
					Ssrc = ujpd.Ssrc
				}).ConfigureAwait(false);
				break;

			case 13: // CLIENT_DISCONNECTED
				this._voiceLogger.VoiceTrace(VoiceEvents.VoiceDispatch, "Received CLIENT_DISCONNECTED (OP13)");
				ArgumentNullException.ThrowIfNull(opp);
				var ulpd = opp.ToObject<VoiceUserLeavePayload>()!;
				var txssrc = this._transmittingSsrCs.FirstOrDefault(x => x.Value.Id == ulpd.UserId);
				if (this._transmittingSsrCs.ContainsKey(txssrc.Key))
				{
					this._transmittingSsrCs.TryRemove(txssrc.Key, out var txssrc13);
					this._opus.DestroyDecoder(txssrc13?.Decoder);
				}

				this._voiceGatewayMembers.Remove(ulpd.UserId);
				this._daveSession?.RemoveUser(ulpd.UserId);
				this.RemoveRemoteVideoStreams(ulpd.UserId);
				if (this._mediaSinkState.RemoveUser(ulpd.UserId))
					await this.ApplyMediaSinkWantsAsync().ConfigureAwait(false);
				var usrl = await this._discord.GetUserAsync(ulpd.UserId, true).ConfigureAwait(false);
				await this._userLeft.InvokeAsync(this, new(this._discord.ServiceProvider)
				{
					User = usrl,
					Ssrc = txssrc.Key
				}).ConfigureAwait(false);
				break;

			case 15: // MEDIA_SINK_WANTS
				this._voiceLogger.VoiceTrace(VoiceEvents.VoiceDispatch, "Received MEDIA_SINK_WANTS (OP15)");
				ArgumentNullException.ThrowIfNull(opp);
				await this._mediaSinkWantsReceived.InvokeAsync(this, new(this._discord.ServiceProvider)
				{
					Wants = VoiceMediaSinkWants.FromJson(opp)
				}).ConfigureAwait(false);
				break;

			case 16: // VOICE_BACKEND_VERSION
				this._voiceLogger.VoiceTrace(VoiceEvents.VoiceDispatch, "Received VOICE_BACKEND_VERSION (OP16)");
				ArgumentNullException.ThrowIfNull(opp);
				var vbvp = opp.ToObject<VoiceBackendVersionPayload>()!;
				await this._voiceBackendVersionReceived.InvokeAsync(this, new(this._discord.ServiceProvider)
				{
					VoiceVersion = vbvp.Voice,
					RtcWorkerVersion = vbvp.RtcWorker
				}).ConfigureAwait(false);
				break;

			case 18: // CLIENT_FLAGS
				this._voiceLogger.VoiceTrace(VoiceEvents.VoiceDispatch, "Received CLIENT_FLAGS (OP18)");
				ArgumentNullException.ThrowIfNull(opp);
				var vcfp = opp.ToObject<VoiceClientFlagsPayload>()!;
				await this._clientFlagsReceived.InvokeAsync(this, new(this._discord.ServiceProvider)
				{
					UserId = vcfp.UserId,
					Flags = vcfp.Flags
				}).ConfigureAwait(false);
				break;

			case 11: // DAVE CLIENTS_CONNECT
				this._voiceLogger.VoiceTrace(VoiceEvents.DaveHandshake, "Received DAVE CLIENTS_CONNECT (OP11)");
				this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE FLOW] OP11 received");
				this.PublishDaveOpcodeObserved(11, DaveOpcodeDirection.Received, dispatchPayloadLength, sequence: null, isBinary: false);
				if (opp?.ToObject<VoiceClientsConnectPayload>() is { } ccp)
				{
					this._voiceGatewayMembers.UnionWith(ccp.UserIds);
					this._daveSession?.HandleClientsConnect(ccp);
				}

				break;

			case 21: // DAVE MLS_PREPARE_TRANSITION
				this._voiceLogger.VoiceTrace(VoiceEvents.DaveHandshake, "Received DAVE MLS_PREPARE_TRANSITION (OP21)");
				this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE FLOW] OP21 received");
				this.PublishDaveOpcodeObserved(21, DaveOpcodeDirection.Received, dispatchPayloadLength, sequence: null, isBinary: false);
				if (opp is not null && this._daveSession is not null)
				{
					var ptp = opp.ToObject<DavePrepareTransitionPayload>();
					if (ptp is not null)
						await this.HandleDaveTransitionResultAsync(this._daveSession.HandlePrepareTransition(ptp)).ConfigureAwait(false);
				}

				break;

			case 22: // DAVE MLS_EXECUTE_TRANSITION
				this._voiceLogger.VoiceTrace(VoiceEvents.DaveHandshake, "Received DAVE MLS_EXECUTE_TRANSITION (OP22)");
				this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE FLOW] OP22 received");
				this.PublishDaveOpcodeObserved(22, DaveOpcodeDirection.Received, dispatchPayloadLength, sequence: null, isBinary: false);
				if (opp is not null && this._daveSession is not null)
				{
					var etp = opp.ToObject<DaveExecuteTransitionPayload>();
					if (etp is not null)
						this._daveSession.HandleExecuteTransition(etp);
				}

				break;

			case 24: // DAVE MLS_PREPARE_EPOCH
				this._voiceLogger.VoiceTrace(VoiceEvents.DaveHandshake, "Received DAVE MLS_PREPARE_EPOCH (OP24)");
				this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE FLOW] OP24 received");
				this.PublishDaveOpcodeObserved(24, DaveOpcodeDirection.Received, dispatchPayloadLength, sequence: null, isBinary: false);
				if (opp is not null && this._daveSession is not null)
				{
					var pep = opp.ToObject<DavePrepareEpochPayload>();
					if (pep is not null)
					{
						var kp24 = this._daveSession.HandlePrepareEpoch(pep);
						if (kp24.Length > 0)
						{
							this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE] Sending key package OP26 ({Len} bytes) from OP24 handler", kp24.Length);
							this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE FLOW] OP26 sent");
							await this.SendDaveBinaryOpcodeAsync(26, kp24).ConfigureAwait(false);
						}
					}
				}

				break;

			default:
				this._voiceLogger.VoiceTrace(VoiceEvents.VoiceDispatch, "Received unknown voice opcode (OP{OpCode})", opc);
				break;
		}
	}

	/// <summary>
	///     Handles voice WebSocket close events and reconnect policy.
	/// </summary>
	/// <param name="client">WebSocket client instance.</param>
	/// <param name="e">Socket close event payload.</param>
	/// <returns>A task representing close handling.</returns>
	private async Task VoiceWS_SocketClosed(IWebSocketClient client, SocketCloseEventArgs e)
	{
		this._voiceLogger.VoiceDebug(VoiceEvents.VoiceConnectionClose, "Voice WebSocket closed ({Code}, '{Message}')", e.CloseCode, e.CloseMessage ?? "No reason given");

		var shouldAutoReconnect = this.Resume;
		if (e.CloseCode is 4006 or 4009)
		{
			this.Resume = false;
			shouldAutoReconnect = true;
		}
		else if (e.CloseCode is 4014 or 4022)
		{
			// Voice server move/channel move/region migration. Wait for VOICE_SERVER_UPDATE
			// before reconnecting, otherwise we can reconnect to a stale endpoint and get stuck.
			this.Resume = false;
			shouldAutoReconnect = false;
		}

		if (!this._isDisposed)
		{
			this._mediaSinkReady = false;
			this._lastSentMediaSinkWants = null;
			this._tokenSource.Cancel();
			this._senderTokenSource?.Cancel();
			this._receiverTokenSource?.Cancel();
			this._keepaliveTokenSource?.Cancel();
			this._isInitialized = false;
			this._tokenSource = new();
			this._voiceWs = this._discord.Configuration.Gateway.WebSocketClientFactory(this._discord.Configuration.Proxy, this._discord.ServiceProvider);
			this._voiceWs.Disconnected += this.VoiceWS_SocketClosed;
			this._voiceWs.MessageReceived += this.VoiceWS_SocketMessage;
			this._voiceWs.Connected += this.VoiceWS_SocketOpened;
			this._voiceWs.ExceptionThrown += this.VoiceWs_SocketException;

			if (shouldAutoReconnect)
				await this.ConnectAsync().ConfigureAwait(false);
		}
	}

	/// <summary>
	///     Handles inbound voice WebSocket messages.
	/// </summary>
	/// <param name="client">WebSocket client instance.</param>
	/// <param name="e">Inbound message payload.</param>
	/// <returns>A task representing message dispatch handling.</returns>
	private async Task VoiceWS_SocketMessage(IWebSocketClient client, SocketMessageEventArgs e)
	{
		try
		{
			if (e is SocketTextMessageEventArgs et)
			{
				this._voiceLogger.VoiceTrace(VoiceEvents.VoiceWsRx, "{Message}", et.Message);
				await this.HandleDispatch(JObject.Parse(et.Message)).ConfigureAwait(false);
			}
			else if (e is SocketBinaryMessageEventArgs eb)
			{
				this._voiceLogger.VoiceTrace(VoiceEvents.DaveHandshake, "Received binary WebSocket message ({Length} bytes)", eb.Message.Length);
				await this.HandleBinaryDispatch(eb.Message).ConfigureAwait(false);
			}
		}
		catch (Exception ex)
		{
			this._readyWait.TrySetException(ex);
			throw;
		}
	}

	/// <summary>
	///     Handles voice WebSocket open events.
	/// </summary>
	/// <param name="client">WebSocket client instance.</param>
	/// <param name="e">Socket open event payload.</param>
	/// <returns>A task representing open handling.</returns>
	private Task VoiceWS_SocketOpened(IWebSocketClient client, SocketEventArgs e)
	{
		this._voiceLogger.VoiceDebug(VoiceEvents.VoiceHandshake, "[Voice] Voice WS socket opened — sending IDENTIFY");
		return this.StartAsync();
	}

	/// <summary>
	///     Handles voice WebSocket exceptions.
	/// </summary>
	/// <param name="client">WebSocket client instance.</param>
	/// <param name="e">Socket exception event payload.</param>
	/// <returns>A task representing error event propagation.</returns>
	private Task VoiceWs_SocketException(IWebSocketClient client, SocketErrorEventArgs e)
		=> this._voiceSocketError.InvokeAsync(this, new(this._discord.ServiceProvider)
		{
			Exception = e.Exception
		});

	/// <summary>
	///     Sends a text payload to the voice WebSocket.
	/// </summary>
	/// <param name="payload">JSON payload to send.</param>
	/// <returns>A task representing the send operation.</returns>
	private async Task WsSendAsync(string payload)
	{
		this._voiceLogger.VoiceTrace(VoiceEvents.VoiceWsTx, payload);
		await this._voiceWs.SendMessageAsync(payload).ConfigureAwait(false);
	}

	/// <summary>
	///     Sends the current complete Media Sink Wants snapshot after READY, unless the voice gateway already has it.
	/// </summary>
	/// <returns>A task representing any required voice gateway update.</returns>
	private async Task ApplyMediaSinkWantsAsync()
	{
		await this._mediaSinkSendSemaphore.WaitAsync().ConfigureAwait(false);
		try
		{
			if (!this._mediaSinkReady)
				return;

			var wants = this._mediaSinkState.GetWants();
			if (wants.ContentEquals(this._lastSentMediaSinkWants))
				return;

			var dispatch = JsonConvert.SerializeObject(new VoiceDispatchPayload
			{
				OpCode = 15,
				Payload = wants.ToJson()
			}, Formatting.None);
			await this.WsSendAsync(dispatch).ConfigureAwait(false);
			this._lastSentMediaSinkWants = wants;
		}
		finally
		{
			this._mediaSinkSendSemaphore.Release();
		}
	}

	/// <summary>
	///     Sends a binary payload to the Voice WebSocket server.
	/// </summary>
	/// <param name="data">The binary data to send.</param>
	/// <returns>A Task.</returns>
	private async Task WsSendBinaryAsync(byte[] data)
	{
		this._voiceLogger.VoiceTrace(VoiceEvents.DaveHandshake, "Sending binary WebSocket message ({Length} bytes)", data.Length);
		await this._voiceWs.SendMessageAsync(data).ConfigureAwait(false);
	}

	/// <summary>
	///     Sends a client-to-server DAVE binary opcode and emits <see cref="DaveOpcodeObserved"/>.
	/// </summary>
	private async Task SendDaveBinaryOpcodeAsync(byte opcode, byte[] payload)
	{
		this.PublishDaveOpcodeObserved(opcode, DaveOpcodeDirection.Sent, payload.Length, sequence: null, isBinary: true);
		await this.WsSendBinaryAsync(BuildDaveBinaryMessage(opcode, payload)).ConfigureAwait(false);
	}

	/// <summary>
	///     Performs the voice-gateway response associated with one prepared DAVE transition.
	/// </summary>
	/// <param name="result">The action and transition ID returned by <see cref="DaveSession"/>.</param>
	/// <returns>A task representing any OP 23, OP 31, and OP 26 messages sent for the result.</returns>
	private async Task HandleDaveTransitionResultAsync(DaveTransitionResult result)
	{
		switch (result.Action)
		{
			case DaveTransitionAction.None:
				return;

			case DaveTransitionAction.Ready:
				this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE] Sending OP23 ReadyForTransition (transId={TransId})", result.TransitionId);
				this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE FLOW] OP23 sent");
				await this.SendDaveJsonOpcodeAsync(23, new DaveReadyForTransitionPayload { TransitionId = result.TransitionId }).ConfigureAwait(false);
				return;

			case DaveTransitionAction.RecoverInvalid:
				if (this._daveSession is null)
					return;

				this._discord.Logger.LogWarning(VoiceEvents.DaveHandshake,
					"[DAVE] Commit or Welcome failed for transition {TransitionId} — sending OP31 and a replacement OP26",
					result.TransitionId);
				this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE FLOW] OP31 sent");
				await this.SendDaveJsonOpcodeAsync(31, new DaveMlsInvalidCommitWelcomePayload
				{
					TransitionId = result.TransitionId
				}).ConfigureAwait(false);

				this._daveProposalRestartSent = false;
				var keyPackage = this._daveSession.RecoverFromInvalidTransition(result.TransitionId);
				if (keyPackage.Length > 0)
				{
					this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE FLOW] OP26 sent");
					await this.SendDaveBinaryOpcodeAsync(26, keyPackage).ConfigureAwait(false);
				}

				return;

			default:
				throw new ArgumentOutOfRangeException(nameof(result), result.Action, "Unknown DAVE transition action.");
		}
	}

	/// <summary>
	///     Sends a JSON DAVE voice opcode and emits <see cref="DaveOpcodeObserved"/>.
	/// </summary>
	private async Task SendDaveJsonOpcodeAsync(int opcode, object payload)
	{
		var dispatch = JsonConvert.SerializeObject(new VoiceDispatchPayload { OpCode = opcode, Payload = payload }, Formatting.None);
		this.PublishDaveOpcodeObserved((byte)opcode, DaveOpcodeDirection.Sent, Encoding.UTF8.GetByteCount(dispatch), sequence: null, isBinary: false);
		await this.WsSendAsync(dispatch).ConfigureAwait(false);
	}

	/// <summary>
	///     Callback invoked by <see cref="DaveSession"/> whenever its internal state changes.
	/// </summary>
	private void OnDaveSessionStateChanged(int protocolVersion, bool isActive, DaveSessionState oldState, DaveSessionState newState, string handler, string reason)
	{
		var publicOld = MapDaveState(oldState);
		var publicNew = MapDaveState(newState);
		this.PublishDaveStateChanged(publicOld, publicNew, handler, reason, protocolVersion, isActive);
	}

	/// <summary>
	///     Publishes a DAVE state transition when the state actually changed.
	/// </summary>
	private void PublishDaveStateChanged(DaveConnectionState newState, string handler, string reason, int protocolVersion, bool isActive = false)
	{
		var oldState = (DaveConnectionState)Volatile.Read(ref this._davePublicState);
		this.PublishDaveStateChanged(oldState, newState, handler, reason, protocolVersion, isActive);
	}

	/// <summary>
	///     Publishes a DAVE state transition when the state actually changed.
	/// </summary>
	private void PublishDaveStateChanged(DaveConnectionState oldState, DaveConnectionState newState, string handler, string reason, int protocolVersion, bool isActive = false)
	{
		if (oldState == newState)
			return;

		Volatile.Write(ref this._davePublicState, (int)newState);
		_ = this._daveStateChanged.InvokeAsync(this, new(this._discord.ServiceProvider)
		{
			OldState = oldState,
			NewState = newState,
			Handler = handler,
			Reason = reason,
			ProtocolVersion = protocolVersion,
			IsActive = isActive
		});
	}

	/// <summary>
	///     Publishes a DAVE opcode observation event.
	/// </summary>
	private void PublishDaveOpcodeObserved(byte opcode, DaveOpcodeDirection direction, int payloadLength, ushort? sequence, bool isBinary)
	{
		_ = this._daveOpcodeObserved.InvokeAsync(this, new(this._discord.ServiceProvider)
		{
			Opcode = opcode,
			Direction = direction,
			PayloadLength = payloadLength,
			Sequence = sequence,
			IsBinary = isBinary
		});
	}

	/// <summary>
	///     Publishes an inbound voice packet-drop event.
	/// </summary>
	private void PublishVoicePacketDropped(VoicePacketDropReason reason, uint ssrc, ulong? sequence, AudioSender? sender, string? detail = null)
	{
		_ = this._voicePacketDropped.InvokeAsync(this, new(this._discord.ServiceProvider)
		{
			Reason = reason,
			Ssrc = ssrc,
			Sequence = sequence,
			User = sender?.User,
			Detail = detail
		});
	}

	/// <summary>
	///     Maps an internal <see cref="DaveSessionState"/> to the public <see cref="DaveConnectionState"/>.
	/// </summary>
	private static DaveConnectionState MapDaveState(DaveSessionState state)
		=> state switch
		{
			DaveSessionState.Inactive => DaveConnectionState.Inactive,
			DaveSessionState.Pending => DaveConnectionState.Pending,
			DaveSessionState.AwaitingResponse => DaveConnectionState.AwaitingResponse,
			DaveSessionState.ReadyForTransition => DaveConnectionState.ReadyForTransition,
			DaveSessionState.Active => DaveConnectionState.Active,
			DaveSessionState.Downgrading => DaveConnectionState.Downgrading,
			_ => DaveConnectionState.NotNegotiated
		};

	/// <summary>
	///     Converts a <see cref="DateTime"/> to a Unix timestamp in seconds.
	/// </summary>
	/// <param name="dt">Date/time value to convert.</param>
	private static uint UnixTimestamp(DateTime dt)
	{
		var ts = dt - s_unixEpoch;
		var sd = ts.TotalSeconds;
		var si = (uint)sd;
		return si;
	}

	/// <summary>
	///     Clears cached per-SSRC sender state after a reconnect/move so sequence tracking and
	///     decoders start fresh for the new voice server session.
	/// </summary>
	private void ClearAudioSenders()
	{
		foreach (var kv in this._transmittingSsrCs)
		{
			if (!this._transmittingSsrCs.TryRemove(kv.Key, out var sender))
				continue;

			try
			{
				this._opus?.DestroyDecoder(sender.Decoder);
			}
			catch
			{
				// best-effort cleanup
			}
		}
	}

	/// <summary>
	///     Handles a binary WebSocket message from the Voice Gateway.
	///     Server-sent binary messages use the framing: [seq: uint16 BE][opcode: uint8][payload...].
	/// </summary>
	/// <param name="data">The raw binary message data.</param>
	/// <returns>A task representing binary dispatch handling.</returns>
	private async Task HandleBinaryDispatch(byte[] data)
	{
		// Minimum valid binary message: 2 bytes seq + 1 byte opcode = 3 bytes
		if (data.Length < 3)
		{
			this._voiceLogger.VoiceTrace(VoiceEvents.DaveHandshake, "Received undersized binary WebSocket message ({Length} bytes), ignoring", data.Length);
			return;
		}

		var seq = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(0, 2));
		var opcode = data[2];
		var payload = data.AsMemory(3);

		// Voice gateway v8: track the last sequence number for seq_ack heartbeats and buffered resume.
		this._lastSeq = (int)seq;

		this._voiceLogger.VoiceTrace(VoiceEvents.DaveHandshake, "Received binary DAVE opcode {Opcode} seq={Seq} payload={PayloadLength} bytes", opcode, seq, payload.Length);
		this.PublishDaveOpcodeObserved(opcode, DaveOpcodeDirection.Received, payload.Length, seq, isBinary: true);

		switch (opcode)
		{
			case 25: // MLS_EXTERNAL_SENDER_PACKAGE
				if (this._daveSession is not null)
				{
					this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE FLOW] OP25 received");
					this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE] OP25 external sender received, {Len} bytes", payload.Length);
					var kp25 = this._daveSession.HandleExternalSender(payload.ToArray());
					if (kp25.Length > 0)
					{
						this._daveProposalRestartSent = false;
						this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE FLOW] OP26 sent");
						this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE] Sending key package OP26 ({Len} bytes) from OP25 lazy-init handler", kp25.Length);
						await this.SendDaveBinaryOpcodeAsync(26, kp25).ConfigureAwait(false);
					}
				}

				break;
			case 27: // MLS_PROPOSALS
				if (this._daveSession is not null)
				{
					this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE FLOW] OP27 received");
					this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE] OP27 proposals received, {Len} bytes", payload.Length);
					var commitResult = this._daveSession.HandleProposals(payload.ToArray());
					if (commitResult is { CommitBytes.Length: > 0 })
					{
						this._daveProposalRestartSent = false; // reset guard on success
						var op28Payload = BuildOp28Payload(commitResult.Value);
						this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE FLOW] OP28 sent");
						this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE] OP28 commit sent, {Len} bytes", op28Payload.Length);
						await this.SendDaveBinaryOpcodeAsync(28, op28Payload).ConfigureAwait(false);
					}
					else if (!this._daveProposalRestartSent)
					{
						// ProcessProposals returned 0 bytes — stateWithProposals_ inside libdave may be
						// corrupted by the failed round.  Reset and re-send OP 26 so the server delivers a
						// fresh OP 25 + OP 27 with clean libdave state.  Guard prevents infinite loops.
						this._daveProposalRestartSent = true;
						this._discord.Logger.LogWarning(VoiceEvents.DaveHandshake,
							"[DAVE] OP27 proposals produced no commit — resetting MLS state and re-sending OP26 (one-shot restart)");
						var kp27 = this._daveSession.PrepareKeyPackage();
						if (kp27.Length > 0)
						{
							this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE FLOW] OP26 sent");
							this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE] Re-sending key package OP26 ({Len} bytes) after OP27 failure", kp27.Length);
							await this.SendDaveBinaryOpcodeAsync(26, kp27).ConfigureAwait(false);
						}
					}
					else
					{
						this._discord.Logger.LogWarning(VoiceEvents.DaveHandshake,
							"[DAVE] OP27 proposals failed again after one-shot restart — skipping further retries");
					}
				}

				break;
			case 29: // MLS_ANNOUNCE_COMMIT_TRANSITION  [transId: u16][commit bytes]
				if (payload.Length >= 2 && this._daveSession is not null)
				{
					var transId29 = BinaryPrimitives.ReadUInt16BigEndian(payload.Span[..2]);
					var commitPayload29 = payload[2..].ToArray();
					this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE FLOW] OP29 received");
					this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE] OP29 announce_commit received, transId={TransId} {Len} bytes", transId29, commitPayload29.Length);
					await this.HandleDaveTransitionResultAsync(
						this._daveSession.HandleAnnounceCommit(commitPayload29, transId29)).ConfigureAwait(false);
				}

				break;
			case 30: // MLS_WELCOME  [transId: u16][welcome bytes]
				if (payload.Length >= 2 && this._daveSession is not null)
				{
					var transId30 = BinaryPrimitives.ReadUInt16BigEndian(payload.Span[..2]);
					var welcomePayload = payload[2..].ToArray();
					this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE FLOW] OP30 received");
					this._voiceLogger.VoiceDebug(VoiceEvents.DaveHandshake, "[DAVE] OP30 welcome received, transId={TransId} {Len} bytes", transId30, welcomePayload.Length);
					await this.HandleDaveTransitionResultAsync(
						this._daveSession.HandleWelcome(welcomePayload, transId30)).ConfigureAwait(false);
				}

				break;
			default:
				this._voiceLogger.VoiceTrace(VoiceEvents.DaveHandshake, "Received unknown binary DAVE opcode {Opcode}", opcode);
				break;
		}
	}

	private static byte[] BuildOp28Payload(in MlsCommitResult commitResult)
	{
		if (commitResult.WelcomeBytes is not { Length: > 0 })
			return commitResult.CommitBytes;

		var payload = new byte[commitResult.CommitBytes.Length + commitResult.WelcomeBytes.Length];
		Buffer.BlockCopy(commitResult.CommitBytes, 0, payload, 0, commitResult.CommitBytes.Length);
		Buffer.BlockCopy(commitResult.WelcomeBytes, 0, payload, commitResult.CommitBytes.Length, commitResult.WelcomeBytes.Length);
		return payload;
	}

	/// <summary>
	///     Builds a client-to-server DAVE binary message: [opcode: u8][payload].
	/// </summary>
	private static byte[] BuildDaveBinaryMessage(byte opcode, byte[] payload)
	{
		var msg = new byte[1 + payload.Length];
		msg[0] = opcode;
		payload.CopyTo(msg, 1);
		return msg;
	}
}
