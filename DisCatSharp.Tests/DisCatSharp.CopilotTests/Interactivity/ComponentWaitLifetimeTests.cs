using System;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.Entities;
using DisCatSharp.Enums;
using DisCatSharp.EventArgs;
using DisCatSharp.Interactivity.EventHandling;
using DisCatSharp.Interactivity.Extensions;
using DisCatSharp.Net;

using Xunit;

namespace DisCatSharp.Copilot.Tests.Interactivity;

/// <summary>Exercises component, modal, and collector lifetime without connecting to Discord.</summary>
public sealed class ComponentWaitLifetimeTests
{
	/// <summary>Successful matches release their token registrations without canceling the token.</summary>
	[Fact]
	public async Task SuccessfulMatchesReleaseCallerCancellationCallbacks()
	{
		await using var client = CreateClient();
		using var buttonWaiter = new ComponentEventWaiter(client);
		using var modalWaiter = new ModalEventWaiter(client);
		using var source = new CancellationTokenSource();
		var message = CreateButtonMessage(client);
		var button = new ComponentMatchRequest(message, _ => true, source.Token);
		var modal = new ModalMatchRequest("modal", _ => true, source.Token);
		var buttonWait = buttonWaiter.WaitForMatchAsync(button);
		var modalWait = modalWaiter.WaitForModalMatchAsync(modal);
		var buttonEvent = CreateEvent(client, InteractionType.Component, "button", message);
		var modalEvent = CreateEvent(client, InteractionType.ModalSubmit, "modal");

		await client.InternalComponentInteractionCreated.InvokeAsync(client, buttonEvent);
		await client.InternalComponentInteractionCreated.InvokeAsync(client, modalEvent);

		Assert.Same(buttonEvent, await buttonWait.WaitAsync(TimeSpan.FromSeconds(5)));
		Assert.Same(modalEvent, await modalWait.WaitAsync(TimeSpan.FromSeconds(5)));
		Assert.False(source.IsCancellationRequested);
		AssertRegistrationReleased(button);
		AssertRegistrationReleased(modal);
	}

	/// <summary>Disposing the client completes public waits even when their caller supplied no deadline.</summary>
	[Fact]
	public async Task ClientDisposalEndsIndefiniteComponentAndModalWaits()
	{
		await using var client = CreateClient();
		var interactivity = client.UseInteractivity();
		var message = CreateButtonMessage(client);
		var button = interactivity.WaitForButtonAsync(message, CancellationToken.None);
		var modal = interactivity.WaitForModalAsync("modal", CancellationToken.None);
		Assert.False(button.IsCompleted);
		Assert.False(modal.IsCompleted);

		await client.DisposeAsync();

		Assert.True((await button.WaitAsync(TimeSpan.FromSeconds(5))).TimedOut);
		Assert.True((await modal.WaitAsync(TimeSpan.FromSeconds(5))).TimedOut);
		Assert.True((await interactivity.WaitForModalAsync("modal", CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5))).TimedOut);
	}

	/// <summary>When a predicate disposes its waiter, the stale callback cannot acknowledge an interaction.</summary>
	[Fact]
	public async Task DisposedCollectorDoesNotAcknowledgeAStaleMatch()
	{
		await using var client = CreateClient();
		var rest = client.ApiClient.Rest;
		var original = rest.HttpClient;
		var transport = new CountingTransport();
		typeof(RestClient).GetField("<HttpClient>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
			.SetValue(rest, new HttpClient(transport) { BaseAddress = original.BaseAddress });
		original.Dispose();

		using var waiter = new ComponentEventWaiter(client);
		using var source = new CancellationTokenSource();
		var message = CreateButtonMessage(client);
		var predicateCalled = false;
		var request = new ComponentCollectRequest(message, _ =>
		{
			predicateCalled = true;
			waiter.Dispose();
			return true;
		}, source.Token);
		var collect = waiter.CollectMatchesAsync(request);

		await client.InternalComponentInteractionCreated.InvokeAsync(client, CreateEvent(client, InteractionType.Component, "button", message));

		Assert.True(predicateCalled);
		Assert.Empty(await collect.WaitAsync(TimeSpan.FromSeconds(5)));
		Assert.Equal(0, transport.RequestCount);
		Assert.False(source.IsCancellationRequested);
		AssertRegistrationReleased<ComponentMatchRequest>(request);
	}

	/// <summary>Checks the token still has no callback owned by a completed request.</summary>
	/// <typeparam name="T">The type that declares the token registration.</typeparam>
	/// <param name="request">The completed request.</param>
	private static void AssertRegistrationReleased<T>(T request)
	{
		var field = typeof(T).GetField("_cancellationRegistration", BindingFlags.Instance | BindingFlags.NonPublic);
		Assert.NotNull(field);
		var registration = Assert.IsType<CancellationTokenRegistration>(field.GetValue(request));
		Assert.False(registration.Unregister());
	}

	/// <summary>Creates a disconnected client with a synthetic bot user.</summary>
	private static DiscordClient CreateClient()
		=> new(new DiscordConfiguration { Token = "test-token" })
		{
			CurrentUser = new DiscordUser { Id = 42 }
		};

	/// <summary>Creates a synthetic bot-authored message containing a button.</summary>
	/// <param name="client">The owner of the message.</param>
	private static DiscordMessage CreateButtonMessage(DiscordClient client)
		=> new()
		{
			Id = 123,
			Author = client.CurrentUser,
			Discord = client,
			Components = [new DiscordActionRowComponent([new DiscordButtonComponent(ButtonStyle.Primary, "button", "Button")])]
		};

	/// <summary>Builds a Discord event using the same internal entry point as Gateway dispatch.</summary>
	/// <param name="client">The owner of the interaction.</param>
	/// <param name="type">The interaction type to deliver.</param>
	/// <param name="customId">The component or modal ID.</param>
	/// <param name="message">The attached message, when applicable.</param>
	private static ComponentInteractionCreateEventArgs CreateEvent(DiscordClient client, InteractionType type, string customId, DiscordMessage? message = null)
		=> new(client.ServiceProvider)
		{
			Message = message!,
			Interaction = new DiscordInteraction
			{
				Id = 456,
				Discord = client,
				Token = "test-interaction-token",
				Type = type,
				Data = new DiscordInteractionData { CustomId = customId, ComponentType = ComponentType.Button }
			}
		};

	/// <summary>Records unexpected interaction acknowledgments without using the network.</summary>
	private sealed class CountingTransport : HttpMessageHandler
	{
		/// <summary>The number of outgoing REST calls.</summary>
		public int RequestCount { get; private set; }

		/// <inheritdoc />
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			this.RequestCount++;
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
		}
	}
}
