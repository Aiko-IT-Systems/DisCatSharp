using System;

namespace DisCatSharp.Voice.Entities;

/// <summary>
///     Describes one video codec offered to a Discord voice session.
/// </summary>
public sealed record VoiceVideoCodecConfiguration
{
	/// <summary>
	///     Creates a video codec offer.
	/// </summary>
	/// <param name="name">Codec name recognized by Discord, such as <c>H264</c>, <c>H265</c>, <c>VP8</c>, <c>VP9</c>, or <c>AV1</c>.</param>
	/// <param name="payloadType">Video RTP payload type from 97 through 127, excluding this client's Opus type 120.</param>
	/// <param name="priority">Codec preference. Lower values are preferred.</param>
	/// <param name="rtxPayloadType">Optional video RTP payload type for retransmissions, excluding this client's Opus type 120.</param>
	/// <param name="encode">Whether this client can send this codec.</param>
	/// <param name="decode">Whether this client can receive this codec.</param>
	public VoiceVideoCodecConfiguration(string name, int payloadType, int priority = 1000, int? rtxPayloadType = null, bool encode = true, bool decode = true)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(name);
		ValidatePayloadType(payloadType, nameof(payloadType));
		if (rtxPayloadType.HasValue)
			ValidatePayloadType(rtxPayloadType.Value, nameof(rtxPayloadType));
		if (rtxPayloadType == payloadType)
			throw new ArgumentException("The video and RTX payload types must differ.", nameof(rtxPayloadType));
		if (priority <= 0)
			throw new ArgumentOutOfRangeException(nameof(priority), "Codec priority must be positive.");
		if (!encode && !decode)
			throw new ArgumentException("A codec offer must support encoding, decoding, or both.");

		this.Name = name;
		this.PayloadType = payloadType;
		this.Priority = priority;
		this.RtxPayloadType = rtxPayloadType;
		this.Encode = encode;
		this.Decode = decode;
	}

	/// <summary>Gets the codec name used in the voice protocol.</summary>
	public string Name { get; }

	/// <summary>Gets the dynamic RTP payload type.</summary>
	public int PayloadType { get; }

	/// <summary>Gets the codec preference, where lower values are preferred.</summary>
	public int Priority { get; }

	/// <summary>Gets the optional retransmission payload type.</summary>
	public int? RtxPayloadType { get; }

	/// <summary>Gets whether this client can encode this codec.</summary>
	public bool Encode { get; }

	/// <summary>Gets whether this client can decode this codec.</summary>
	public bool Decode { get; }

	private static void ValidatePayloadType(int payloadType, string parameterName)
	{
		if (payloadType is < 97 or > 127 or 120)
			throw new ArgumentOutOfRangeException(parameterName, "Video payload types must be in the range 97 through 127, excluding 120 which this client uses for Opus; type 96 is reserved for probe packets.");
	}
}
