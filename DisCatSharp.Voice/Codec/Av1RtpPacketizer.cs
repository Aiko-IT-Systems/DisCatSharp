using System;
using System.Collections.Generic;

namespace DisCatSharp.Voice.Codec;

/// <summary>
///     Packetizes AV1 low-overhead bitstream OBUs into the AOMedia RTP payload format.
/// </summary>
internal static class Av1RtpPacketizer
{
	/// <summary>
	///     Splits one encoded temporal unit into RTP payloads containing one complete or fragmented OBU each.
	/// </summary>
	/// <param name="temporalUnit">Concatenated AV1 OBUs with low-overhead framing.</param>
	/// <param name="maximumPayloadSize">Maximum size of each AV1 RTP payload, including its aggregation header.</param>
	/// <returns>Payloads in RTP sequence order.</returns>
	/// <exception cref="ArgumentException">The temporal unit does not contain valid, sized OBU data.</exception>
	/// <exception cref="ArgumentOutOfRangeException">The RTP payload limit is too small.</exception>
	public static IReadOnlyList<byte[]> Packetize(ReadOnlySpan<byte> temporalUnit, int maximumPayloadSize)
	{
		if (maximumPayloadSize < 2)
			throw new ArgumentOutOfRangeException(nameof(maximumPayloadSize));
		if (temporalUnit.IsEmpty)
			throw new ArgumentException("An AV1 temporal unit cannot be empty.", nameof(temporalUnit));

		var obus = ParseObus(temporalUnit);
		if (obus.Count == 0)
			throw new ArgumentException("The AV1 temporal unit does not contain a supported OBU.", nameof(temporalUnit));

		var payloads = new List<byte[]>();
		for (var obuIndex = 0; obuIndex < obus.Count; obuIndex++)
		{
			var obu = obus[obuIndex];
			var offset = 0;
			while (offset < obu.Length)
			{
				var length = Math.Min(maximumPayloadSize - 1, obu.Length - offset);
				var continues = offset + length < obu.Length;
				var continuation = offset > 0;
				var aggregationHeader = (byte)(0x10 | (continuation ? 0x80 : 0) | (continues ? 0x40 : 0));
				if (obuIndex == 0 && offset == 0 && ((obu[0] >> 3) & 0x0F) == 1)
					aggregationHeader |= 0x08;

				var payload = new byte[length + 1];
				payload[0] = aggregationHeader;
				obu.AsSpan(offset, length).CopyTo(payload.AsSpan(1));
				payloads.Add(payload);
				offset += length;
			}
		}

		return payloads;
	}

	/// <summary>
	///     Reads OBU headers and their optional LEB128 size fields, dropping OBUs the RTP format requires receivers to ignore.
	/// </summary>
	/// <param name="temporalUnit">The encoded temporal unit.</param>
	/// <returns>OBUs copied without changing their bitstream framing.</returns>
	private static List<byte[]> ParseObus(ReadOnlySpan<byte> temporalUnit)
	{
		var obus = new List<byte[]>();
		var offset = 0;
		while (offset < temporalUnit.Length)
		{
			var start = offset;
			var header = temporalUnit[offset++];
			if ((header & 0x81) != 0)
				throw new ArgumentException("The AV1 OBU has a forbidden or reserved header bit set.", nameof(temporalUnit));

			var extensionHeaderLength = (header & 0x04) != 0 ? 1 : 0;
			if (offset + extensionHeaderLength > temporalUnit.Length)
				throw new ArgumentException("The AV1 OBU extension header is incomplete.", nameof(temporalUnit));
			if (extensionHeaderLength == 1)
			{
				var extensionHeader = temporalUnit[offset++];
				if ((extensionHeader & 0x07) != 0)
					throw new ArgumentException("The AV1 OBU extension header has reserved bits set.", nameof(temporalUnit));
			}

			int obuLength;
			if ((header & 0x02) != 0)
			{
				if (!TryReadLeb128(temporalUnit, ref offset, out var payloadLength) || payloadLength > (ulong)(temporalUnit.Length - offset))
					throw new ArgumentException("The AV1 OBU size field is invalid or incomplete.", nameof(temporalUnit));
				obuLength = checked(offset - start + (int)payloadLength);
				offset = start + obuLength;
			}
			else
			{
				obuLength = temporalUnit.Length - start;
				offset = temporalUnit.Length;
			}

			var obuType = (header >> 3) & 0x0F;
			if (obuType is not 0 and not 2 and not 8 and not (>= 9 and <= 15))
				obus.Add(temporalUnit.Slice(start, obuLength).ToArray());
		}

		return obus;
	}

	/// <summary>Reads a bounded unsigned LEB128 integer from an AV1 bitstream.</summary>
	/// <param name="source">The source bytes.</param>
	/// <param name="offset">The read cursor, advanced past the integer on success.</param>
	/// <param name="value">The decoded value.</param>
	/// <returns>Whether a complete, non-overflowing integer was decoded.</returns>
	private static bool TryReadLeb128(ReadOnlySpan<byte> source, ref int offset, out ulong value)
	{
		value = 0;
		for (var index = 0; index < 8 && offset < source.Length; index++)
		{
			var current = source[offset++];
			value |= (ulong)(current & 0x7F) << (index * 7);
			if ((current & 0x80) == 0)
				return true;
		}
		return false;
	}
}
