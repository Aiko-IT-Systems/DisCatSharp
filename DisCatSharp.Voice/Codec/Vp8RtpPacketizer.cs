using System;
using System.Collections.Generic;

namespace DisCatSharp.Voice.Codec;

/// <summary>
///     Splits encoded VP8 frames into RTP payloads with the VP8 payload descriptor.
/// </summary>
internal static class Vp8RtpPacketizer
{
	/// <summary>
	///     Splits one encoded VP8 frame into payloads small enough for RTP transport.
	/// </summary>
	/// <param name="frame">The encoded VP8 frame bytes.</param>
	/// <param name="maximumPayloadSize">Maximum RTP payload size, including the VP8 descriptor byte.</param>
	/// <returns>Payloads in send order; the caller marks only the last payload with the RTP marker bit.</returns>
	public static IReadOnlyList<byte[]> Packetize(ReadOnlySpan<byte> frame, int maximumPayloadSize)
	{
		if (frame.IsEmpty)
			throw new ArgumentException("The VP8 frame cannot be empty.", nameof(frame));
		if (maximumPayloadSize < 2)
			throw new ArgumentOutOfRangeException(nameof(maximumPayloadSize));

		var packets = new List<byte[]>((frame.Length + maximumPayloadSize - 2) / (maximumPayloadSize - 1));
		var offset = 0;
		var first = true;
		while (offset < frame.Length)
		{
			var count = Math.Min(maximumPayloadSize - 1, frame.Length - offset);
			var packet = new byte[count + 1];
			// S=1 and PartID=0 on the first packet; continuations use S=0 and PartID=0.
			packet[0] = first ? (byte)0x10 : (byte)0x00;
			frame.Slice(offset, count).CopyTo(packet.AsSpan(1));
			packets.Add(packet);
			offset += count;
			first = false;
		}

		return packets;
	}
}
