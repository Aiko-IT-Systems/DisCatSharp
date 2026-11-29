using System;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.Net.Udp;
using DisCatSharp.Voice.Codec;

using Xunit;

namespace DisCatSharp.Copilot.Tests.Voice;

/// <summary>
///     Exercises the fixed-size discovery payload and the default connected UDP transport.
/// </summary>
public sealed class VoiceUdpDiscoveryTests
{
	/// <summary>
	///     Checks that only the expected discovery response can supply an endpoint.
	/// </summary>
	[Fact]
	public void DiscoveryReplyRequiresMatchingHeaderAndEndpoint()
	{
		var reply = VoiceUdpDiscovery.CreateProbe(42);
		Assert.Equal(new byte[] { 0, 1, 0, 70, 0, 0, 0, 42 }, reply[..8]);
		Assert.False(VoiceUdpDiscovery.TryParseReply(reply, 42, out _, out _));

		reply[1] = 2;
		Encoding.UTF8.GetBytes("203.0.113.9", reply.AsSpan(8));
		BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(72), 19336);
		Assert.True(VoiceUdpDiscovery.TryParseReply(reply, 42, out var address, out var port));
		Assert.Equal(IPAddress.Parse("203.0.113.9"), address);
		Assert.Equal(19336, port);
		Assert.False(VoiceUdpDiscovery.TryParseReply(reply, 43, out _, out _));
		Assert.False(VoiceUdpDiscovery.TryParseReply(reply.AsSpan(0, 73), 42, out _, out _));

		reply[3] = 71;
		Assert.False(VoiceUdpDiscovery.TryParseReply(reply, 42, out _, out _));
		reply[3] = 70;
		reply[8] = (byte)'z';
		Assert.False(VoiceUdpDiscovery.TryParseReply(reply, 42, out _, out _));
		reply[8] = (byte)'2';
		reply.AsSpan(8, 64).Fill((byte)'1');
		Assert.False(VoiceUdpDiscovery.TryParseReply(reply, 42, out _, out _));
		reply[19] = 0;
		Encoding.UTF8.GetBytes("203.0.113.9", reply.AsSpan(8));
		reply.AsSpan(72).Clear();
		Assert.False(VoiceUdpDiscovery.TryParseReply(reply, 42, out _, out _));
	}

	/// <summary>
	///     Verifies an outstanding read cancels without blocking and a later read accepts only the configured peer.
	/// </summary>
	[Fact]
	public async Task ConnectedSocketFiltersOtherPeersAndSurvivesDiscoveryTimeout()
	{
		using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
		using var unrelated = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
		using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
		var local = Assert.IsType<IPEndPoint>(server.Client.LocalEndPoint);
		var client = DcsUdpClient.CreateNew();
		client.Setup(new(local.Address.ToString(), local.Port));

		try
		{
			var probe = VoiceUdpDiscovery.CreateProbe(42);
			await client.SendAsync(probe, probe.Length);
			var received = await server.ReceiveAsync(deadline.Token);
			Assert.Equal(probe, received.Buffer);

			using var attempt = new CancellationTokenSource();
			var pending = client.ReceiveAsync(attempt.Token);
			Assert.False(pending.IsCompleted);
			await unrelated.SendAsync(new byte[] { 1 }, received.RemoteEndPoint, deadline.Token);
			attempt.CancelAfter(TimeSpan.FromMilliseconds(100));
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(deadline.Token));
			deadline.Token.ThrowIfCancellationRequested();

			await client.SendAsync(probe, probe.Length);
			var retried = await server.ReceiveAsync(deadline.Token);
			Assert.Equal(received.RemoteEndPoint, retried.RemoteEndPoint);
			await server.SendAsync(new byte[] { 2 }, received.RemoteEndPoint, deadline.Token);
			Assert.Equal(new byte[] { 2 }, await client.ReceiveAsync(deadline.Token));
		}
		finally
		{
			client.Close();
		}
	}
}
