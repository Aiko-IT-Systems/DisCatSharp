using System;
using System.Collections.Generic;

namespace DisCatSharp.Voice.Codec;

/// <summary>
///     Packetizes an Annex B H.264 access unit into RTP payloads using single NAL units and FU-A.
/// </summary>
internal static class H264RtpPacketizer
{
	/// <summary>
	///     Splits an Annex B access unit into RTP payloads.
	/// </summary>
	/// <param name="accessUnit">An Annex B H.264 access unit, optionally containing DAVE supplemental bytes at its end.</param>
	/// <param name="maximumPayloadSize">Maximum RTP payload size per packet.</param>
	/// <returns>Payloads in send order; the caller marks only the last payload with the RTP marker bit.</returns>
	public static IReadOnlyList<byte[]> Packetize(ReadOnlySpan<byte> accessUnit, int maximumPayloadSize)
	{
		if (accessUnit.IsEmpty)
			throw new ArgumentException("The H.264 access unit cannot be empty.", nameof(accessUnit));
		if (maximumPayloadSize < 3)
			throw new ArgumentOutOfRangeException(nameof(maximumPayloadSize));

		var nals = GetNalUnits(accessUnit);
		if (nals.Count == 0)
			throw new ArgumentException("The H.264 access unit does not contain Annex B start codes.", nameof(accessUnit));

		var packets = new List<byte[]>();
		foreach (var nal in nals)
		{
			if (nal.Length <= maximumPayloadSize)
			{
				packets.Add(nal.ToArray());
				continue;
			}

			var nalHeader = nal.Span[0];
			var fuIndicator = (byte)((nalHeader & 0xE0) | 28);
			var nalType = (byte)(nalHeader & 0x1F);
			var fragmentSize = maximumPayloadSize - 2;
			var offset = 1;
			while (offset < nal.Length)
			{
				var count = Math.Min(fragmentSize, nal.Length - offset);
				var fragment = new byte[count + 2];
				fragment[0] = fuIndicator;
				fragment[1] = (byte)(nalType | (offset == 1 ? 0x80 : 0) | (offset + count == nal.Length ? 0x40 : 0));
				nal.Span.Slice(offset, count).CopyTo(fragment.AsSpan(2));
				packets.Add(fragment);
				offset += count;
			}
		}

		return packets;
	}

	private static List<ReadOnlyMemory<byte>> GetNalUnits(ReadOnlySpan<byte> frame)
	{
		var result = new List<ReadOnlyMemory<byte>>();
		var starts = new List<(int Offset, int Length)>();
		for (var i = 0; i + 3 <= frame.Length;)
		{
			if (frame[i] == 0 && frame[i + 1] == 0 && frame[i + 2] == 1)
			{
				starts.Add((i, 3));
				i += 3;
			}
			else if (i + 4 <= frame.Length && frame[i] == 0 && frame[i + 1] == 0 && frame[i + 2] == 0 && frame[i + 3] == 1)
			{
				starts.Add((i, 4));
				i += 4;
			}
			else
				i++;
		}

		if (starts.Count == 0)
			return result;

		for (var i = 0; i < starts.Count; i++)
		{
			var start = starts[i].Offset + starts[i].Length;
			var end = i + 1 < starts.Count ? starts[i + 1].Offset : frame.Length;
			while (end > start && frame[end - 1] == 0)
				end--;
			if (end > start)
				result.Add(frame[start..end].ToArray());
		}

		return result;
	}
}
