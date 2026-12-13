using System;
using System.Buffers;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DisCatSharp.Common.Types;

/// <summary>
///     Provides a resizable memory buffer analogous to <see cref="MemoryBuffer{T}" />, using a single continuous memory
///     region instead.
/// </summary>
/// <typeparam name="T">Type of item to hold in the buffer.</typeparam>
public sealed class ContinuousMemoryBuffer<T> : IMemoryBuffer<T> where T : unmanaged
{
	private readonly bool _clear;
	private readonly int _itemSize;

	private readonly MemoryPool<byte> _pool;
	private Memory<byte> _buff;
	private IMemoryOwner<byte> _buffOwner;
	private bool _isDisposed;
	private int _pos;

	/// <summary>
	///     Creates a new buffer with a specified segment size, specified number of initially-allocated segments, and supplied
	///     memory pool.
	/// </summary>
	/// <param name="initialSize">Initial size of the buffer in bytes. Defaults to 64KiB.</param>
	/// <param name="memPool">Memory pool to use for renting buffers. Defaults to <see cref="MemoryPool{T}.Shared" />.</param>
	/// <param name="clearOnDispose">
	///     Determines whether the underlying buffers should be cleared on exit. If dealing with
	///     sensitive data, it might be a good idea to set this option to true.
	/// </param>
	public ContinuousMemoryBuffer(int initialSize = 65536, MemoryPool<byte>? memPool = default, bool clearOnDispose = false)
	{
		this._itemSize = Unsafe.SizeOf<T>();
		this._pool = memPool ?? MemoryPool<byte>.Shared;
		this._clear = clearOnDispose;

		this._buffOwner = this._pool.Rent(initialSize);
		this._buff = this._buffOwner.Memory;

		this._isDisposed = false;
	}

	/// <inheritdoc />
	public ulong Capacity => (ulong)this._buff.Length;

	/// <inheritdoc />
	public ulong Length => (ulong)this._pos;

	/// <inheritdoc />
	public ulong Count => (ulong)(this._pos / this._itemSize);

	/// <inheritdoc />
	public void Write(ReadOnlySpan<T> data)
		=> this.WriteBytes(MemoryMarshal.AsBytes(data));

	/// <summary>
	///     Appends exactly the supplied bytes.
	/// </summary>
	private void WriteBytes(ReadOnlySpan<byte> bytes)
	{
		ObjectDisposedException.ThrowIf(this._isDisposed, this);

		this.EnsureSize(checked(this._pos + bytes.Length));
		bytes.CopyTo(this._buff[this._pos..].Span);
		this._pos += bytes.Length;
	}

	/// <inheritdoc />
	public void Write(T[] data, int start, int count)
		=> this.Write(data.AsSpan(start, count));

	/// <inheritdoc />
	public void Write(ArraySegment<T> data)
		=> this.Write(data.AsSpan());

	/// <inheritdoc />
	public void Write(Stream stream)
	{
		ObjectDisposedException.ThrowIf(this._isDisposed, this);
		ArgumentNullException.ThrowIfNull(stream);

		var buffer = ArrayPool<byte>.Shared.Rent(4096);
		try
		{
			int read;
			while ((read = stream.Read(buffer, 0, buffer.Length)) != 0)
				this.WriteBytes(buffer.AsSpan(0, read));
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer, clearArray: this._clear);
		}
	}

	/// <inheritdoc />
	public bool Read(Span<T> destination, ulong source, out int itemsWritten)
	{
		ObjectDisposedException.ThrowIf(this._isDisposed, this);

		var count = this.Count;
		if (source > count)
			throw new ArgumentOutOfRangeException(nameof(source), "Cannot copy data from beyond the buffer.");

		itemsWritten = (int)Math.Min(count - source, (ulong)destination.Length);
		var offset = (int)(source * (ulong)this._itemSize);
		this._buff.Span.Slice(offset, itemsWritten * this._itemSize).CopyTo(MemoryMarshal.AsBytes(destination));
		return count - source > (ulong)itemsWritten;
	}

	/// <inheritdoc />
	public bool Read(T[] data, int start, int count, ulong source, out int itemsWritten)
		=> this.Read(data.AsSpan(start, count), source, out itemsWritten);

	/// <inheritdoc />
	public bool Read(ArraySegment<T> data, ulong source, out int itemsWritten)
		=> this.Read(data.AsSpan(), source, out itemsWritten);

	/// <inheritdoc />
	public T[] ToArray()
	{
		ObjectDisposedException.ThrowIf(this._isDisposed, this);

		return MemoryMarshal.Cast<byte, T>(this._buff[..this._pos].Span).ToArray();
	}

	/// <inheritdoc />
	public void CopyTo(Stream destination)
	{
		ObjectDisposedException.ThrowIf(this._isDisposed, this);
		ArgumentNullException.ThrowIfNull(destination);

		destination.Write(this._buff.Span[..this._pos]);
	}

	/// <inheritdoc />
	public void Clear()
	{
		ObjectDisposedException.ThrowIf(this._isDisposed, this);

		this._pos = 0;
	}

	/// <summary>
	///     Disposes of any resources claimed by this buffer.
	/// </summary>
	public void Dispose()
	{
		if (this._isDisposed)
			return;

		this._isDisposed = true;
		if (this._clear)
			this._buff.Span.Clear();

		this._buffOwner.Dispose();
		this._buff = default;
	}

	/// <summary>
	///     Ensures the size.
	/// </summary>
	/// <param name="newCapacity">The new capacity.</param>
	private void EnsureSize(int newCapacity)
	{
		var cap = this._buff.Length;
		if (cap >= newCapacity)
			return;

		var newActualCapacity = (int)Math.Min(this._pool.MaxBufferSize, Math.Max((long)cap * 2, newCapacity));
		if (newActualCapacity < newCapacity)
			throw new ArgumentOutOfRangeException(nameof(newCapacity), "Requested capacity exceeds the memory pool limit.");

		var newBuffOwner = this._pool.Rent(newActualCapacity);
		var newBuff = newBuffOwner.Memory;

		this._buff.Span[..this._pos].CopyTo(newBuff.Span);
		if (this._clear)
			this._buff.Span.Clear();

		this._buffOwner.Dispose();
		this._buffOwner = newBuffOwner;
		this._buff = newBuff;
	}
}
