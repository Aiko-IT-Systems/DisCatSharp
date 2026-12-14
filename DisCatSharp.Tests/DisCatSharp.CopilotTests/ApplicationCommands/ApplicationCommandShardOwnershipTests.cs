using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.ApplicationCommands;
using DisCatSharp.ApplicationCommands.Attributes;
using DisCatSharp.ApplicationCommands.Context;
using DisCatSharp.Entities;
using DisCatSharp.Entities.Core;
using DisCatSharp.Net;

using Xunit;

namespace DisCatSharp.Copilot.Tests.ApplicationCommands;

/// <summary>Exercises automatic global command registration against a fake REST transport.</summary>
public sealed class ApplicationCommandShardOwnershipTests
{
	/// <summary>Verifies followers bind command IDs without writes, while only shard zero publishes.</summary>
	[Fact]
	public async Task OnlyShardZeroMutatesGlobalCommands()
	{
		await using var follower = CreateClient(7);
		var followerTransport = InstallTransport(follower);
		var followerExtension = Attach(follower);
		await follower.InternalReadyEv.InvokeAsync(follower, new(null!));
		await followerExtension.QueueGatewayRegistration().WaitAsync(TimeSpan.FromSeconds(10));

		Assert.True(followerExtension.ShardStartupFinished);
		Assert.Equal(new[] { "GET" }, followerTransport.GlobalMethods);
		var binding = Assert.Single(followerExtension.RegisteredCommands.SelectMany(group => group.Value), command => command.Id == 47201);
		Assert.Equal(nameof(OwnershipProbe.Probe), binding.CommandMethod?.Name);

		await using var publisher = CreateClient(0);
		var publisherTransport = InstallTransport(publisher);
		var publisherExtension = Attach(publisher);
		await publisher.InternalReadyEv.InvokeAsync(publisher, new(null!));
		await publisherExtension.QueueGatewayRegistration().WaitAsync(TimeSpan.FromSeconds(10));

		Assert.True(publisherExtension.ShardStartupFinished);
		Assert.Contains("DELETE", publisherTransport.GlobalMethods);
		Assert.Contains(publisherTransport.GlobalMethods, method => method is "POST" or "PATCH" or "PUT");
	}

	/// <summary>Verifies that attaching another client does not replace the first client's settings.</summary>
	[Fact]
	public void SettingsBelongToTheirOwnExtension()
	{
		using var firstClient = CreateClient(0);
		using var secondClient = CreateClient(7);
		var firstServices = new MarkerServices();
		var secondServices = new MarkerServices();
		var firstConfig = new ApplicationCommandsConfiguration { AutoDefer = true, EnableLocalization = true, ServiceProvider = firstServices };
		var first = firstClient.UseApplicationCommands(firstConfig);
		var second = secondClient.UseApplicationCommands(new() { ServiceProvider = secondServices });
		firstConfig.AutoDefer = false;

		Assert.True(first.Configuration.AutoDefer);
		Assert.True(first.Configuration.EnableLocalization);
		Assert.False(second.Configuration.AutoDefer);
		Assert.Same(firstServices, first.Services);
		Assert.Same(secondServices, second.Services);
	}

	/// <summary>A service provider with no registrations, used as an identity marker.</summary>
	private sealed class MarkerServices : IServiceProvider
	{
		/// <summary>Returns no registered service.</summary>
		/// <param name="serviceType">The requested service type.</param>
		public object? GetService(Type serviceType) => null;
	}

	/// <summary>Verifies that local shards share state only within their own wrapper.</summary>
	[Fact]
	public async Task CommandStateBelongsToOneShardedClient()
	{
		await using var first = CreateShardedClient();
		await using var second = CreateShardedClient();
		var configured = first.ShardClients[0].UseApplicationCommands();
		var firstExtensions = await first.UseApplicationCommandsAsync();
		Assert.Same(configured, firstExtensions[0]);
		var secondExtensions = await second.UseApplicationCommandsAsync();

		Assert.Same(firstExtensions[0].State, firstExtensions[1].State);
		Assert.Same(secondExtensions[0].State, secondExtensions[1].State);
		Assert.NotSame(firstExtensions[0].State, secondExtensions[0].State);
		Assert.Equal(2, firstExtensions[0].State.LocalShardCount);
		Assert.True(firstExtensions[0].State.HandledInteractions.TryAdd(73, 0));
		Assert.False(firstExtensions[1].State.HandledInteractions.TryAdd(73, 0));
		Assert.True(secondExtensions[1].State.HandledInteractions.TryAdd(73, 0));
	}

