using Newtonsoft.Json;

namespace DisCatSharp.Voice.Payloads;

/// <summary>
///     The voice session description payload.
/// </summary>
internal sealed class VoiceSessionDescriptionPayload
{
	/// <summary>
	///     Gets or sets the secret key.
	/// </summary>
	[JsonProperty("secret_key")]
	public byte[] SecretKey { get; set; }

	/// <summary>
	///     Gets or sets the mode.
	/// </summary>
	[JsonProperty("mode")]
	public string Mode { get; set; }

	/// <summary>
	///     Gets or sets the DAVE protocol version negotiated for this session.
	///     A value of 0 means DAVE E2EE is not active.
	/// </summary>
	[JsonProperty("dave_protocol_version")]
	public int DaveProtocolVersion { get; set; }

	/// <summary>
	///     Gets or sets the negotiated video codec, when the RTC session supports video.
	/// </summary>
	[JsonProperty("video_codec")]
	public string? VideoCodec { get; set; }

	/// <summary>
	///     Gets or sets the negotiated secure video frame format version, when present.
	/// </summary>
	[JsonProperty("secure_frames_version")]
	public int? SecureFramesVersion { get; set; }

	/// <summary>
	///     Gets or sets the media session identifier used for stream DAVE group context, when present.
	/// </summary>
	[JsonProperty("media_session_id")]
	public string? MediaSessionId { get; set; }
}
