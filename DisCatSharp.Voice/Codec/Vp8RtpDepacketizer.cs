using System;
using System.IO;

namespace DisCatSharp.Voice.Codec;

/// <summary>
///     Reassembles ordered VP8 RTP payloads into one encoded frame.
/// </summary>
internal sealed class Vp8RtpDepacketizer
{
	/// <summary>Collects frame bytes after removing their VP8 payload descriptors.</summary>
	private readonly MemoryStream _frame = new();
	/// <summary>RTP timestamp associated with the current frame.</summary>
	private uint? _timestamp;
	/// <summary>Last RTP sequence number accepted for the current frame.</summary>
	private ushort? _lastSequence;
	/// <summary>Whether partition zero has begun for the current VP8 frame.</summary>
	private bool _frameStarted;

	/// <summary>
	///     Adds a VP8 RTP payload and returns the encoded frame when the marker bit is set.
	/// </summary>
	/// <param name="payload">The RTP payload including its VP8 payload descriptor.</param>
	/// <param name="timestamp">The RTP timestamp.</param>
	/// <param name="sequence">The RTP sequence number.</param>
	/// <param name="marker">Whether this packet ends the frame.</param>
	/// <param name="frame">The completed VP8 frame, when available.</param>
	/// <returns>Whether a complete frame was produced.</returns>
	public bool TryPush(ReadOnlySpan<byte> payload, uint timestamp, ushort sequence, bool marker, out byte[]? frame)
	{
		frame = null;
		if (!TryGetFramePayload(payload, out var descriptorLength, out var startsPartition))
		{
			this.Reset();
			return false;
		}

		if (this._timestamp != timestamp || this._lastSequence.HasValue && unchecked((ushort)(this._lastSequence.Value + 1)) != sequence)
			this.Reset();
		this._timestamp = timestamp;
		this._lastSequence = sequence;

		var partitionId = payload[0] & 0x0F;
		if (startsPartition)
		{
			if (partitionId != 0 || this._frameStarted)
			{
				this.Reset();
				return false;
			}
			this._frameStarted = true;
		}
		else if (!this._frameStarted || partitionId != 0)
		{
			this.Reset();
			return false;
		}

		this._frame.Write(payload[descriptorLength..]);
		if (!marker)
			return false;
		if (!this._frameStarted || this._frame.Length == 0)
		{
			this.Reset();
			return false;
		}

		frame = this._frame.ToArray();
		this.Reset();
		return true;
	}

	/// <summary>Parses the optional VP8 descriptor fields and locates the frame partition bytes.</summary>
	/// <param name="payload">An RTP payload including VP8 descriptor.</param>
	/// <param name="descriptorLength">Length of all descriptor fields.</param>
	/// <param name="startsPartition">Whether the descriptor marks the start of a partition.</param>
	/// <returns>Whether the descriptor is complete and valid.</returns>
	private static bool TryGetFramePayload(ReadOnlySpan<byte> payload, out int descriptorLength, out bool startsPartition)
	{
		descriptorLength = 0;
		startsPartition = false;
		if (payload.IsEmpty)
			return false;

		var first = payload[0];
		if ((first & 0x40) != 0)
			return false; // Reserved bit must be zero.

		descriptorLength = 1;
		startsPartition = (first & 0x10) != 0;
		if ((first & 0x80) == 0)
			return payload.Length > descriptorLength;

		if (payload.Length <= descriptorLength)
			return false;
		var extension = payload[descriptorLength++];
		if ((extension & 0x0F) != 0)
			return false; // Reserved bits must be zero.

		if ((extension & 0x80) != 0)
		{
			if (payload.Length <= descriptorLength)
				return false;
			var pictureId = payload[descriptorLength++];
			if ((pictureId & 0x80) != 0)
			{
				if (payload.Length <= descriptorLength)
					return false;
				descriptorLength++;
			}
		}

		if ((extension & 0x40) != 0)
		{
			if (payload.Length <= descriptorLength)
				return false;
			descriptorLength++;
		}

		if ((extension & 0x30) != 0)
		{
			if (payload.Length <= descriptorLength)
				return false;
			var layer = payload[descriptorLength++];
			if ((extension & 0x20) != 0 && (layer & 0x80) != 0)
			{
				if (payload.Length <= descriptorLength)
					return false;
				descriptorLength++;
			}
		}

		return payload.Length > descriptorLength;
	}

	/// <summary>
	///     Clears a partial VP8 frame after a sequence gap, timestamp change, or malformed payload.
	/// </summary>
	/// <summary>Discards a partial frame after malformed framing or a sequence gap.</summary>
	private void Reset()
	{
		this._frame.SetLength(0);
		this._timestamp = null;
		this._lastSequence = null;
		this._frameStarted = false;
	}
}
