using System;
using System.Buffers.Binary;
using System.IO;

namespace DisCatSharp.Voice.Codec;

/// <summary>
///     Reassembles H.265 single-NAL, aggregation, and fragmentation RTP payloads into Annex B access units.
/// </summary>
internal sealed class H265RtpDepacketizer
{
	/// <summary>Annex B start code added before each reassembled NAL unit.</summary>
	private static readonly byte[] StartCode = [0, 0, 0, 1];
	/// <summary>Collects complete NAL units for the current access unit.</summary>
	private readonly MemoryStream _frame = new();
	/// <summary>Collects fragments while an H.265 fragmentation unit is incomplete.</summary>
	private readonly MemoryStream _fragment = new();
	/// <summary>RTP timestamp associated with the current access unit.</summary>
	private uint? _timestamp;
	/// <summary>Last RTP sequence number accepted for the current access unit.</summary>
	private ushort? _lastSequence;
	/// <summary>Reconstructed first byte of the fragmented NAL header.</summary>
	private byte _fragmentHeader0;
	/// <summary>Second byte of the fragmented NAL header.</summary>
	private byte _fragmentHeader1;

	/// <summary>
	///     Adds one H.265 RTP payload and emits an access unit when the marker bit is set.
	/// </summary>
	/// <param name="payload">The H.265 RTP payload.</param>
	/// <param name="timestamp">RTP timestamp.</param>
	/// <param name="sequence">RTP sequence number.</param>
	/// <param name="marker">Whether this packet ends the frame.</param>
	/// <param name="accessUnit">The completed Annex B access unit, when available.</param>
	/// <returns>Whether a complete access unit was produced.</returns>
	public bool TryPush(ReadOnlySpan<byte> payload, uint timestamp, ushort sequence, bool marker, out byte[]? accessUnit)
	{
		accessUnit = null;
		if (payload.Length < 2)
		{
			this.Reset();
			return false;
		}

		if (this._timestamp != timestamp || this._lastSequence.HasValue && unchecked((ushort)(this._lastSequence.Value + 1)) != sequence)
			this.Reset();
		this._timestamp = timestamp;
		this._lastSequence = sequence;

		var nalType = (payload[0] >> 1) & 0x3F;
		if (nalType <= 47)
		{
			this._fragment.SetLength(0);
			this.AppendNal(payload);
		}
		else if (nalType == 48)
		{
			this._fragment.SetLength(0);
			var cursor = 2;
			while (cursor + 2 <= payload.Length)
			{
				var nalLength = BinaryPrimitives.ReadUInt16BigEndian(payload[cursor..]);
				cursor += sizeof(ushort);
				if (nalLength < 2 || cursor + nalLength > payload.Length)
				{
					this.Reset();
					return false;
				}
				this.AppendNal(payload.Slice(cursor, nalLength));
				cursor += nalLength;
			}
			if (cursor != payload.Length)
			{
				this.Reset();
				return false;
			}
		}
		else if (nalType == 49 && payload.Length >= 4)
		{
			var fuHeader = payload[2];
			var start = (fuHeader & 0x80) != 0;
			var end = (fuHeader & 0x40) != 0;
			if (start)
			{
				this._fragment.SetLength(0);
				this._fragmentHeader0 = (byte)((payload[0] & 0x81) | ((fuHeader & 0x3F) << 1));
				this._fragmentHeader1 = payload[1];
				this._fragment.WriteByte(this._fragmentHeader0);
				this._fragment.WriteByte(this._fragmentHeader1);
			}
			else if (this._fragment.Length == 0 || this._fragmentHeader1 != payload[1])
			{
				this.Reset();
				return false;
			}

			this._fragment.Write(payload[3..]);
			if (end)
			{
				this.AppendNal(this._fragment.GetBuffer().AsSpan(0, checked((int)this._fragment.Length)));
				this._fragment.SetLength(0);
			}
		}
		else
		{
			this.Reset();
			return false;
		}

		if (!marker)
			return false;
		if (this._fragment.Length != 0 || this._frame.Length == 0)
		{
			this.Reset();
			return false;
		}

		accessUnit = this._frame.ToArray();
		this.Reset();
		return true;
	}

	/// <summary>Appends a complete NAL to the current Annex B access unit.</summary>
	/// <param name="nal">The NAL header and payload.</param>
	private void AppendNal(ReadOnlySpan<byte> nal)
	{
		this._frame.Write(StartCode);
		this._frame.Write(nal);
	}

	/// <summary>Discards partial access-unit and NAL-fragment state.</summary>
	private void Reset()
	{
		this._frame.SetLength(0);
		this._fragment.SetLength(0);
		this._timestamp = null;
		this._lastSequence = null;
	}
}
