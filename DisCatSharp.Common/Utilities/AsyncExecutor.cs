using System;
using System.Threading.Tasks;

namespace DisCatSharp.Common.Utilities;

/// <summary>
///     Provides a simplified way of executing asynchronous code synchronously.
/// </summary>
public class AsyncExecutor
{
	/// <summary>
	///     Creates a new instance of asynchronous executor.
	/// </summary>
	public AsyncExecutor()
	{ }

	/// <summary>
	///     Executes a specified task in an asynchronous manner, waiting for its completion.
	/// </summary>
	/// <param name="task">Task to execute.</param>
	public void Execute(Task task)
	{
		ArgumentNullException.ThrowIfNull(task);

		try
		{
			task.GetAwaiter().GetResult();
		}
		catch when (task.Exception is { InnerExceptions.Count: > 1 })
		{
			throw task.Exception;
		}
	}

	/// <summary>
	///     Executes a specified task in an asynchronous manner, waiting for its completion, and returning the result.
	/// </summary>
	/// <typeparam name="T">Type of the Task's return value.</typeparam>
	/// <param name="task">Task to execute.</param>
	/// <returns>Task's result.</returns>
	public T? Execute<T>(Task<T> task)
	{
		ArgumentNullException.ThrowIfNull(task);

		try
		{
			return task.GetAwaiter().GetResult();
		}
		catch when (task.Exception is { InnerExceptions.Count: > 1 })
		{
			throw task.Exception;
		}
	}
}
