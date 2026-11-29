using System.Threading;
using System.Threading.Tasks;

namespace DisCatSharp;

// source: https://blogs.msdn.microsoft.com/pfxteam/2012/02/11/building-async-coordination-primitives-part-1-asyncmanualresetevent/
/// <summary>
///     Implements an async version of a <see cref="ManualResetEvent" />.
/// </summary>
internal class AsyncManualResetEvent
{
	/// <summary>
	///     The task completion source.
	/// </summary>
	private volatile TaskCompletionSource<bool> _tsc;

	/// <summary>
	///     Initializes a new instance of the <see cref="AsyncManualResetEvent" /> class.
	/// </summary>
	public AsyncManualResetEvent()
		: this(false)
	{ }

	/// <summary>
	///     Initializes a new instance of the <see cref="AsyncManualResetEvent" /> class.
	/// </summary>
	/// <param name="initialState">If true, initial state.</param>
	public AsyncManualResetEvent(bool initialState)
	{
		this._tsc = new(TaskCreationOptions.RunContinuationsAsynchronously);

		if (initialState) this._tsc.TrySetResult(true);
	}

	/// <summary>
	///     Gets a value indicating whether this is set.
	/// </summary>
	public bool IsSet => this._tsc is { Task.IsCompleted: true };

	/// <summary>
	///     Waits the async waiter.
	/// </summary>
	public Task WaitAsync() => this._tsc.Task;

	/// <summary>
	///     Waits the async waiter with cancellation support.
	/// </summary>
	/// <param name="ct">The cancellation token to observe.</param>
	public Task WaitAsync(CancellationToken ct)
	{
		var task = this._tsc.Task;
		return task.IsCompleted || !ct.CanBeCanceled
			? task
			: task.WaitAsync(ct);
	}

	/// <summary>
	///     Signals the event and schedules its pending waiters.
	/// </summary>
	/// <returns>A completed task once the event is signaled.</returns>
	public Task SetAsync()
	{
		this._tsc.TrySetResult(true);
		return Task.CompletedTask;
	}

	/// <summary>
	///     Resets the async waiter.
	/// </summary>
	public void Reset()
	{
		while (true)
		{
			var tsc = this._tsc;

			if (!tsc.Task.IsCompleted || Interlocked.CompareExchange(ref this._tsc, new(TaskCreationOptions.RunContinuationsAsynchronously), tsc) == tsc)
				return;
		}
	}
}
