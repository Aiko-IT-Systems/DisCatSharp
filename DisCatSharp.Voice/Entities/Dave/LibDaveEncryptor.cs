using System;
using System.Buffers;
using System.Collections.Generic;
using System.Threading;

using DisCatSharp.Voice.Enums.Dave;
using DisCatSharp.Voice.Interfaces.Dave;

using DisCatSharp.Voice.Interop.Dave;

namespace DisCatSharp.Voice.Entities.Dave;

/// <summary>
///     <see cref="IDaveEncryptor"/> backed by the native libdave encryptor.
///     One instance per <c>VoiceConnection</c> (outbound direction).
/// </summary>
internal sealed class LibDaveEncryptor : IDaveEncryptor
{
	/// <summary>
	///     Integer constant passed to libdave to identify audio media frames.
	/// </summary>
	private const int DaveMediaTypeAudio = 0;
	private const int DaveMediaTypeVideo = 1;

	/// <summary>
	///     Codec constant for Opus audio (matches DAVECodec enum in dave.h).
	/// </summary>
	private readonly Dictionary<uint, DaveCodec> _registeredSsrcs = [];

	/// <summary>
	///     Maximum number of overhead bytes the native encryptor may add beyond the plaintext length.
	/// </summary>
	private const int MaxEncryptedOverhead = 256;

	private readonly DaveEncryptorSafeHandle _handle;

	// Native state is mutable; lock is required rather than atomic swap.
	// The _handle points to opaque libdave memory that is mutated in-place by every API call
	// (EncryptorSetKeyRatchet, EncryptorEncrypt, EncryptorSetPassthroughMode).  There is no
	// safe way to snapshot or atomically exchange this state, so lock(_sync) serialises all
	// operations on the native handle.
	private readonly Lock _sync = new();

	/// <summary>
	///     Creates the native libdave encryptor handle via <see cref="DaveNative.EncryptorCreate"/>.
	/// </summary>
	/// <exception cref="InvalidOperationException">Thrown when the native encryptor could not be created.</exception>
	public LibDaveEncryptor()
	{
		this._handle = DaveNative.EncryptorCreate();
		if (this._handle.IsInvalid)
			throw new InvalidOperationException("[DAVE] Failed to create native encryptor.");
	}

	/// <inheritdoc/>
	public bool IsActive { get; private set; }

	/// <inheritdoc/>
	public void TransitionTo(DaveRatchetInstaller? installer, bool passthrough)
	{
		lock (this._sync)
		{
			if (installer is { } value)
			{
				if (!value.IsNative || value.NativeHandle is null || value.NativeHandle.IsInvalid)
					throw new ArgumentException("LibDaveEncryptor requires a valid native ratchet handle.", nameof(installer));

				DaveNative.EncryptorSetKeyRatchet(this._handle, value.NativeHandle);
				value.NativeHandle.Dispose();
			}
			else
			{
				DaveNative.EncryptorClearKeyRatchet(this._handle, IntPtr.Zero);
			}

			DaveNative.EncryptorSetPassthroughMode(this._handle, passthrough);
			this.IsActive = !passthrough && installer.HasValue;
		}
	}

	/// <inheritdoc/>
	public unsafe bool TryEncrypt(ReadOnlySpan<byte> frame, uint ssrc, DaveCodec codec, out byte[] result, out int resultLength)
	{
		result = null!;
		resultLength = 0;

		lock (this._sync)
		{
			if (!this.IsActive || frame.IsEmpty)
				return false;

			var outCapacity = (nuint)(frame.Length + MaxEncryptedOverhead);
			var rented = ArrayPool<byte>.Shared.Rent((int)outCapacity);
			var success = false;
			try
			{
				fixed (byte* pFrame = frame)
				fixed (byte* pOut = rented)
				{
					// Register this SSRC→Opus mapping on first use so libdave applies correct frame
					// partitioning. Without this, CodecForSsrc returns Unknown and triggers an assert
					// in debug builds; the fallback behavior is identical for Opus, but explicit is safer.
					if (!this._registeredSsrcs.TryGetValue(ssrc, out var registeredCodec) || registeredCodec != codec)
					{
						DaveNative.EncryptorAssignSsrcToCodec(this._handle, ssrc, (int)codec);
						this._registeredSsrcs[ssrc] = codec;
					}

					// ssrc is the connection's own RTP SSRC (from the READY payload).
					// libdave embeds it in the SFrame header for sender identification;
					// passing 0 would produce frames with incorrect sender metadata.
					var mediaType = codec is DaveCodec.Opus ? DaveMediaTypeAudio : DaveMediaTypeVideo;
					var rc = DaveNative.EncryptorEncrypt(
						this._handle,
						mediaType,
						ssrc,
						pFrame, (nuint)frame.Length,
						pOut, outCapacity,
						out var written);

					if (rc != 0 || written == 0)
					{
						result = [];
						resultLength = 0;
						return false;
					}

					result = rented;       // transfer ownership; caller returns to pool
					resultLength = (int)written;
					success = true;
					return true;
				}
			}
			finally
			{
				if (!success)
					ArrayPool<byte>.Shared.Return(rented);
			}
		}
	}

	/// <inheritdoc/>
	public void Dispose()
		=> this._handle.Dispose();
}
