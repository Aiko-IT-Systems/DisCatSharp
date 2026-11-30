using System;

using DisCatSharp.Voice.Entities.Dave;

namespace DisCatSharp.Voice.Interfaces.Dave;

/// <summary>
///     Abstraction over an inbound per-user DAVE frame decryptor.
///     Managed implementation: <see cref="DaveDecryptor"/>.
///     Native implementation: <c>LibDaveDecryptor</c>.
/// </summary>
internal interface IDaveDecryptor : IDisposable
{
	/// <summary>
	///     Attempts to decrypt a DAVE-encrypted frame.
	/// </summary>
	/// <param name="frame">The raw received frame (may or may not carry a DAVE footer).</param>
	/// <param name="mediaType">DAVE media type: 0 for audio or 1 for video.</param>
	/// <param name="result">On success, a buffer rented from <see cref="System.Buffers.ArrayPool{T}.Shared"/> containing the decrypted payload.</param>
	/// <param name="resultLength">Number of valid bytes in <paramref name="result"/>.</param>
	/// <remarks>
	///     On success, <paramref name="result"/> is a buffer rented from
	///     <see cref="System.Buffers.ArrayPool{T}.Shared"/>.
	///     The caller MUST return it via <c>ArrayPool&lt;byte&gt;.Shared.Return(result)</c>
	///     after consuming <c>result[0..resultLength]</c>.
	///     On failure, <paramref name="result"/> is <see langword="null"/> and must NOT be returned.
	/// </remarks>
	bool TryDecrypt(ReadOnlySpan<byte> frame, int mediaType, out byte[] result, out int resultLength);

	/// <summary>
	///     Transitions the receiver to a new epoch and passthrough mode while retaining prior
	///     media keys for libdave's transition grace period.
	/// </summary>
	/// <param name="installer">
	///     The new epoch ratchet, or <see langword="null"/> when transitioning to protocol version 0.
	/// </param>
	/// <param name="passthrough">Whether frames without a DAVE footer may pass through.</param>
	void TransitionTo(DaveRatchetInstaller? installer, bool passthrough);
}
