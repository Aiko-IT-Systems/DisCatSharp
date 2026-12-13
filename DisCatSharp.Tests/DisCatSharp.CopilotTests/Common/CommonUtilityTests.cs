using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.Common.Types;
using DisCatSharp.Common.Utilities;

using Xunit;

namespace DisCatSharp.Copilot.Tests.CommonUtilities;

/// <summary>
///     Regressions for task completion, event error reporting, and byte/item accounting.
/// </summary>
public sealed class CommonUtilityTests
{
	/// <summary>Completing before the deadline does not hide a handler fault.</summary>
	[Fact]
	public async Task HandlerFaultBeforeTimeoutIsReported()
	{
		var failure = new InvalidOperationException();
		Exception? reported = null;
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var laterHandlerCalled = false;
		var evt = new AsyncEvent<object, AsyncEventArgs>("Test", TimeSpan.FromSeconds(10), (_, ex, _, _, _) => reported = ex);
		evt.Register((_, _) => gate.Task);
		evt.Register((_, _) =>
		{
			laterHandlerCalled = true;
			return Task.CompletedTask;
		});

		var dispatch = evt.InvokeAsync(new(), new(), AsyncEventExceptionMode.ThrowFatal | AsyncEventExceptionMode.HandleFatal);
		gate.SetException(failure);
		var error = await Assert.ThrowsAsync<AggregateException>(() => dispatch);
		Assert.Same(failure, Assert.Single(error.InnerExceptions));
		Assert.Same(failure, reported);
		Assert.True(laterHandlerCalled);
	}

	/// <summary>Generic execution returns results and propagates faults and cancellation.</summary>
	[Fact]
	public async Task ExecutorObservesTaskCompletion()
	{
		// Isolate the synchronous execution so a regression fails within the deadline.
		var run = Task.Run(() =>
		{
			var executor = new AsyncExecutor();
			Assert.Equal(42, executor.Execute(Task.FromResult(42)));
			var failure = new InvalidOperationException();
			Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => executor.Execute(Task.FromException<int>(failure))));
			Assert.ThrowsAny<OperationCanceledException>(() => executor.Execute(Task.FromCanceled<int>(new CancellationToken(true))));
		});
		await run.WaitAsync(TimeSpan.FromSeconds(2));
	}

	/// <summary>Read offsets are item indices, including at a segment boundary or EOF.</summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void ReadUsesItemsAndReportsRemainingItems(bool segmented)
	{
		using IMemoryBuffer<int> buffer = segmented ? new MemoryBuffer<int>(segmentSize: 64) : new ContinuousMemoryBuffer<int>(initialSize: 64);
		var values = new int[24];
		for (var i = 0; i < values.Length; i++)
			values[i] = i;
		buffer.Write(values);

		var output = new int[2];
		Assert.True(buffer.Read(output.AsSpan(), 15, out var first));
		Assert.Equal(2, first);
		Assert.Equal(new[] { 15, 16 }, output);
		Assert.False(buffer.Read(output.AsSpan(), 23, out var last));
		Assert.Equal(1, last);
		Assert.Equal(23, output[0]);
		Assert.False(buffer.Read(output.AsSpan(), 24, out var atEnd));
		Assert.Equal(0, atEnd);
		Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Read(output.AsSpan(), ulong.MaxValue, out _));
	}

	/// <summary>Short stream reads retain every byte, including an incomplete item.</summary>
	[Theory]
	[InlineData(false, false)]
	[InlineData(false, true)]
	[InlineData(true, false)]
	[InlineData(true, true)]
	public void StreamCopiesOnlyWrittenBytes(bool segmented, bool seekable)
	{
		using IMemoryBuffer<int> buffer = segmented ? new MemoryBuffer<int>(segmentSize: 64) : new ContinuousMemoryBuffer<int>(initialSize: 64);
		using var destination = new MemoryStream();
		buffer.CopyTo(destination);
		Assert.Equal(0, destination.Length);

		using var stream = new ShortReadStream([99, 1, 2, 3, 4, 5], seekable);
		stream.Position = 1;
		buffer.Write(stream);
		Assert.Equal(5UL, buffer.Length);
		Assert.Equal(1UL, buffer.Count);
		Assert.Equal(BitConverter.ToInt32([1, 2, 3, 4]), Assert.Single(buffer.ToArray()));
		buffer.CopyTo(destination);
		Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, destination.ToArray());

		buffer.Clear();
		destination.SetLength(0);
		buffer.CopyTo(destination);
		Assert.Equal(0, destination.Length);
	}

	/// <summary>A stream that returns no more than one byte per read.</summary>
	private sealed class ShortReadStream(byte[] bytes, bool seekable) : MemoryStream(bytes)
	{
		/// <inheritdoc />
		public override bool CanSeek => seekable;

		/// <inheritdoc />
		public override int Read(byte[] buffer, int offset, int count)
			=> base.Read(buffer, offset, Math.Min(1, count));
	}
}
