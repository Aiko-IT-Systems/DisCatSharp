using DisCatSharp.Voice.Entities;
using DisCatSharp.Voice.Enums;

using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.Extensions.DependencyInjection;

namespace DisCatSharp.Voice;

/// <summary>
///     Voice client configuration.
/// </summary>
public sealed class VoiceConfiguration
{
	/// <summary>
	///     Creates a new instance of <see cref="VoiceConfiguration" />.
	/// </summary>
	[ActivatorUtilitiesConstructor]
	public VoiceConfiguration()
	{ }

	/// <summary>
	///     Creates a new instance of <see cref="VoiceConfiguration" />, copying the properties of another configuration.
	/// </summary>
	/// <param name="other">Configuration the properties of which are to be copied.</param>
	public VoiceConfiguration(VoiceConfiguration other)
	{
		this.AudioFormat = new(other.AudioFormat.SampleRate, other.AudioFormat.ChannelCount, other.AudioFormat.VoiceApplication);
		this.EnableIncoming = other.EnableIncoming;
		this.MediaSinkPolicy = other.MediaSinkPolicy;
		this.PacketQueueSize = other.PacketQueueSize;
		this.MaxDaveProtocolVersion = other.MaxDaveProtocolVersion;
		this.EnableDebugLogging = other.EnableDebugLogging;
		this.DavePendingAudioBehavior = other.DavePendingAudioBehavior;
		this.EnableExternalOpus = other.EnableExternalOpus;
		this.EnableVideo = other.EnableVideo;
		this.EnablePersistentDaveKeys = other.EnablePersistentDaveKeys;
		this.VideoStreams = [.. other.VideoStreams];
		this.VideoCodecs = [.. other.VideoCodecs];
	}

	/// <summary>
	///     <para>Sets the audio format for Opus. This will determine the quality of the audio output.</para>
	///     <para>Defaults to <see cref="AudioFormat.Default" />.</para>
	/// </summary>
	public AudioFormat AudioFormat { internal get; set; } = AudioFormat.Default;

	/// <summary>
	///     <para>Sets whether incoming voice receiver should be enabled.</para>
	///     <para>Defaults to false.</para>
	/// </summary>
	public bool EnableIncoming { internal get; set; } = false;

	/// <summary>
	///     <para>Sets the initial policy controlling which remote media Discord forwards to each Voice connection.</para>
	///     <para>When null, connections derive the policy from <see cref="EnableIncoming" />: enabled receives all media and
	///     disabled receives none. An explicit policy takes precedence over that derived behavior.</para>
	/// </summary>
	public VoiceMediaReceivePolicy? MediaSinkPolicy { internal get; set; }

	/// <summary>
	///     <para>Sets the size of the packet queue.</para>
	///     <para>Defaults to 25 or ~500ms.</para>
	/// </summary>
	public int PacketQueueSize { internal get; set; } = 25;

	/// <summary>
	///     <para>Sets the maximum DAVE protocol version this client advertises to the gateway.</para>
	///     <para>A value of 0 disables DAVE negotiation entirely (server will not initiate DAVE).</para>
	///     <para>Defaults to 1.</para>
	/// </summary>
	public int MaxDaveProtocolVersion { internal get; set; } = 1;

	/// <summary>
	///     <para>Controls whether debug and trace logs from the <c>DisCatSharp.Voice</c> project are emitted.</para>
	///     <para>Warnings and errors are always logged regardless of this value.</para>
	///     <para>Defaults to false.</para>
	/// </summary>
	public bool EnableDebugLogging { internal get; set; } = false;

	/// <summary>
	///     <para>Controls outbound audio behavior when a DAVE coordinator exists but no executing media mode is usable.</para>
	///     <para>Use <see cref="DavePendingAudioBehavior.Throw"/> to fail fast when a producer attempts to send before media becomes ready.</para>
	///     <para>Prepared transitions with a usable old sender epoch and protocol-0 passthrough do not invoke this policy.</para>
	///     <para>Defaults to <see cref="DavePendingAudioBehavior.PassThrough"/>.</para>
	/// </summary>
	public DavePendingAudioBehavior DavePendingAudioBehavior { internal get; set; } = DavePendingAudioBehavior.PassThrough;

	/// <summary>
	///     <para>Enables accepting pre-encoded Opus frames from an external source via
	///     <see cref="VoiceConnection.BindExternalOpusSourceAsync" />.</para>
	///     <para>When enabled, the internal Opus encoder is bypassed for externally-supplied frames,
	///     while RTP framing, DAVE E2EE, and AEAD transport encryption are still applied.</para>
	///     <para>Defaults to false.</para>
	/// </summary>
	public bool EnableExternalOpus { internal get; set; } = false;

	/// <summary>
	///     Gets or sets the outbound video simulcast layers offered when opening a voice connection.
	///     An empty list keeps the connection audio-only.
	/// </summary>
	public IReadOnlyList<VoiceVideoStreamConfiguration> VideoStreams
	{
		get;
		set
		{
			ArgumentNullException.ThrowIfNull(value);
			if (value.Any(x => x is null))
				throw new ArgumentException("Video stream configuration cannot contain null entries.", nameof(value));
			if (value.Select(x => x.Rid).Distinct(StringComparer.Ordinal).Count() != value.Count)
				throw new ArgumentException("Video stream RIDs must be unique.", nameof(value));
			foreach (var stream in value)
				stream.MaxResolution?.Validate();
			field = Array.AsReadOnly(value.ToArray());
		}
	} = [];

	/// <summary>
	///     Gets or sets the video codecs this connection can send or receive. The default offers H.264 for both directions.
	///     Codec payload types must not collide with one another, the reserved probe payload type 96, or this client's Opus payload type 120.
	/// </summary>
	public IReadOnlyList<VoiceVideoCodecConfiguration> VideoCodecs
	{
		get;
		set
		{
			ArgumentNullException.ThrowIfNull(value);
			if (value.Any(x => x is null))
				throw new ArgumentException("Video codec configuration cannot contain null entries.", nameof(value));
			var payloadTypes = value.SelectMany(x => x.RtxPayloadType.HasValue ? new[] { x.PayloadType, x.RtxPayloadType.Value } : [x.PayloadType]).ToArray();
			if (payloadTypes.Distinct().Count() != payloadTypes.Length)
				throw new ArgumentException("Video and RTX payload types must be unique.", nameof(value));
			if (value.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1))
				throw new ArgumentException("Video codec names must be unique.", nameof(value));
			field = Array.AsReadOnly(value.ToArray());
		}
	} = [new VoiceVideoCodecConfiguration("H264", 103, priority: 1000, rtxPayloadType: 104)];

	/// <summary>
	///     Gets or sets whether the connection advertises video receiving support.
	///     Outbound camera transmission additionally requires one or more <see cref="VideoStreams"/>.
	///     Enabling video also opts into the connection's default receive policy because the voice gateway's media sink
	///     wants apply to both audio and video; <see cref="EnableIncoming"/> still controls local audio decoding and dispatch.
	/// </summary>
	public bool EnableVideo { get; set; }

	/// <summary>
	///     Enables persistent DAVE signing keys and uploads the corresponding public key for the voice session.
	///     This requires a matching native libdave build compiled with <c>PERSISTENT_KEYS=ON</c> and the
	///     experimental <c>daveGetPersistedPublicKey</c> and <c>daveDeletePersistedKeyPair</c> C APIs. It is disabled by
	///     default because it persists cryptographic identity material across sessions. The local experiment currently
	///     supplies this custom ABI only for Windows x64.
	/// </summary>
	public bool EnablePersistentDaveKeys { get; set; }
}
