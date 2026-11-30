using Newtonsoft.Json;

namespace DisCatSharp.Voice.Payloads;

/// <summary>
///     One audio or video codec offered in Select Protocol.
/// </summary>
internal sealed class VoiceCodecPayload
{
	/// <summary>Gets or sets the codec name.</summary>
	[JsonProperty("name")]
	public string Name { get; set; }

	/// <summary>Gets or sets the media type.</summary>
	[JsonProperty("type")]
	public string Type { get; set; }

	/// <summary>Gets or sets the preference priority.</summary>
	[JsonProperty("priority")]
	public int Priority { get; set; }

	/// <summary>Gets or sets the RTP payload type.</summary>
	[JsonProperty("payload_type")]
	public int PayloadType { get; set; }

	/// <summary>Gets or sets the optional retransmission payload type.</summary>
	[JsonProperty("rtx_payload_type", NullValueHandling = NullValueHandling.Ignore)]
	public int? RtxPayloadType { get; set; }

	/// <summary>Gets or sets whether this client can encode this codec.</summary>
	[JsonProperty("encode")]
	public bool Encode { get; set; }

	/// <summary>Gets or sets whether this client can decode this codec.</summary>
	[JsonProperty("decode")]
	public bool Decode { get; set; }
}
