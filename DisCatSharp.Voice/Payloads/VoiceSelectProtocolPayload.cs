using System.Collections.Generic;

using Newtonsoft.Json;

namespace DisCatSharp.Voice.Payloads;

/// <summary>
///     The voice select protocol payload.
/// </summary>
internal sealed class VoiceSelectProtocolPayload
{
	/// <summary>
	///     Gets or sets the protocol.
	/// </summary>
	[JsonProperty("protocol")]
	public string Protocol { get; set; }

	/// <summary>
	///     Gets or sets the data.
	/// </summary>
	[JsonProperty("data")]
	public VoiceSelectProtocolPayloadData Data { get; set; }

	/// <summary>Gets or sets the supported audio and video codecs.</summary>
	[JsonProperty("codecs", NullValueHandling = NullValueHandling.Ignore)]
	public IReadOnlyList<VoiceCodecPayload>? Codecs { get; set; }
}
