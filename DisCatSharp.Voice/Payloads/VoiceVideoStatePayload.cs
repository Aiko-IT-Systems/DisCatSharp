using System.Collections.Generic;

using Newtonsoft.Json;

namespace DisCatSharp.Voice.Payloads;

/// <summary>
///     Announces the local camera video stream state to the voice gateway.
/// </summary>
internal sealed class VoiceVideoStatePayload
{
	/// <summary>
	///     Gets or sets the local audio SSRC associated with this video state.
	/// </summary>
	[JsonProperty("audio_ssrc")]
	public uint AudioSsrc { get; set; }

	/// <summary>
	///     Gets or sets the selected primary video SSRC, or zero when no layer is active.
	/// </summary>
	[JsonProperty("video_ssrc")]
	public uint VideoSsrc { get; set; }

	/// <summary>
	///     Gets or sets the RTX SSRC paired with the selected primary layer.
	/// </summary>
	[JsonProperty("rtx_ssrc")]
	public uint RtxSsrc { get; set; }

	/// <summary>
	///     Gets or sets every negotiated video layer and its current active state.
	/// </summary>
	[JsonProperty("streams")]
	public IReadOnlyList<VoiceMediaStreamPayload> Streams { get; set; } = [];
}
