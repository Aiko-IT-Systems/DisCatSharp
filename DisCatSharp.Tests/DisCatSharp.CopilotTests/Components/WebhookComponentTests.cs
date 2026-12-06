using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.Entities;
using DisCatSharp.Enums;
using DisCatSharp.Net;

using Newtonsoft.Json.Linq;

using Xunit;

namespace DisCatSharp.Copilot.Tests.Components;

/// <summary>Verifies the HTTP requests that carry webhook components.</summary>
public sealed class WebhookComponentTests
{
	/// <summary>Checks that a components-only webhook sends both the payload and the required opt-in.</summary>
	[Fact]
	public async Task ExecuteWebhook_SendsComponentsOnlyPayload()
	{
		await using var client = new DiscordWebhookClient();
		var handler = InstallHandler(client.ApiClient.Rest);
		var builder = CreateBuilder();

		await client.ApiClient.ExecuteWebhookAsync(42, "fixture", builder, "123");

		Assert.Equal(HttpMethod.Post, handler.Method);
		Assert.Equal("?wait=true&thread_id=123&with_components=true", handler.Query);
		AssertPayload(handler.Payload!);
	}

	/// <summary>Checks that both webhook edit encodings include the component opt-in.</summary>
	/// <param name="multipart">Whether to include a file to exercise the multipart path.</param>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task EditWebhookMessage_SendsComponentsOptIn(bool multipart)
	{
		await using var client = new DiscordWebhookClient();
		var handler = InstallHandler(client.ApiClient.Rest);
		var builder = CreateBuilder();
		using var file = new MemoryStream([1, 2, 3]);
		if (multipart)
			builder.AddFile("fixture.txt", file);

		await client.ApiClient.EditWebhookMessageAsync(42, "fixture", "99", builder, "123");

		Assert.Equal(HttpMethod.Patch, handler.Method);
		Assert.Equal("?thread_id=123&with_components=true", handler.Query);
		AssertPayload(handler.Payload!);
	}

	/// <summary>Checks that legacy webhook requests keep their explicit opt-in behavior.</summary>
	/// <param name="optIn">Whether the caller requests legacy component delivery.</param>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ExecuteWebhook_PreservesLegacyComponentsOptIn(bool optIn)
	{
		await using var client = new DiscordWebhookClient();
		var handler = InstallHandler(client.ApiClient.Rest);
		var builder = new DiscordWebhookBuilder().WithContent("Legacy");
		if (optIn)
			builder.SendWithComponents();

		await client.ApiClient.ExecuteWebhookAsync(42, "fixture", builder, null);

		Assert.Equal(optIn ? "?wait=true&with_components=true" : "?wait=true", handler.Query);
	}

	/// <summary>Creates a webhook builder containing a collapsible and no message content.</summary>
	private static DiscordWebhookBuilder CreateBuilder()
		=> new DiscordWebhookBuilder().WithV2Components().AddComponents(
			new DiscordCollapsibleComponent([new("Details", [new DiscordTextDisplayComponent("Hello")])]));

	/// <summary>Checks the V2 flag and the collapsible discriminator in the recorded payload.</summary>
	/// <param name="payload">The recorded webhook payload.</param>
	private static void AssertPayload(JObject payload)
	{
		Assert.Equal((long)MessageFlags.IsComponentsV2, (long)payload["flags"]!);
		Assert.Equal((int)ComponentType.Collapsible, (int)payload["components"]![0]!["type"]!);
		Assert.Equal("Hello", (string?)payload["components"]![0]!["items"]![0]!["components"]![0]!["content"]);
	}

	/// <summary>Replaces the webhook client's transport with a local recorder.</summary>
	/// <param name="rest">The REST client under test.</param>
	private static RecordingHandler InstallHandler(RestClient rest)
	{
		var original = rest.HttpClient;
		var handler = new RecordingHandler();
		typeof(RestClient).GetField("<HttpClient>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
			.SetValue(rest, new HttpClient(handler));
		original.Dispose();
		return handler;
	}

	/// <summary>Records the outgoing message and returns a fixed response.</summary>
	private sealed class RecordingHandler : HttpMessageHandler
	{
		/// <summary>The request method.</summary>
		public HttpMethod? Method { get; private set; }

		/// <summary>The request URI's query.</summary>
		public string? Query { get; private set; }

		/// <summary>The decoded JSON payload.</summary>
		public JObject? Payload { get; private set; }

		/// <inheritdoc />
		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			this.Method = request.Method;
			this.Query = request.RequestUri!.Query;
			var content = request.Content is MultipartContent multipart
				? multipart.SingleOrDefault(part => part.Headers.ContentDisposition?.Name?.Trim('"') == "payload_json")
				: request.Content;
			this.Payload = content is null ? null : JObject.Parse(await content.ReadAsStringAsync(cancellationToken));
			return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"id\":\"99\",\"attachments\":[]}") };
		}
	}
}
