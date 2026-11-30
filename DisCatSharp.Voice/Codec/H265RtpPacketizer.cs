using System;
using System.Collections.Generic;

namespace DisCatSharp.Voice.Codec;

/// <summary>
///     Packetizes Annex B H.265 access units using single NAL units and fragmentation units.
/// </summary>
internal static class H265RtpPacketizer
{
	/// <summary>Annex B start code placed before each NAL unit in the returned access unit.</summary>
	private static readonly byte[] StartCode = [0, 0, 0, 1];

	/// <summary>
	///     Splits an Annex B H.265 access unit into RTP payloads.
	/// </summary>
	/// <param name="accessUnit">An Annex B H.265 access unit.</param>
	/// <param name="maximumPayloadSize">Maximum RTP payload size.</param>
	/// <returns>Payloads in send order.</returns>
	public static IReadOnlyList<byte[]> Packetize(ReadOnlySpan<byte> accessUnit, int maximumPayloadSize)
	{
		if (accessUnit.IsEmpty)
			throw new ArgumentException("The H.265 access unit cannot be empty.", nameof(accessUnit));
		if (maximumPayloadSize < 4)
			throw new ArgumentOutOfRangeException(nameof(maximumPayloadSize));

		var nals = GetNalUnits(accessUnit);
		if (nals.Count == 0)
			throw new ArgumentException("The H.265 access unit does not contain Annex B start codes.", nameof(accessUnit));

		var packets = new List<byte[]>();
		foreach (var nal in nals)
		{
			if (nal.Length < 2)
				throw new ArgumentException("An H.265 NAL unit must contain its two-byte header.", nameof(accessUnit));

			if (nal.Length <= maximumPayloadSize)
			{
				packets.Add(nal.ToArray());
				continue;
			}

			var header = nal.Span;
			var nalType = (byte)((header[0] >> 1) & 0x3F);
			var fragmentHeader0 = (byte)((header[0] & 0x81) | (49 << 1));
			var fragmentSize = maximumPayloadSize - 3;
			var offset = 2;
			while (offset < nal.Length)
			{
				var count = Math.Min(fragmentSize, nal.Length - offset);
				var fragment = new byte[count + 3];
				fragment[0] = fragmentHeader0;
				fragment[1] = header[1];
				fragment[2] = (byte)(nalType | (offset == 2 ? 0x80 : 0) | (offset + count == nal.Length ? 0x40 : 0));
				header.Slice(offset, count).CopyTo(fragment.AsSpan(3));
				packets.Add(fragment);
				offset += count;
			}
		}

		return packets;
	}

	/// <summary>Splits Annex B input into its constituent NAL units.</summary>
	/// <param name="frame">The complete encoded access unit.</param>
	/// <returns>NAL units without their start codes.</returns>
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
