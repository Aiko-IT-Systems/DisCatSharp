using System;
using System.Net;

namespace DisCatSharp;

/// <summary>
///     Routes a Discord client to loopback services for benchmarks and integration tests.
///     The client uses a synthetic token and leaves its normal REST and Gateway processing enabled.
/// </summary>
public sealed class MockEndpointsConfiguration
{
	/// <summary>
	///     Gets the absolute loopback HTTP(S) base URI, including any API path prefix the mock expects.
	///     Use the server root if the mock exposes unversioned routes.
	/// </summary>
	public required Uri RestBaseUri { get; init; }

	/// <summary>
	///     Gets the optional loopback WS(S) endpoint to use for both initial connections and resumes.
	///     When absent, the mock must return loopback Gateway and resume URLs.
	/// </summary>
	public Uri? GatewayUri { get; init; }

	/// <summary>
	///     Rejects invalid endpoints before the client creates a transport.
	/// </summary>
	internal void Validate()
	{
		if (!IsLocal(this.RestBaseUri, gateway: false) || this.RestBaseUri.Query.Length is not 0)
			throw new ArgumentException("Mock REST requires an absolute loopback HTTP(S) base URI without a query.", nameof(this.RestBaseUri));

		if (this.GatewayUri is not null && !IsLocal(this.GatewayUri, gateway: true))
			throw new ArgumentException("Mock Gateway requires an absolute loopback WS(S) URI.", nameof(this.GatewayUri));
	}

	/// <summary>
	///     Resolves initial and resumed Gateway endpoints without accepting a public destination from a mock.
	/// </summary>
	/// <param name="reportedUrl">Gateway URL supplied by discovery or READY.</param>
	/// <returns>The loopback WebSocket endpoint.</returns>
	internal Uri ResolveGatewayUri(string? reportedUrl)
	{
		if (this.GatewayUri is { } configured)
			return configured;

		if (!Uri.TryCreate(reportedUrl, UriKind.Absolute, out var discovered) || !IsLocal(discovered, gateway: true))
			throw new InvalidOperationException("The mock returned a missing or non-loopback Gateway URI.");

		return discovered;
	}

	/// <summary>
	///     Restricts configured and discovered destinations to loopback with the expected transport scheme.
	/// </summary>
	/// <param name="uri">Destination to validate.</param>
	/// <param name="gateway">Whether to require a WebSocket scheme.</param>
	/// <returns>Whether the URI is valid for this mock transport.</returns>
	private static bool IsLocal(Uri? uri, bool gateway)
		=> uri is { IsAbsoluteUri: true, UserInfo.Length: 0, Fragment.Length: 0 }
			&& (uri.IdnHost == "localhost" || (IPAddress.TryParse(uri.IdnHost, out var address) && IPAddress.IsLoopback(address)))
			&& (gateway ? uri.Scheme is "ws" or "wss" : uri.Scheme is "http" or "https");
}
