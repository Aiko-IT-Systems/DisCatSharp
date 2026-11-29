using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace DisCatSharp.Net;

/// <summary>
///     Represents a request sent over HTTP.
/// </summary>
public abstract class BaseRestRequest
{
	/// <summary>
	///     Creates a new <see cref="BaseRestRequest" /> with specified parameters.
	/// </summary>
	/// <param name="client"><see cref="DiscordClient" /> from which this request originated.</param>
	/// <param name="bucket">Rate limit bucket to place this request in.</param>
	/// <param name="url">Uri to which this request is going to be sent to.</param>
	/// <param name="method">Method to use for this request,</param>
	/// <param name="route">The generic route the request url will use.</param>
	/// <param name="headers">Additional headers for this request.</param>
	/// <param name="ratelimitWaitOverride">Override for ratelimit bucket wait time.</param>
	/// <param name="cancellationToken">Optional cancellation token for caller-initiated cancellation.</param>
	internal BaseRestRequest(BaseDiscordClient client, RateLimitBucket bucket, Uri url, RestRequestMethod method, string route, IReadOnlyDictionary<string, string>? headers = null, double? ratelimitWaitOverride = null, CancellationToken cancellationToken = default)
	{
		this.Discord = client;
		this.RateLimitBucket = bucket;
		this.RequestTaskSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
		this.CancellationTokenSource = cancellationToken.CanBeCanceled
			? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
			: new CancellationTokenSource();
		this.Url = url;
		this.Method = method;
		this.Route = route;
		this.RateLimitWaitOverride = ratelimitWaitOverride;
		this.EnqueuedAt = DateTimeOffset.UtcNow;

		if (headers is null)
			return;

		headers = headers.Select(x => new KeyValuePair<string, string>(x.Key, Uri.EscapeDataString(x.Value)))
			.ToDictionary(x => x.Key, x => x.Value);
		this.Headers = headers;
	}

	/// <summary>
	///     Creates a new <see cref="BaseRestRequest" /> with specified parameters.
	/// </summary>
	/// <param name="client"><see cref="DiscordOAuth2Client" /> from which this request originated.</param>
	/// <param name="bucket">Rate limit bucket to place this request in.</param>
	/// <param name="url">Uri to which this request is going to be sent to.</param>
	/// <param name="method">Method to use for this request,</param>
	/// <param name="route">The generic route the request url will use.</param>
	/// <param name="headers">Additional headers for this request.</param>
	/// <param name="ratelimitWaitOverride">Override for ratelimit bucket wait time.</param>
	/// <param name="cancellationToken">Optional cancellation token for caller-initiated cancellation.</param>
	internal BaseRestRequest(DiscordOAuth2Client client, RateLimitBucket bucket, Uri url, RestRequestMethod method, string route, IReadOnlyDictionary<string, string>? headers = null, double? ratelimitWaitOverride = null, CancellationToken cancellationToken = default)
	{
		this.OAuth2Client = client;
		this.RateLimitBucket = bucket;
		this.RequestTaskSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
		this.CancellationTokenSource = cancellationToken.CanBeCanceled
			? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
			: new CancellationTokenSource();
		this.Url = url;
		this.Method = method;
		this.Route = route;
		this.RateLimitWaitOverride = ratelimitWaitOverride;
		this.EnqueuedAt = DateTimeOffset.UtcNow;

		if (headers is null)
			return;

		headers = headers.Select(x => new KeyValuePair<string, string>(x.Key, Uri.EscapeDataString(x.Value)))
			.ToDictionary(x => x.Key, x => x.Value);
		this.Headers = headers;
	}

	/// <summary>
	///     Gets the discord client.
	/// </summary>
	protected internal BaseDiscordClient? Discord { get; }

	/// <summary>
	///     Gets the oauth2 client.
	/// </summary>
	protected internal DiscordOAuth2Client? OAuth2Client { get; }

	/// <summary>
	///     Gets the request task source.
	/// </summary>
	protected internal TaskCompletionSource<RestResponse> RequestTaskSource { get; }

	/// <summary>
	///     Gets the url to which this request is going to be made.
	/// </summary>
	public Uri Url { get; }

	/// <summary>
	///     Gets the HTTP method used for this request.
	/// </summary>
	public RestRequestMethod Method { get; }

	/// <summary>
	///     Gets the generic path (no parameters) for this request.
	/// </summary>
	public string Route { get; }

	/// <summary>
	///     Gets the headers sent with this request.
	/// </summary>
	public IReadOnlyDictionary<string, string>? Headers { get; } = null;

	/// <summary>
	///     Gets the override for the rate limit bucket wait time.
	/// </summary>
	public double? RateLimitWaitOverride { get; }

	/// <summary>
	///     Gets the rate limit bucket this request is in.
	/// </summary>
	internal RateLimitBucket RateLimitBucket { get; }

	/// <summary>
	///     Gets when this request was enqueued into the bucket worker.
	/// </summary>
	internal DateTimeOffset EnqueuedAt { get; }

	/// <summary>
	///     Gets the cancellation token source for caller-initiated cancellation.
	///     When cancelled before execution starts, the request is failed without being sent.
	/// </summary>
	internal CancellationTokenSource CancellationTokenSource { get; }

	/// <summary>
	///     Asynchronously waits for this request to complete.
	/// </summary>
	/// <returns>HTTP response to this request.</returns>
	public Task<RestResponse> WaitForCompletionAsync()
		=> this.RequestTaskSource.Task;

	/// <summary>
	///     Sets as completed.
	/// </summary>
	/// <param name="response">The response to set.</param>
	protected internal void SetCompleted(RestResponse response)
		=> this.RequestTaskSource.SetResult(response);

	/// <summary>
	///     Sets as faulted.
	/// </summary>
	/// <param name="ex">The exception to set.</param>
	protected internal void SetFaulted(Exception ex)
		=> this.RequestTaskSource.SetException(ex);

	/// <summary>
	///     Tries to set as faulted.
	/// </summary>
	/// <param name="ex">The exception to set.</param>
	protected internal bool TrySetFaulted(Exception ex)
		=> this.RequestTaskSource.TrySetException(ex);

	/// <summary>
	///     Tries to set as completed. Used during fault recovery to safely complete
	///     requests that were queued but never sent.
	/// </summary>
	/// <param name="response">The response to set.</param>
	/// <returns><c>true</c> if the result was set; <c>false</c> if already completed/faulted.</returns>
	protected internal bool TrySetCompleted(RestResponse response)
		=> this.RequestTaskSource.TrySetResult(response);
}
