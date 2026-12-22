using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.Net.WebSocket;

using Xunit;

namespace DisCatSharp.CopilotTests.Gateway;

/// <summary>
///     Verifies local routing without contacting Discord or replacing the client's HTTP transport.
/// </summary>
public sealed class MockEndpointsTests
{
	/// <summary>
	///     The default Discord origin remains in effect outside mock mode.
	/// </summary>
	[Fact]
	public void UnsetMockEndpointsPreservesDiscordApi()
		=> Assert.Equal("https://discord.com/api/v10", global::DisCatSharp.Utilities.GetApiBaseUri(new DiscordConfiguration()));

	/// <summary>
	///     Rejects invalid REST endpoints before the client creates its transports.
	/// </summary>
	[Theory]
	[InlineData("https://discord.com/api/v10")]
	[InlineData("http://127.0.0.1:8080/api?unexpected=1")]
	[InlineData("ws://127.0.0.1:8080")]
	[InlineData("relative")]
	public void InvalidRestEndpointFailsBeforeConstruction(string url)
	{
		var config = new DiscordConfiguration { MockEndpoints = new() { RestBaseUri = new(url, UriKind.RelativeOrAbsolute) } };
		Assert.Throws<ArgumentException>(() => new DiscordClient(config));
	}

	/// <summary>
	///     Discovery and READY use only local addresses unless a local override pins both endpoints.
	/// </summary>
	[Fact]
	public void GatewayResolutionRejectsPublicUrlsOrPinsAnExplicitOverride()
	{
		var rest = new Uri("http://127.0.0.1:8080");
		var discovered = new MockEndpointsConfiguration { RestBaseUri = rest };
		Assert.Equal(new Uri("ws://localhost:8081/resume"), discovered.ResolveGatewayUri("ws://localhost:8081/resume"));
		Assert.Throws<InvalidOperationException>(() => discovered.ResolveGatewayUri("wss://gateway.discord.gg"));
		Assert.Throws<InvalidOperationException>(() => discovered.ResolveGatewayUri(null));

		var pinned = new MockEndpointsConfiguration { RestBaseUri = rest, GatewayUri = new("ws://[::1]:8081/gateway") };
		Assert.Equal(pinned.GatewayUri, pinned.ResolveGatewayUri("wss://gateway.discord.gg"));
		Assert.Equal(pinned.GatewayUri, pinned.ResolveGatewayUri(null));
		Assert.Throws<ArgumentException>(() => new MockEndpointsConfiguration
		{
			RestBaseUri = rest,
			GatewayUri = new("wss://gateway.discord.gg")
		}.Validate());
	}

	/// <summary>
	///     The native mock transport does not follow a WebSocket handshake redirect.
	/// </summary>
	[Fact]
	public async Task GatewayHandshakeDoesNotFollowRedirects()
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
		using var listener = new TcpListener(IPAddress.Loopback, 0);
		using var target = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		target.Start();

		var uri = new Uri($"ws://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/gateway");
		using var transport = (WebSocketClient)WebSocketClient.CreateNew(null!, new DiscordConfiguration().ServiceProvider);
		var connect = transport.ConnectAsync(uri, timeout.Token, mock: true);

		using var socket = await listener.AcceptTcpClientAsync(timeout.Token);
		await using var stream = socket.GetStream();
		using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
		Assert.Equal("GET /gateway HTTP/1.1", await reader.ReadLineAsync(timeout.Token));
		while (await reader.ReadLineAsync(timeout.Token) is { Length: > 0 })
		{ }

		var response = Encoding.ASCII.GetBytes($"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{((IPEndPoint)target.LocalEndpoint).Port}/other\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
		await stream.WriteAsync(response, timeout.Token);
		await Assert.ThrowsAsync<WebSocketException>(() => connect);
		Assert.False(target.Pending());
	}

	/// <summary>
	///     The normal channel REST call preserves the mock prefix while replacing the supplied token.
	/// </summary>
	[Fact]
	public async Task ChannelFetchUsesLocalTransportAndSyntheticCredentials()
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
		using var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		var config = new DiscordConfiguration
		{
			Token = "not-for-mocks",
			MockEndpoints = new() { RestBaseUri = new($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/api/v10/") }
		};
		await using var client = new DiscordClient(new DiscordConfiguration(config));

		var fetch = client.GetChannelAsync(1000, true, cancellationToken: timeout.Token);
		using var socket = await listener.AcceptTcpClientAsync(timeout.Token);
		await using var stream = socket.GetStream();
		using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
		var requestLine = await reader.ReadLineAsync(timeout.Token);
		string? authorization = null;
		while (await reader.ReadLineAsync(timeout.Token) is { Length: > 0 } header)
			if (header.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase))
				authorization = header;

		const string body = """{"id":"1000","type":1}""";
		var response = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}");
		await stream.WriteAsync(response, timeout.Token);

		Assert.Equal(1000UL, (await fetch.WaitAsync(timeout.Token)).Id);
		Assert.Equal("GET /api/v10/channels/1000 HTTP/1.1", requestLine);
		Assert.Equal("Authorization: Bot token", authorization);
		Assert.Equal("not-for-mocks", config.Token);
	}
}
