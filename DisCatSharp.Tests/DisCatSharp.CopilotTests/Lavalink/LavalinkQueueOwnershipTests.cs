using DisCatSharp.Entities;
using DisCatSharp.Lavalink;
using DisCatSharp.Lavalink.Entities;

using Xunit;

namespace DisCatSharp.Copilot.Tests.Lavalink;

/// <summary>Verifies built-in queue ownership without connecting to Discord or Lavalink.</summary>
public sealed class LavalinkQueueOwnershipTests
{
	/// <summary>Clients in the same guild do not see or clear one another's tracks.</summary>
	[Fact]
	public void ClientsOwnIndependentQueuesForTheSameGuild()
	{
		using var firstClient = CreateClient();
		using var secondClient = CreateClient();
		var first = CreatePlayer(CreateSession(firstClient, firstClient.UseLavalink(), 2333));
		var second = CreatePlayer(CreateSession(secondClient, secondClient.UseLavalink(), 2333));
		var firstTrack = new LavalinkTrack();
		var secondTrack = new LavalinkTrack();

		first.AddToQueue(firstTrack);
		Assert.Empty(second.Queue);
		second.AddToQueue(secondTrack);

		Assert.Same(firstTrack, Assert.Single(first.Queue));
		Assert.Same(secondTrack, Assert.Single(second.Queue));
		first.ClearQueue();
		Assert.Empty(first.Queue);
		Assert.Same(secondTrack, Assert.Single(second.Queue));
	}

	/// <summary>Player or node-session replacement on the same client preserves the guild queue.</summary>
	[Fact]
	public void ReplacingAPlayerOrSessionKeepsTheOwningClientsQueue()
	{
		using var client = CreateClient();
		var extension = client.UseLavalink();
		var originalSession = CreateSession(client, extension, 2333);
		var track = new LavalinkTrack();
		CreatePlayer(originalSession).AddToQueue(track);

		Assert.Same(track, Assert.Single(CreatePlayer(originalSession).Queue));
		Assert.Same(track, Assert.Single(CreatePlayer(CreateSession(client, extension, 2333)).Queue));
		Assert.Same(track, Assert.Single(CreatePlayer(CreateSession(client, extension, 2334)).Queue));
	}

	/// <summary>Creates a client with fixture identity and no live connection.</summary>
	private static DiscordClient CreateClient()
		=> new(new DiscordConfiguration { Token = "test-fixture" })
		{
			CurrentUser = new DiscordUser { Id = 72 }
		};

	/// <summary>Constructs a node session without starting its transport.</summary>
	/// <param name="client">The owning Discord client.</param>
	/// <param name="extension">The owning client's extension.</param>
	/// <param name="port">The fixture endpoint port.</param>
	private static LavalinkSession CreateSession(DiscordClient client, LavalinkExtension extension, int port)
		=> new(client, extension, new() { SocketEndpoint = new("127.0.0.1", port), EnableBuiltInQueueSystem = true });

	/// <summary>Creates a player for the same fixture guild in every session.</summary>
	/// <param name="session">The player's node session.</param>
	private static LavalinkGuildPlayer CreatePlayer(LavalinkSession session)
		=> new(session, 731, new LavalinkPlayer());
}
