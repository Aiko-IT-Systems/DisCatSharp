using System;
using System.Collections.Generic;

namespace DisCatSharp.Voice.Entities;

/// <summary>
///     Holds authenticated video packets until preceding RTP sequence numbers arrive or the bounded buffer is full.
/// </summary>
internal sealed class VideoRtpReceiveState
{
	private const int MAX_BUFFERED_PACKETS = 64;
	private readonly Dictionary<ushort, VideoRtpReceivedPacket> _buffer = new();
	private readonly HashSet<ushort> _requestedPackets = new();
	private ushort _nextSequence;
	private bool _hasSequence;

	/// <summary>
	///     Queues one packet, releases newly contiguous packets, and reports gaps that have not already been requested.
	/// </summary>
	/// <param name="packet">An authenticated, transport-decrypted packet whose RTX prefix has been removed.</param>
	/// <param name="ready">Packets that are now safe to pass to the codec depacketizer in sequence order.</param>
	/// <param name="missing">Sequence numbers to request through Generic NACK.</param>
	/// <returns>Whether the packet was accepted into the current receive window.</returns>
	public bool Push(VideoRtpReceivedPacket packet, out List<VideoRtpReceivedPacket> ready, out List<ushort> missing)
	{
		ready = new();
		missing = new();
		if (!this._hasSequence)
		{
			this._nextSequence = packet.Sequence;
			this._hasSequence = true;
		}

		var distance = unchecked((short)(packet.Sequence - this._nextSequence));
		if (distance < 0 || this._buffer.ContainsKey(packet.Sequence))
			return false;
		if (distance > MAX_BUFFERED_PACKETS)
		{
			this._buffer.Clear();
			this._requestedPackets.Clear();
			this._nextSequence = packet.Sequence;
			distance = 0;
		}

		this._buffer.Add(packet.Sequence, packet);
		if (distance > 0)
		{
			for (var offset = 0; offset < distance; offset++)
			{
				var sequence = unchecked((ushort)(this._nextSequence + offset));
				if (!this._buffer.ContainsKey(sequence) && this._requestedPackets.Add(sequence))
					missing.Add(sequence);
			}
		}
		else
			this.DrainContiguous(ready);

		return true;
	}

	/// <summary>
	///     Releases packets beginning at the expected sequence while no gap remains.
	/// </summary>
	/// <param name="ready">The ordered output list to append packets to.</param>
	private void DrainContiguous(List<VideoRtpReceivedPacket> ready)
	{
		while (this._buffer.Remove(this._nextSequence, out var packet))
		{
			this._requestedPackets.Remove(this._nextSequence);
			ready.Add(packet);
			this._nextSequence = unchecked((ushort)(this._nextSequence + 1));
		}
	}
}

/// <summary>
///     One authenticated video RTP packet after transport framing and any RTX sequence prefix have been removed.
/// </summary>
/// <param name="Sequence">The original media RTP sequence number.</param>
/// <param name="Timestamp">The RTP frame timestamp.</param>
/// <param name="Marker">Whether this packet ends its encoded frame.</param>
/// <param name="Payload">The codec packet payload.</param>
internal sealed record VideoRtpReceivedPacket(ushort Sequence, uint Timestamp, bool Marker, byte[] Payload);
