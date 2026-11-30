using System;
using System.Collections.Generic;

namespace DisCatSharp.Voice.Codec;

/// <summary>
///     Packetizes one non-scalable VP9 frame using the flexible-mode payload descriptor.
/// </summary>
internal static class Vp9RtpPacketizer
{
	/// <summary>
	///     Splits an encoded VP9 frame into RTP payloads.
	/// </summary>
	/// <param name="frame">The encoded VP9 frame.</param>
	/// <param name="maximumPayloadSize">Maximum RTP payload size, including the descriptor.</param>
	/// <returns>Payloads in send order.</returns>
	public static IReadOnlyList<byte[]> Packetize(ReadOnlySpan<byte> frame, int maximumPayloadSize)
	{
		if (frame.IsEmpty)
			throw new ArgumentException("The VP9 frame cannot be empty.", nameof(frame));
		if (maximumPayloadSize < 2)
			throw new ArgumentOutOfRangeException(nameof(maximumPayloadSize));

		var packets = new List<byte[]>((frame.Length + maximumPayloadSize - 2) / (maximumPayloadSize - 1));
		var offset = 0;
		while (offset < frame.Length)
		{
			var count = Math.Min(maximumPayloadSize - 1, frame.Length - offset);
			var packet = new byte[count + 1];
			// B is set only on the first packet; E is set only on the final packet.
			packet[0] = (byte)((offset == 0 ? 0x08 : 0) | (offset + count == frame.Length ? 0x04 : 0));
			frame.Slice(offset, count).CopyTo(packet.AsSpan(1));
			packets.Add(packet);
			offset += count;
		}

		return packets;
	}
}