	/// <summary>Verifies client disposal detaches command registration before another READY can queue it.</summary>
	[Fact]
	public async Task DisposingClientDetachesCommandRegistration()
	{
		var client = CreateClient(0);
		var transport = InstallTransport(client);
		var extension = Attach(client);
		await client.DisposeAsync();

		await client.InternalReadyEv.InvokeAsync(client, new(null!));
		Assert.Same(Task.CompletedTask, extension.QueueGatewayRegistration());
		Assert.Empty(transport.GlobalMethods);
	}

	/// <summary>Prepares the existing dense two-shard layout without network discovery.</summary>
	private static DiscordShardedClient CreateShardedClient()
	{
		var client = new DiscordShardedClient(new DiscordConfiguration
		{
			Token = "test-token",
			Gateway = new() { ShardCount = 2 }
		});
		client.InitializeShards(new GatewayInfo { ShardCount = 8 });
		return client;
	}

	/// <summary>Creates a client with the supplied shard identity.</summary>
	/// <param name="id">The global shard ID.</param>
	/// <param name="count">The configured shard count.</param>
	private static DiscordClient CreateClient(int id, int count = 8)
		=> new(new DiscordConfiguration { Token = "test-token", Gateway = new() { ShardId = id, ShardCount = count } })
		{
			CurrentApplication = new DiscordApplication { Id = 47200 }
		};

	/// <summary>Attaches the same discovered global module on each shard.</summary>
	/// <param name="client">The shard receiving the extension.</param>
	private static ApplicationCommandsExtension Attach(DiscordClient client)
	{
		var extension = client.UseApplicationCommands(new() { EnableDefaultHelp = false });
		extension.RegisterGlobalCommands<OwnershipProbe>();
		return extension;
	}

	/// <summary>Replaces the HTTP transport before any registration can reach Discord.</summary>
	/// <param name="client">The client whose transport to replace.</param>
	private static RegistrationTransport InstallTransport(DiscordClient client)
	{
		var rest = client.ApiClient.Rest;
		var original = rest.HttpClient;
		var handler = new RegistrationTransport();
		var replacement = new HttpClient(handler);
		foreach (var header in original.DefaultRequestHeaders)
			replacement.DefaultRequestHeaders.TryAddWithoutValidation(header.Key, header.Value);

		typeof(RestClient).GetField("<HttpClient>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(rest, replacement);
		original.Dispose();
		return handler;
	}

	/// <summary>A locally discoverable command shared by all workers.</summary>
	public sealed class OwnershipProbe : ApplicationCommandsModule
	{
		/// <summary>Provides a local handler for the remote command ID.</summary>
		/// <param name="context">The interaction context.</param>
		[SlashCommand("owner-probe", "New definition")]
		public Task Probe(InteractionContext context) => Task.CompletedTask;
	}

	/// <summary>Serves an existing command with a stale description and a stale extra command.</summary>
	private sealed class RegistrationTransport : HttpMessageHandler
	{
		/// <summary>The request methods that reached the global command endpoint.</summary>
		public List<string> GlobalMethods { get; } = [];

		/// <summary>Returns a synthetic response and records writes and reads separately.</summary>
		/// <param name="request">The captured request.</param>
		/// <param name="cancellationToken">The request cancellation token.</param>
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			if (!request.RequestUri!.AbsolutePath.StartsWith("/api/v10/applications/47200/commands", StringComparison.Ordinal))
				throw new InvalidOperationException($"Unexpected request: {request.Method} {request.RequestUri}");

			var method = request.Method.Method;
			this.GlobalMethods.Add(method);
			const string current = """{"id":"47201","application_id":"47200","name":"owner-probe","description":"New definition","type":1}""";
			var json = method switch
			{
				"GET" => """[{"id":"47201","application_id":"47200","name":"owner-probe","description":"Old definition","type":1},{"id":"47202","application_id":"47200","name":"outdated","description":"Old","type":1}]""",
				"PUT" => $"[{current}]",
				"DELETE" => "",
				_ => current
			};
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
		}
	}
}
