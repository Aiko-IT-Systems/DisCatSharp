using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace DisCatSharp.Net.Udp;

/// <summary>
///     Connects a UDP socket to the configured endpoint so only datagrams from that peer are received.
/// </summary>
internal class DcsUdpClient : BaseUdpClient
{
	/// <summary>
	///     Serializes socket replacement and closure.
	/// </summary>
	private readonly Lock _sync = new();

	/// <summary>
	///     The currently configured socket, captured independently by each operation.
	/// </summary>
	private UdpClient? _client;

	/// <inheritdoc/>
	public override void Setup(ConnectionEndpoint endpoint)
	{
		lock (this._sync)
		{
			var client = IPAddress.TryParse(endpoint.Hostname, out var address)
				? new UdpClient(address.AddressFamily)
				: new UdpClient();
			try
			{
				client.Connect(endpoint.Hostname, endpoint.Port);
			}
			catch
			{
				client.Dispose();
				throw;
			}

			Interlocked.Exchange(ref this._client, client)?.Dispose();
		}
	}

	/// <inheritdoc/>
	public override Task SendAsync(byte[] data, int dataLength)
		=> (Volatile.Read(ref this._client) ?? throw new InvalidOperationException("UDP client is not configured. Call Setup() first."))
			.SendAsync(data, dataLength);

	/// <inheritdoc/>
	public override async Task<byte[]> ReceiveAsync(CancellationToken cancellationToken = default)
	{
		var client = Volatile.Read(ref this._client) ?? throw new InvalidOperationException("UDP client is not configured. Call Setup() first.");
		var datagram = await client.ReceiveAsync(cancellationToken).ConfigureAwait(false);
		return datagram.Buffer;
	}

	/// <inheritdoc/>
	public override void Close()
	{
		lock (this._sync)
			Interlocked.Exchange(ref this._client, null)?.Dispose();
	}

	/// <summary>
	///     Creates a default UDP transport for a voice connection.
	/// </summary>
	/// <returns>A new, unconfigured UDP client.</returns>
	public static BaseUdpClient CreateNew()
		=> new DcsUdpClient();
}
