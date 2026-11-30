using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Security.Cryptography;

namespace DisCatSharp.Voice.Entities;

/// <summary>
///     Tracks the RTP sequence and timestamp for one outbound video simulcast layer.
/// </summary>
internal sealed class VideoRtpSendState
{
	private readonly Dictionary<ushort, (byte[] Payload, uint Timestamp, bool Marker)> _history = new();
	private readonly Queue<ushort> _historyOrder = new();

	/// <summary>Initializes randomized RTP sequence and timestamp values for this media source.</summary>
	public VideoRtpSendState()
	{
		Span<byte> seed = stackalloc byte[sizeof(ushort) + sizeof(uint) + sizeof(ushort)];
		RandomNumberGenerator.Fill(seed);
		this.Sequence = BinaryPrimitives.ReadUInt16BigEndian(seed);
		this.Timestamp = BinaryPrimitives.ReadUInt32BigEndian(seed[sizeof(ushort)..]);
		this.RtxSequence = BinaryPrimitives.ReadUInt16BigEndian(seed[(sizeof(ushort) + sizeof(uint))..]);
	}

	/// <summary>Gets or sets the next RTP sequence number.</summary>
	public ushort Sequence { get; set; }

	/// <summary>Gets or sets the current RTP timestamp.</summary>
	public uint Timestamp { get; set; }

	/// <summary>Gets or sets the next RTX sequence number.</summary>
	public ushort RtxSequence { get; set; }

	/// <summary>Gets the number of RTP payload packets sent on this stream.</summary>
	public uint PacketCount { get; private set; }

	/// <summary>Gets the number of encoded RTP payload octets sent on this stream.</summary>
	public uint OctetCount { get; private set; }

	/// <summary>Stores a copy of a media payload for a later Generic NACK retransmission.</summary>
	/// <param name="sequence">The original primary-stream sequence number.</param>
	/// <param name="timestamp">The original RTP timestamp.</param>
	/// <param name="marker">Whether this packet ended its frame.</param>
	/// <param name="payload">The clear codec RTP payload, before transport encryption.</param>
	public void Record(ushort sequence, uint timestamp, bool marker, ReadOnlySpan<byte> payload)
	{
		if (!this._history.ContainsKey(sequence))
			this._historyOrder.Enqueue(sequence);
		this._history[sequence] = (payload.ToArray(), timestamp, marker);
		while (this._historyOrder.Count > 512)
			this._history.Remove(this._historyOrder.Dequeue());
		this.PacketCount++;
		this.OctetCount += (uint)payload.Length;
	}

	/// <summary>Gets a cached media payload by its original sequence number.</summary>
	/// <param name="sequence">Original sequence number from NACK.</param>
	/// <param name="payload">The stored codec payload.</param>
	/// <param name="timestamp">The stored RTP timestamp.</param>
	/// <param name="marker">Whether the original packet had its marker bit set.</param>
	/// <returns>Whether the requested payload remains in the bounded history.</returns>
	public bool TryGet(ushort sequence, out byte[] payload, out uint timestamp, out bool marker)
	{
		if (this._history.TryGetValue(sequence, out var packet))
		{
			payload = packet.Payload;
			timestamp = packet.Timestamp;
			marker = packet.Marker;
			return true;
		}

		payload = [];
		timestamp = 0;
		marker = false;
		return false;
	}
}
