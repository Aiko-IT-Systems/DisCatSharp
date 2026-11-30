using System;
using System.IO;

namespace DisCatSharp.Voice.Codec;

/// <summary>
///     Reassembles VP9 RTP frame fragments and removes their payload descriptors.
/// </summary>
internal sealed class Vp9RtpDepacketizer
{
	/// <summary>Collects frame payload bytes until the descriptor marks the frame end.</summary>
	private readonly MemoryStream _frame = new();
	/// <summary>RTP timestamp associated with the current frame.</summary>
	private uint? _timestamp;
	/// <summary>Last RTP sequence number accepted for the current frame.</summary>
	private ushort? _lastSequence;
	/// <summary>Whether a payload descriptor has started the current frame.</summary>
	private bool _frameStarted;

	/// <summary>
	///     Adds a VP9 RTP payload and returns the encoded frame when its end bit is set.
	/// </summary>
	/// <param name="payload">The payload including VP9 descriptor.</param>
	/// <param name="timestamp">RTP timestamp.</param>
	/// <param name="sequence">RTP sequence number.</param>
	/// <param name="marker">Whether this packet ends the RTP picture.</param>
	/// <param name="frame">The completed frame when available.</param>
	/// <returns>Whether a complete frame was produced.</returns>
	public bool TryPush(ReadOnlySpan<byte> payload, uint timestamp, ushort sequence, bool marker, out byte[]? frame)
	{
		frame = null;
		if (!TryGetFramePayload(payload, out var descriptorLength, out var startsFrame, out var endsFrame))
		{
			this.Reset();
			return false;
		}

		if (this._timestamp != timestamp || this._lastSequence.HasValue && unchecked((ushort)(this._lastSequence.Value + 1)) != sequence)
			this.Reset();
		this._timestamp = timestamp;
		this._lastSequence = sequence;

		if (startsFrame)
		{
			if (this._frameStarted)
			{
				this.Reset();
				return false;
			}
			this._frameStarted = true;
		}
		else if (!this._frameStarted)
		{
			this.Reset();
			return false;
		}

		this._frame.Write(payload[descriptorLength..]);
		if (marker && !endsFrame)
		{
			this.Reset();
			return false;
		}
		if (!endsFrame)
			return false;
		if (this._frame.Length == 0)
		{
			this.Reset();
			return false;
		}

		frame = this._frame.ToArray();
		this.Reset();
		return true;
	}

	/// <summary>Parses optional VP9 descriptor fields and returns the encoded payload offset.</summary>
	/// <param name="payload">An RTP payload containing descriptor and frame bytes.</param>
	/// <param name="descriptorLength">Length of the parsed descriptor.</param>
	/// <param name="startsFrame">Whether the descriptor marks the beginning of a frame.</param>
	/// <param name="endsFrame">Whether the descriptor marks the end of a frame.</param>
	/// <returns>Whether all indicated optional fields are present and valid.</returns>
	private static bool TryGetFramePayload(ReadOnlySpan<byte> payload, out int descriptorLength, out bool startsFrame, out bool endsFrame)
	{
		descriptorLength = 0;
		startsFrame = false;
		endsFrame = false;
		if (payload.IsEmpty)
			return false;

		var descriptor = payload[descriptorLength++];
		var pictureId = (descriptor & 0x80) != 0;
		var predicted = (descriptor & 0x40) != 0;
		var layerIndices = (descriptor & 0x20) != 0;
		var flexible = (descriptor & 0x10) != 0;
		startsFrame = (descriptor & 0x08) != 0;
		endsFrame = (descriptor & 0x04) != 0;
		var scalabilityStructure = (descriptor & 0x02) != 0;
		if (flexible && !pictureId)
			return false;

		if (pictureId)
		{
			if (descriptorLength >= payload.Length)
				return false;
			if ((payload[descriptorLength++] & 0x80) != 0)
			{
				if (descriptorLength >= payload.Length)
					return false;
				descriptorLength++;
			}
		}

		if (layerIndices)
		{
			var layerBytes = flexible ? 1 : 2;
			if (descriptorLength + layerBytes > payload.Length)
				return false;
			descriptorLength += layerBytes;
		}

		if (predicted && flexible)
		{
			var hasMoreReferences = true;
			var referenceCount = 0;
			while (hasMoreReferences)
			{
				if (descriptorLength >= payload.Length || ++referenceCount > 3)
					return false;
				hasMoreReferences = (payload[descriptorLength++] & 0x01) != 0;
			}
		}

		if (scalabilityStructure)
		{
			if (descriptorLength >= payload.Length)
				return false;
			var structure = payload[descriptorLength++];
			var spatialLayers = ((structure >> 5) & 0x07) + 1;
			var hasResolutions = (structure & 0x10) != 0;
			var hasPictureGroup = (structure & 0x08) != 0;
			if (hasResolutions)
			{
				var resolutionBytes = spatialLayers * 4;
				if (descriptorLength + resolutionBytes > payload.Length)
					return false;
				descriptorLength += resolutionBytes;
			}
			if (hasPictureGroup)
			{
				if (descriptorLength >= payload.Length)
					return false;
				var pictures = payload[descriptorLength++];
				for (var i = 0; i < pictures; i++)
				{
					if (descriptorLength >= payload.Length)
						return false;
					var references = (payload[descriptorLength] >> 3) & 0x03;
					descriptorLength++;
					if (descriptorLength + references > payload.Length)
						return false;
					descriptorLength += references;
				}
			}
		}

		return descriptorLength < payload.Length;
	}

	/// <summary>Discards a partial frame after malformed framing or a sequence gap.</summary>
	private void Reset()
	{
		this._frame.SetLength(0);
		this._timestamp = null;
		this._lastSequence = null;
		this._frameStarted = false;
	}
}
