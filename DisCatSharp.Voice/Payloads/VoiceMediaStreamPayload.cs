using Newtonsoft.Json;

namespace DisCatSharp.Voice.Payloads;

/// <summary>
///     Describes one negotiated outbound video layer in voice gateway payloads.
/// </summary>
internal sealed class VoiceMediaStreamPayload
{
	/// <summary>
	///     Gets or sets the media type, such as <c>video</c> or <c>screen</c>.
	/// </summary>
	[JsonProperty("type")]
	public string? Type { get; set; }

	/// <summary>
	///     Gets or sets the RTP stream identifier for the simulcast layer.
	/// </summary>
	[JsonProperty("rid")]
	public string? Rid { get; set; }

	/// <summary>
	///     Gets or sets the requested or negotiated quality from 0 through 100.
	/// </summary>
	[JsonProperty("quality")]
	public int? Quality { get; set; }

	/// <summary>
	///     Gets or sets whether this layer is currently active.
	/// </summary>
	[JsonProperty("active")]
	public bool? Active { get; set; }

	/// <summary>
	///     Gets or sets the maximum bitrate in bits per second.
	/// </summary>
	[JsonProperty("max_bitrate")]
	public int? MaxBitrate { get; set; }

	/// <summary>
	///     Gets or sets the maximum frame rate in frames per second.
	/// </summary>
	[JsonProperty("max_framerate")]
	public int? MaxFramerate { get; set; }

	/// <summary>
	///     Gets or sets the layer's resolution limit.
	/// </summary>
	[JsonProperty("max_resolution")]
	public VoiceStreamResolutionPayload? MaxResolution { get; set; }

	/// <summary>
	///     Gets or sets the primary RTP synchronization source identifier.
	/// </summary>
	[JsonProperty("ssrc")]
	public uint? Ssrc { get; set; }

	/// <summary>
	///     Gets or sets the retransmission RTP synchronization source identifier.
	/// </summary>
	[JsonProperty("rtx_ssrc")]
	public uint? RtxSsrc { get; set; }
}

/// <summary>
///     Describes a negotiated video layer resolution.
/// </summary>
internal sealed class VoiceStreamResolutionPayload
{
	/// <summary>
	///     Gets or sets whether the dimensions are fixed or follow the source.
	/// </summary>
	[JsonProperty("type")]
	public string? Type { get; set; }

	/// <summary>
	///     Gets or sets the frame width in pixels.
	/// </summary>
	[JsonProperty("width")]
	public int? Width { get; set; }

	/// <summary>
	///     Gets or sets the frame height in pixels.
	/// </summary>
	[JsonProperty("height")]
	public int? Height { get; set; }
}
