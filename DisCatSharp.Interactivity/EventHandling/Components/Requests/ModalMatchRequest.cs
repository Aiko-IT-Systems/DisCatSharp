using System;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.EventArgs;

namespace DisCatSharp.Interactivity.EventHandling;

/// <summary>
///     Represents a match that is being waited for.
/// </summary>
internal class ModalMatchRequest : IDisposable
{
	protected readonly CancellationToken Cancellation;
	protected readonly Func<ComponentInteractionCreateEventArgs, bool> Predicate;

	/// <summary>
	///     Initializes a new instance of the <see cref="ModalMatchRequest" /> class.
	/// </summary>
	/// <param name="customId">The custom id.</param>
	/// <param name="predicate">The predicate.</param>
	/// <param name="cancellation">The cancellation token.</param>
	public ModalMatchRequest(string customId, Func<ComponentInteractionCreateEventArgs, bool> predicate, CancellationToken cancellation)
	{
		this.CustomId = customId;
		this.Predicate = predicate;
		this.Cancellation = cancellation;
		this._cancellationRegistration = this.Cancellation.Register(() => this.Tcs.TrySetResult(null));
	}

	/// <summary>Completes the wait when its caller cancels.</summary>
	private readonly CancellationTokenRegistration _cancellationRegistration;

	/// <summary>Unregisters the caller cancellation callback when the wait ends.</summary>
	public void Dispose() => this._cancellationRegistration.Dispose();

	/// <summary>
	///     The id to wait on. This should be uniquely formatted to avoid collisions.
	/// </summary>
	public string CustomId { get; private set; }

	/// <summary>
	///     The completion source that represents the result of the match.
	/// </summary>
	public TaskCompletionSource<ComponentInteractionCreateEventArgs> Tcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

	/// <summary>
	///     Whether it is a match.
	/// </summary>
	/// <param name="args">The arguments.</param>
	public bool IsMatch(ComponentInteractionCreateEventArgs args) => this.Predicate(args);
}
