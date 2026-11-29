using System;
using System.Threading.Tasks;

using Xunit;

namespace DisCatSharp.Copilot.Tests;

/// <summary>
///     Verifies the public reset event used by voice and the internal event used by REST.
/// </summary>
public sealed class AsyncManualResetEventTests
{
	/// <summary>
	///     Ensures both the first and subsequent generations schedule their waiters asynchronously.
	/// </summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task SetAndReset_ScheduleEveryGenerationAsynchronously(bool internalEvent)
	{
		if (internalEvent)
		{
			var resetEvent = new global::DisCatSharp.AsyncManualResetEvent();
			await CheckGenerationsAsync(resetEvent.WaitAsync, resetEvent.SetAsync, resetEvent.Reset);
		}
		else
		{
			var resetEvent = new Common.Utilities.AsyncManualResetEvent(false);
			await CheckGenerationsAsync(resetEvent.WaitAsync, resetEvent.SetAsync, resetEvent.Reset);
		}
	}

	/// <summary>
	///     Checks that a reset creates a fresh unsignaled task with the same continuation policy.
	/// </summary>
	private static async Task CheckGenerationsAsync(Func<Task> waitAsync, Func<Task> setAsync, Action reset)
	{
		for (var generation = 0; generation < 2; generation++)
		{
			var waiter = waitAsync();
			Assert.False(waiter.IsCompleted);
			Assert.True(waiter.CreationOptions.HasFlag(TaskCreationOptions.RunContinuationsAsynchronously));

			await setAsync();
			Assert.True(waiter.IsCompletedSuccessfully);
			reset();
		}
	}
}
