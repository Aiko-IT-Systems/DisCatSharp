using System;
using System.IO;

namespace DisCatSharp.Voice.Codec;

/// <summary>
///     Reassembles AV1 OBUs from RTP aggregation payloads into a low-overhead temporal unit.
/// </summary>
internal sealed class Av1RtpDepacketizer
{
	private const int MAXIMUM_TEMPORAL_UNIT_SIZE = 16 * 1024 * 1024;
	private readonly MemoryStream _temporalUnit = new();
	private uint _timestamp;
	private bool _hasTimestamp;
	private bool _continuesObu;
	private bool _discardCurrentObu;

	/// <summary>
	///     Appends one ordered AV1 RTP payload and returns a temporal unit when its marker packet arrives.
	/// </summary>
	/// <param name="payload">The AV1 RTP payload, including the aggregation header.</param>
	/// <param name="timestamp">The RTP timestamp associated with the packet.</param>
	/// <param name="sequence">The ordered RTP sequence number. Ordering is enforced by the caller.</param>
	/// <param name="marker">Whether the packet marks the end of this temporal unit.</param>
	/// <param name="temporalUnit">The reconstructed low-overhead AV1 bytes when a complete unit is available.</param>
	/// <returns>Whether a complete temporal unit was reconstructed.</returns>
	public bool TryPush(ReadOnlySpan<byte> payload, uint timestamp, ushort sequence, bool marker, out byte[]? temporalUnit)
	{
		_ = sequence;
		temporalUnit = null;
		if (payload.Length < 2 || (payload[0] & 0x07) != 0)
		{
			this.Reset();
			return false;
		}

		if (this._hasTimestamp && timestamp != this._timestamp)
		{
			this.Reset();
			if ((payload[0] & 0x80) != 0)
				return false;
		}

		if (!this._hasTimestamp)
		{
			if ((payload[0] & 0x80) != 0)
				return false;
			this._timestamp = timestamp;
			this._hasTimestamp = true;
		}

		var beginsWithContinuation = (payload[0] & 0x80) != 0;
		if (beginsWithContinuation != this._continuesObu)
		{
			this.Reset();
			return false;
		}

		var elementCount = (payload[0] >> 4) & 0x03;
		var endsWithContinuation = (payload[0] & 0x40) != 0;
		var offset = 1;
		var parsedElements = 0;
		while (offset < payload.Length && (elementCount == 0 || parsedElements < elementCount))
		{
			int elementLength;
			if (elementCount != 0 && parsedElements == elementCount - 1)
				elementLength = payload.Length - offset;
			else if (!TryReadLeb128(payload, ref offset, out elementLength))
			{
				this.Reset();
				return false;
			}

			if (elementLength <= 0 || offset + elementLength > payload.Length
				|| this._temporalUnit.Length + elementLength > MAXIMUM_TEMPORAL_UNIT_SIZE)
			{
				this.Reset();
				return false;
			}

			var isContinuation = parsedElements == 0 && beginsWithContinuation;
			var discardObu = isContinuation ? this._discardCurrentObu : ShouldDiscardObu(payload.Slice(offset, elementLength));
			if (!discardObu)
				this._temporalUnit.Write(payload.Slice(offset, elementLength));
			offset += elementLength;
			parsedElements++;
			var isLastElement = offset == payload.Length;
			if (isLastElement)
			{
				this._continuesObu = endsWithContinuation;
				this._discardCurrentObu = endsWithContinuation && discardObu;
			}
			else
				this._discardCurrentObu = false;
		}

		if (offset != payload.Length || (elementCount != 0 && parsedElements != elementCount))
		{
			this.Reset();
			return false;
		}

		if (!marker)
			return false;
		if (this._continuesObu || this._temporalUnit.Length == 0)
		{
			this.Reset();
			return false;
		}

		temporalUnit = this._temporalUnit.ToArray();
		this.Reset();
		return true;
	}

	/// <summary>Clears the in-progress temporal unit after malformed, incomplete, or completed input.</summary>
	private void Reset()
	{
		this._temporalUnit.SetLength(0);
		this._timestamp = 0;
		this._hasTimestamp = false;
		this._continuesObu = false;
		this._discardCurrentObu = false;
	}

	/// <summary>Determines whether a complete OBU element is unsupported or must be ignored by AV1 RTP receivers.</summary>
	/// <param name="obu">A complete OBU or its first fragment.</param>
	/// <returns>Whether the element is a temporal delimiter, tile list, or malformed OBU.</returns>
	private static bool ShouldDiscardObu(ReadOnlySpan<byte> obu)
	{
		if (obu.IsEmpty || (obu[0] & 0x81) != 0)
			return true;
		var obuType = (obu[0] >> 3) & 0x0F;
		return obuType is 0 or 2 or 8 or (>= 9 and <= 15);
	}

	/// <summary>Reads a bounded unsigned LEB128 OBU element length.</summary>
	/// <param name="source">The payload bytes.</param>
	/// <param name="offset">The cursor to advance.</param>
	/// <param name="value">The decoded positive length.</param>
	/// <returns>Whether a complete length was decoded.</returns>
	private static bool TryReadLeb128(ReadOnlySpan<byte> source, ref int offset, out int value)
	{
		value = 0;
		for (var index = 0; index < 5 && offset < source.Length; index++)
		{
			var current = source[offset++];
			var part = (long)(current & 0x7F) << (index * 7);
			if (part > int.MaxValue - value)
				return false;
			value |= (int)part;
			if ((current & 0x80) == 0)
				return value > 0;
		}
		return false;
	}
}
