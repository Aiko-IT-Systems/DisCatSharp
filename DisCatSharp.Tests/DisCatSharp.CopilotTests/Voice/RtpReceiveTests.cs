using System;
using System.Buffers.Binary;
using System.Security.Cryptography;

using DisCatSharp.Voice.Codec;
using DisCatSharp.Voice.Enums.Interop;

using Microsoft.Extensions.Logging.Abstractions;

using Xunit;

namespace DisCatSharp.Copilot.Tests.Voice;

/// <summary>
///     Covers Discord RTP transport framing independently of gateway and Opus state.
/// </summary>
public sealed class RtpReceiveTests
{
	/// <summary>
	///     Authenticates the complete RTP header, then removes only the extension and padding.
	/// </summary>
	[Theory]
	[InlineData(0, false, false)]
	[InlineData(0, true, false)]
	[InlineData(2, true, true)]
	[InlineData(15, false, true)]
	public void DecryptsAuthenticatedRtpWithMarkerCsrcsExtensionsAndPadding(int csrcCount, bool extension, bool padding)
	{
		using var rtp = new Rtp();
		var headerLength = 12 + 4 * csrcCount + (extension ? 4 : 0);
		var extensionLength = extension ? 4 : 0;
		byte[] frame = [0, 0xBE, 0xDE, 0x90, 7];
		var plaintext = new byte[extensionLength + frame.Length + (padding ? 3 : 0)];
		frame.CopyTo(plaintext.AsSpan(extensionLength));
		if (padding)
			plaintext[^1] = 3;

		var packet = new byte[headerLength + plaintext.Length + 20];
		packet[0] = (byte)(0x80 | csrcCount | (extension ? 0x10 : 0) | (padding ? 0x20 : 0));
		packet[1] = 0xF8;
		BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), 99);
		BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(8), 42);
		packet.AsSpan(12, csrcCount * 4).Fill(0x55);
		if (extension)
		{
			BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(headerLength - 4), 0xBEDE);
			BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(headerLength - 2), 1);
		}

		packet[^4] = 4;
		var key = new byte[32];
		using var aes = new AesGcm(key, 16);
		var nonce = new byte[12];
		packet.AsSpan(^4).CopyTo(nonce);
		aes.Encrypt(nonce, plaintext, packet.AsSpan(headerLength, plaintext.Length), packet.AsSpan(packet.Length - 20, 16), packet.AsSpan(0, headerLength));

		Assert.False(Rtp.IsOtherMedia(packet));
		rtp.DecodeHeader(packet, out var sequence, out _, out var ssrc, out var hasExtension);
		Assert.Equal(99, sequence);
		Assert.Equal(42u, ssrc);
		Assert.Equal(extension, hasExtension);
		Assert.True(Rtp.TryGetAeadLayout(packet, out var actualHeader, out var actualExtension));
		Assert.Equal(headerLength, actualHeader);
		Assert.Equal(extensionLength, actualExtension);

		using var sodium = new Sodium(key.AsMemory(), NullLogger.Instance);
		var output = new byte[plaintext.Length];
		void Decrypt() => sodium.DecryptAead(packet.AsSpan(actualHeader, output.Length), output,
			packet.AsSpan(packet.Length - 20, 16), packet.AsSpan(^4), packet.AsSpan(0, actualHeader), SodiumEncryptionMode.AeadAes256GcmRtpSize);

		Decrypt();
		var payload = output.AsSpan();
		Assert.True(Rtp.TryStripPayloadFraming(ref payload, actualExtension, padding));
		Assert.Equal(frame, payload.ToArray());

		packet[actualHeader - 1] ^= 1;
		Assert.ThrowsAny<CryptographicException>(Decrypt);
		packet[actualHeader - 1] ^= 1;
		packet[^20] ^= 1;
		Assert.ThrowsAny<CryptographicException>(Decrypt);
	}

	/// <summary>
	///     Classifies control and video datagrams without sending them to the audio decoder.
	/// </summary>
	[Theory]
	[InlineData(200)]
	[InlineData(206)]
	[InlineData(0x65)]
	[InlineData(0xE5)]
	public void IgnoresRtcpAndNonOpusRtp(byte payloadType)
		=> Assert.True(Rtp.IsOtherMedia([0x80, payloadType]));

	/// <summary>
	///     Rejects truncated headers, impossible extension lengths, and invalid padding counts.
	/// </summary>
	[Fact]
	public void RejectsMalformedFraming()
	{
		var packet = new byte[48];
		packet[0] = 0x9F;
		packet[1] = 0x78;
		Assert.False(Rtp.TryGetAeadLayout(packet, out _, out _));

		Span<byte> output = [1, 2, 3, 0];
		Assert.False(Rtp.TryStripPayloadFraming(ref output, 4, false));
		Assert.False(Rtp.TryStripPayloadFraming(ref output, 0, true));
		output[^1] = 4;
		Assert.False(Rtp.TryStripPayloadFraming(ref output, 1, true));
	}
}
