using System;

using DisCatSharp.EventArgs;

namespace DisCatSharp.Voice.EventArgs;

/// <summary>
///     Contains one received encoded video frame after RTP reassembly and DAVE decryption.
/// </summary>
public sealed class VoiceVideoFrameEventArgs : DiscordEventArgs
{
	/// <summary>Initializes a new video frame event argument.</summary>
	/// <param name="provider">The Discord service provider.</param>
	internal VoiceVideoFrameEventArgs(IServiceProvider provider)
		: base(provider)
	{ }

	/// <summary>Gets the remote user's ID owning the video stream.</summary>
	public ulong UserId { get; internal set; }

	/// <summary>Gets the primary RTP SSRC of the stream.</summary>
	public uint Ssrc { get; internal set; }

	/// <summary>Gets the RTP timestamp of the frame.</summary>
	public uint Timestamp { get; internal set; }

	/// <summary>Gets the negotiated codec name.</summary>
	public string Codec { get; internal set; }

	/// <summary>Gets the encoded frame: Annex B for H.264/H.265 and raw frame bytes for VP8/VP9.</summary>
	public ReadOnlyMemory<byte> EncodedData { get; internal set; }
}
