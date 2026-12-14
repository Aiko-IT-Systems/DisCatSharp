using System;
using System.Threading;
using System.Threading.Tasks;

using ConcurrentCollections;

using DisCatSharp.EventArgs;

using Microsoft.Extensions.Logging;

namespace DisCatSharp.Interactivity.EventHandling;

/// <summary>
///     A modal-based version of <see cref="EventWaiter{T}" />
/// </summary>
internal class ModalEventWaiter : IDisposable
{
	private readonly DiscordClient _client;
	private readonly ConcurrentHashSet<ModalMatchRequest> _modalMatchRequests = [];

	/// <summary>Serializes wait registration with disposal so no request can be stranded on shutdown.</summary>
	private readonly Lock _requestsLock = new();

	/// <summary>Indicates that this waiter no longer accepts requests. Protected by <see cref="_requestsLock" />.</summary>
	private bool _disposed;

	/// <summary>
	///     Initializes a new instance of the <see cref="ComponentEventWaiter" /> class.
	/// </summary>
	/// <param name="client">The client.</param>
	public ModalEventWaiter(DiscordClient client)
	{
		this._client = client;
		this._client.InternalComponentInteractionCreated.Register(this.Handle);
	}

	/// <summary>
	///     Disposes the waiter.
	/// </summary>
	public void Dispose()
	{
		lock (this._requestsLock)
		{
			if (this._disposed)
				return;

			this._disposed = true;
			foreach (var request in this._modalMatchRequests)
				request.Tcs.TrySetResult(null);

			this._modalMatchRequests.Clear();
		}

		this._client.InternalComponentInteractionCreated.Unregister(this.Handle);
	}

	/// <summary>
	///     Waits for a specified <see cref="ModalMatchRequest" />'s predicate to be fulfilled.
	/// </summary>
	/// <param name="request">The request to wait for.</param>
	/// <returns>The returned args, or null if it timed out.</returns>
	public async Task<ComponentInteractionCreateEventArgs?> WaitForModalMatchAsync(ModalMatchRequest request)
	{
		using var requestLifetime = request;
		lock (this._requestsLock)
		{
			if (this._disposed)
				return null;

			this._modalMatchRequests.Add(request);
		}

		try
		{
			return await request.Tcs.Task.ConfigureAwait(false);
		}
		catch (Exception e)
		{
			this._client.DiagnosticsSink.CaptureException("DisCatSharp.Interactivity", e);
			this._client.Logger.LogError(InteractivityEvents.InteractivityWaitError, e, "An exception was thrown while waiting for modals.");
			return null;
		}
		finally
		{
			this._modalMatchRequests.TryRemove(request);
		}
	}

	/// <summary>
	///     Handles the waiter.
	/// </summary>
	/// <param name="client">The client.</param>
	/// <param name="args">The args.</param>
	private Task Handle(DiscordClient client, ComponentInteractionCreateEventArgs args)
	{
		foreach (var mreq in this._modalMatchRequests)
			if (!mreq.Tcs.Task.IsCompleted && mreq.CustomId == args.Interaction.Data.CustomId && mreq.IsMatch(args))
				mreq.Tcs.TrySetResult(args);

		return Task.CompletedTask;
	}
}
