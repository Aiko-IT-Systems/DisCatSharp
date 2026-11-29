using System.Threading;
using System.Threading.Tasks;

namespace DisCatSharp.Common.Utilities;

/// <summary>
///     Represents a thread synchronization event that, when signaled, must be reset manually. Unlike
///     <see cref="ManualResetEventSlim" />, this event is asynchronous.
/// </summary>
public sealed class AsyncManualResetEvent
{
	/// <summary>
	///     Gets the task completion source for this event.
	/// </summary>
	private volatile TaskCompletionSource<bool> _resetTcs;

	/// <summary>
	///     Creates a new asynchronous synchronization event with initial state.
	/// </summary>
	/// <param name="initialState">Initial state of this event.</param>
	public AsyncManualResetEvent(bool initialState)
	{
		this._resetTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
		if (initialState)
			this._resetTcs.TrySetResult(initialState);
	}

	/// <summary>
	///     Gets whether this event has been signaled.
	/// </summary>
	public bool IsSet => this._resetTcs?.Task?.IsCompleted == true;

	/// <summary>
	///     Signals the event and schedules its pending waiters.
	/// </summary>
	/// <returns>A completed task once the event is signaled.</returns>
	public Task SetAsync()
	{
		this._resetTcs.TrySetResult(true);
		return Task.CompletedTask;
	}

	/// <summary>
	///     Asynchronously wait for this event to be signaled.
	/// </summary>
	/// <returns></returns>
	public Task WaitAsync()
		=> this._resetTcs.Task;

	/// <summary>
	///     Reset this event's signal state to unsignaled.
	/// </summary>
	public void Reset()
	{
		while (true)
		{
			var tcs = this._resetTcs;
			if (!tcs.Task.IsCompleted || Interlocked.CompareExchange(ref this._resetTcs, new(TaskCreationOptions.RunContinuationsAsynchronously), tcs) == tcs)
				return;
		}
	}
}
