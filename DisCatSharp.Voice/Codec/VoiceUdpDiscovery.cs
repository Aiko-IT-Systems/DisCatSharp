using System;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Net;

namespace DisCatSharp.Voice.Codec;

/// <summary>
///     Encodes and validates the fixed-size Discord voice UDP discovery exchange.
/// </summary>
internal static class VoiceUdpDiscovery
{
	/// <summary>
	///     Length of the request and response, including the type and length fields.
	/// </summary>
	public const int PacketLength = 74;

	/// <summary>
	///     Creates the discovery datagram for the SSRC assigned by voice READY.
	/// </summary>
	/// <param name="ssrc">The local voice SSRC.</param>
	/// <returns>The discovery request.</returns>
	public static byte[] CreateProbe(uint ssrc)
	{
		var packet = new byte[PacketLength];
		BinaryPrimitives.WriteUInt16BigEndian(packet, 1);
		BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), PacketLength - 4);
		BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(4), ssrc);
		return packet;
	}

	/// <summary>
	///     Reads a matching discovery reply with a terminated address and nonzero port.
	/// </summary>
	/// <param name="packet">The received UDP datagram.</param>
	/// <param name="ssrc">The SSRC sent in the discovery request.</param>
	/// <param name="address">The address observed by the voice server.</param>
	/// <param name="port">The port observed by the voice server.</param>
	/// <returns>Whether the reply matches this discovery exchange.</returns>
	public static bool TryParseReply(ReadOnlySpan<byte> packet, uint ssrc, [NotNullWhen(true)] out IPAddress? address, out ushort port)
	{
		address = null;
		port = 0;
		if (packet.Length != PacketLength
		    || BinaryPrimitives.ReadUInt16BigEndian(packet) != 2
		    || BinaryPrimitives.ReadUInt16BigEndian(packet[2..]) != PacketLength - 4
		    || BinaryPrimitives.ReadUInt32BigEndian(packet[4..]) != ssrc)
			return false;

		var addressField = packet[8..^2];
		var terminator = addressField.IndexOf((byte)0);
		port = BinaryPrimitives.ReadUInt16BigEndian(packet[^2..]);
		return terminator > 0 && port != 0 && IPAddress.TryParse(addressField[..terminator], out address);
	}
}
