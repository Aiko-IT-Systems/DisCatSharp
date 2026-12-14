using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ConcurrentCollections;

using DisCatSharp.Enums;
using DisCatSharp.EventArgs;

using Microsoft.Extensions.Logging;

namespace DisCatSharp.Interactivity.EventHandling;

/// <summary>
///     A component-based version of <see cref="EventWaiter{T}" />
/// </summary>
internal class ComponentEventWaiter : IDisposable
{
	private readonly DiscordClient _client;
	private readonly ConcurrentHashSet<ComponentCollectRequest> _collectRequests = [];
	private readonly ConcurrentHashSet<ComponentMatchRequest> _matchRequests = [];

	/// <summary>Serializes wait registration with disposal so no request can be stranded on shutdown.</summary>
	private readonly Lock _requestsLock = new();

	/// <summary>Indicates that this waiter no longer accepts requests. Protected by <see cref="_requestsLock" />.</summary>
	private bool _disposed;

	/// <summary>
	///     Initializes a new instance of the <see cref="ComponentEventWaiter" /> class.
	/// </summary>
	/// <param name="client">The client.</param>
	public ComponentEventWaiter(DiscordClient client)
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

			foreach (var request in this._matchRequests)
				request.Tcs.TrySetResult(null);
			foreach (var request in this._collectRequests)
				request.Tcs.TrySetResult(null);

			this._matchRequests.Clear();
			this._collectRequests.Clear();
		}

		this._client.InternalComponentInteractionCreated.Unregister(this.Handle);
	}

	/// <summary>
	///     Waits for a specified <see cref="ComponentMatchRequest" />'s predicate to be fulfilled.
	/// </summary>
	/// <param name="request">The request to wait for.</param>
	/// <returns>The returned args, or null if it timed out.</returns>
	public async Task<ComponentInteractionCreateEventArgs?> WaitForMatchAsync(ComponentMatchRequest request)
	{
		using var requestLifetime = request;
		lock (this._requestsLock)
		{
			if (this._disposed)
				return null;

			this._matchRequests.Add(request);
		}

		try
		{
			return await request.Tcs.Task.ConfigureAwait(false);
		}
		catch (Exception e)
		{
			this._client.DiagnosticsSink.CaptureException("DisCatSharp.Interactivity", e);
			this._client.Logger.LogError(InteractivityEvents.InteractivityWaitError, e, "An exception was thrown while waiting for components.");
			return null;
		}
		finally
		{
			this._matchRequests.TryRemove(request);
		}
	}

	/// <summary>
	///     Collects reactions and returns the result when the <see cref="ComponentMatchRequest" />'s cancellation token is
	///     canceled.
	/// </summary>
	/// <param name="request">The request to wait on.</param>
	/// <returns>The result from request's predicate over the period of time leading up to the token's cancellation.</returns>
	public async Task<IReadOnlyList<ComponentInteractionCreateEventArgs>> CollectMatchesAsync(ComponentCollectRequest request)
	{
		using var requestLifetime = request;
		lock (this._requestsLock)
		{
			if (this._disposed)
				return [];

			this._collectRequests.Add(request);
		}

		try
		{
			await request.Tcs.Task.ConfigureAwait(false);
		}
		catch (Exception e)
		{
			this._client.DiagnosticsSink.CaptureException("DisCatSharp.Interactivity", e);
			this._client.Logger.LogError(InteractivityEvents.InteractivityCollectorError, e, "There was an error while collecting component event args.");
		}
		finally
		{
			this._collectRequests.TryRemove(request);
		}

		return [.. request.Collected];
	}

	/// <summary>
	///     Handles the waiter.
	/// </summary>
	/// <param name="client">The client.</param>
	/// <param name="args">The args.</param>
	private async Task Handle(DiscordClient client, ComponentInteractionCreateEventArgs args)
	{
		foreach (var mreq in this._matchRequests)
			if (!mreq.Tcs.Task.IsCompleted && mreq.Message == args.Message && mreq.IsMatch(args))
				mreq.Tcs.TrySetResult(args);

		foreach (var creq in this._collectRequests)
		{
			if (creq.Tcs.Task.IsCompleted || creq.Message != args.Message || !creq.IsMatch(args))
				continue;

			// The caller's predicate can outlive cancellation or dispose the waiter itself.
			if (creq.Tcs.Task.IsCompleted)
				continue;

			await args.Interaction.CreateResponseAsync(InteractionResponseType.DeferredMessageUpdate).ConfigureAwait(false);
			if (!creq.Tcs.Task.IsCompleted)
				creq.Collected.Add(args);
		}
	}
}
