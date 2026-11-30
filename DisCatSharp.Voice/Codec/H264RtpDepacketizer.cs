using System;
using System.Buffers.Binary;
using System.IO;

namespace DisCatSharp.Voice.Codec;

/// <summary>
///     Reassembles H.264 single-NAL, STAP-A, and FU-A RTP payloads into Annex B access units.
/// </summary>
internal sealed class H264RtpDepacketizer
{
	private static readonly byte[] StartCode = [0, 0, 0, 1];
	private readonly MemoryStream _frame = new();
	private readonly MemoryStream _fragment = new();
	private uint? _timestamp;
	private ushort? _lastSequence;
	private byte _fragmentHeader;

	/// <summary>
	///     Adds an H.264 RTP payload and returns a complete access unit when the marker bit is set.
	/// </summary>
	/// <param name="payload">The clear RTP payload after transport decryption and RTP framing removal.</param>
	/// <param name="timestamp">RTP timestamp.</param>
	/// <param name="sequence">RTP sequence number.</param>
	/// <param name="marker">Whether this packet ends the video frame.</param>
	/// <param name="accessUnit">The completed Annex B access unit, when available.</param>
	/// <returns>Whether a complete access unit was produced.</returns>
	public bool TryPush(ReadOnlySpan<byte> payload, uint timestamp, ushort sequence, bool marker, out byte[]? accessUnit)
	{
		accessUnit = null;
		if (payload.IsEmpty)
			return false;

		if (this._timestamp != timestamp || this._lastSequence.HasValue && unchecked((ushort)(this._lastSequence.Value + 1)) != sequence)
			this.Reset();
		this._timestamp = timestamp;
		this._lastSequence = sequence;

		var nalType = payload[0] & 0x1F;
		if (nalType is >= 1 and <= 23)
		{
			this._fragment.SetLength(0);
			this.AppendNal(payload);
		}
		else if (nalType == 24)
		{
			this._fragment.SetLength(0);
			var cursor = 1;
			while (cursor + 2 <= payload.Length)
			{
				var nalLength = BinaryPrimitives.ReadUInt16BigEndian(payload[cursor..]);
				cursor += 2;
				if (nalLength == 0 || cursor + nalLength > payload.Length)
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
		else if (nalType == 28 && payload.Length >= 3)
		{
			var fuHeader = payload[1];
			var start = (fuHeader & 0x80) != 0;
			var end = (fuHeader & 0x40) != 0;
			if (start)
			{
				this._fragment.SetLength(0);
				this._fragmentHeader = (byte)((payload[0] & 0xE0) | (fuHeader & 0x1F));
				this._fragment.WriteByte(this._fragmentHeader);
			}
			else if (this._fragment.Length == 0 || this._fragmentHeader != (byte)((payload[0] & 0xE0) | (fuHeader & 0x1F)))
			{
				this.Reset();
				return false;
			}

			this._fragment.Write(payload[2..]);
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
		this._frame.SetLength(0);
		this._timestamp = null;
		this._lastSequence = null;
		return true;
	}

	private void AppendNal(ReadOnlySpan<byte> nal)
	{
		this._frame.Write(StartCode);
		this._frame.Write(nal);
	}

	private void Reset()
	{
		this._frame.SetLength(0);
		this._fragment.SetLength(0);
		this._timestamp = null;
		this._lastSequence = null;
	}
}
