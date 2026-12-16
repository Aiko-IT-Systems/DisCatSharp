using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.Entities;
using DisCatSharp.Entities.OAuth2;
using DisCatSharp.Enums;
using DisCatSharp.Net;
using DisCatSharp.Net.Serialization;

using Newtonsoft.Json.Linq;

using Xunit;

namespace DisCatSharp.Copilot.Tests.Clients;

/// <summary>Verifies lobby request models and authorization boundaries without calling Discord.</summary>
public sealed class DiscordLobbyClientTests
{
	/// <summary>Checks forum and media starting messages send multipart files and the Components V2 flag.</summary>
	[Fact]
	public async Task ForumPostRequest_IncludesSpoilerFileAndComponentsV2Flag()
	{
		using var client = new DiscordClient(new DiscordConfiguration { Token = "test-token" });
		var handler = new RecordingHandler("{\"id\":\"99\",\"type\":11,\"name\":\"post\"}");
		InstallHandler(client.ApiClient.Rest, handler);
		using var stream = new MemoryStream([1, 2, 3]);
		var builder = new DiscordMessageBuilder().WithV2Components().AddSpoilerFile("image.png", stream);
		await client.ApiClient.CreateThreadAsync(42, null, "post", null, null, null, builder: builder, isForum: true);
		Assert.Equal("/api/v10/channels/42/threads", handler.Path);
		Assert.Contains("payload_json", handler.Body);
		Assert.Contains("is_spoiler", handler.Body);
		Assert.Contains("32768", handler.Body);
		Assert.Contains("files[0]", handler.Body);
	}
	/// <summary>Checks bot guild listing authenticates as a bot and preserves query pagination and shard.</summary>
	[Fact]
	public async Task BotGuildList_UsesBotAuthorizationAndQuery()
	{
		using var client = new DiscordClient(new DiscordConfiguration { Token = "test-token" });
		var handler = new RecordingHandler("[{\"id\":\"12\",\"name\":\"Partial guild\",\"features\":[]}]");
		InstallHandler(client.ApiClient.Rest, handler);
		var guild = Assert.Single(await client.GetCurrentUserGuildsAsync(shard: 3, limit: 25, after: 11));
		Assert.Equal(12UL, guild.Id);
		Assert.Equal("Bot", handler.Scheme);
		Assert.Equal("/api/v10/users/@me/guilds?limit=25&after=11&shard=3", handler.Path);
	}
	/// <summary>Checks invite target user IDs use the JSON payload when no CSV stream is supplied.</summary>
	[Fact]
	public async Task ChannelInvite_WithTargetUserIdsAndNoCsv_UsesJsonPayload()
	{
		using var client = new DiscordClient(new DiscordConfiguration { Token = "test-token" });
		var handler = new RecordingHandler("{\"code\":\"invite-code\"}");
		InstallHandler(client.ApiClient.Rest, handler);

		await client.ApiClient.CreateChannelInviteAsync(42, 0, 0, null, null, null, false, true, null, targetUserIds: [123]);

		Assert.Equal("/api/v10/channels/42/invites", handler.Path);
		Assert.Equal(123UL, (ulong)JObject.Parse(handler.Body!)["target_user_ids"]![0]!);
	}
	/// <summary>Checks the bulk request retains primary-entry-point descriptions and handlers.</summary>
	[Fact]
	public async Task BulkCommandRequest_PreservesEntryPointDescription()
	{
		using var client = new DiscordClient(new DiscordConfiguration { Token = "test-token" });
		var handler = new RecordingHandler("[]");
		InstallHandler(client.ApiClient.Rest, handler);
		var command = new DiscordApplicationCommand("launch", "Open the activity", type: ApplicationCommandType.PrimaryEntryPoint, handlerType: ApplicationCommandHandlerType.AppHandler);
		await client.ApiClient.BulkOverwriteGlobalApplicationCommandsAsync(123, [command]);
		var payload = JArray.Parse(handler.Body!);
		Assert.Equal("Open the activity", (string?)payload[0]["description"]);
		Assert.NotNull(payload[0]["handler"]);
	}
	/// <summary>Verifies that bot lobby routes use the bot token and resolve their route parameters.</summary>
	[Fact]
	public async Task BotRequest_UsesBotAuthorizationAndLobbyRoute()
	{
		using var client = new DiscordClient(new DiscordConfiguration { Token = "test-token" });
		var handler = new RecordingHandler("{\"id\":\"12\",\"application_id\":\"34\",\"members\":[]}");
		InstallHandler(client.ApiClient.Rest, handler);
		var lobby = await new DiscordSocialSdkClient(client).GetLobbyAsync(12);
		Assert.Equal(12UL, lobby.Id);
		Assert.Equal("/api/v10/lobbies/12", handler.Path);
		Assert.Equal("Bot", handler.Scheme);
	}

	/// <summary>Verifies that bearer lobby routes use the user token and preserve the message limit.</summary>
	[Fact]
	public async Task OAuthRequest_UsesBearerAuthorizationAndLimit()
	{
		using var client = new DiscordOAuth2Client(123, "test", "https://example.org/callback");
		var handler = new RecordingHandler("[]");
		InstallHandler(client.ApiClient.Rest, handler);
		var token = new DiscordAccessToken("user-token", "Bearer", 3600, "refresh", "sdk.social_layer");
		Assert.Empty(await new DiscordSocialSdkClient(client, token).GetLobbyMessagesAsync(12, 17));
		Assert.Equal("/api/v10/lobbies/12/messages?limit=17", handler.Path);
		Assert.Equal("Bearer", handler.Scheme);
		Assert.Equal("user-token", handler.Token);
	}

	/// <summary>Checks the App Channel eligibility route, optional permission context, and partial response models.</summary>
	[Theory]
	[InlineData(false, "/api/v10/guilds/42/embedded-applications?surface=1")]
	[InlineData(true, "/api/v10/guilds/42/embedded-applications?surface=1&channel_id=21")]
	public async Task GuildEmbeddedApplications_RequestsAppChannelEligibility(bool withChannel, string expectedPath)
	{
		using var client = new DiscordClient(new DiscordConfiguration { Token = "test-token" });
		var handler = new RecordingHandler("""
			{"items":[
				{"application":{"id":"11","name":"One","description":"Example","summary":"Summary","icon":"icon-hash","cover_image":"cover-hash","flags":2,"flags_new":"9007199254740994","type":1,"primary_sku_id":"13","is_discoverable":false,"is_monetized":true,"is_verified":true,"content_classification":{"developer_age_restricted":false},"connection_entrypoint_url":"https://example.org/connect","deeplink_uri":"example://open","bot":{"id":"12","username":"examplebot"}},"status":{"supported":true}},
				{"application":{"id":"22","name":"Two","bot":null,"icon":null,"type":null,"flags":2,"flags_new":"unknown"},"status":{"supported":false,"reason":1}},
				{"application":{"id":"33","name":"Three"},"status":{"supported":false,"reason":2}},
				{"application":{"id":"44","name":"Four"},"status":{"supported":false,"reason":9}}
			]}
			""");
		InstallHandler(client.ApiClient.Rest, handler);

		var items = withChannel
			? await new DiscordGuild { Id = 42, Discord = client }.GetEmbeddedApplicationsAsync(channelId: 21)
			: await client.GetGuildEmbeddedApplicationsAsync(42);

		Assert.Equal(expectedPath, handler.Path);
		Assert.Equal("Bot", handler.Scheme);
		Assert.Collection(items,
			item =>
			{
				Assert.Equal(11UL, item.Application.Id);
				Assert.Equal("One", item.Application.Name);
				Assert.Equal("Example", item.Application.Description);
				Assert.Equal("Summary", item.Application.Summary);
				Assert.Equal("icon-hash", item.Application.IconHash);
				Assert.Equal("cover-hash", item.Application.CoverImageHash);
				Assert.Equal((ApplicationFlags)9007199254740994L, item.Application.Flags);
				Assert.Equal("9007199254740994", item.Application.RawFlagsNew);
				Assert.True(item.Application.UsesNewFlags);
				Assert.Equal(1, item.Application.Type);
				Assert.Equal(13UL, item.Application.PrimarySkuId);
				Assert.False(item.Application.IsDiscoverable);
				Assert.True(item.Application.IsMonetized);
				Assert.True(item.Application.IsVerified);
				Assert.False(item.Application.ContentClassification!.DeveloperAgeRestricted);
				Assert.Equal("https://example.org/connect", item.Application.ConnectionEntrypointUrl);
				Assert.Equal("example://open", item.Application.DeeplinkUri);
				Assert.Equal(12UL, item.Application.Bot!.Id);
				Assert.Equal("examplebot", item.Application.Bot.Username);
				Assert.Same(client, item.Application.Bot.Discord);
				Assert.True(item.Status.Supported);
				Assert.Null(item.Status.Reason);
			},
			item =>
			{
				Assert.Null(item.Application.Bot);
				Assert.Null(item.Application.IconHash);
				Assert.Null(item.Application.Type);
				Assert.Null(item.Application.IsDiscoverable);
				Assert.Null(item.Application.ContentClassification);
				Assert.Equal(ApplicationFlags.EmbeddedReleased, item.Application.Flags);
				Assert.False(item.Application.UsesNewFlags);
				Assert.False(item.Status.Supported);
				Assert.Equal(GuildEmbeddedApplicationUnsupportedReason.RequiresBot, item.Status.Reason);
			},
			item => Assert.Equal(GuildEmbeddedApplicationUnsupportedReason.SurfaceNotSupported, item.Status.Reason),
			item => Assert.Equal((GuildEmbeddedApplicationUnsupportedReason)9, item.Status.Reason));
	}

	/// <summary>Replaces the test client's transport while preserving its configured default headers.</summary>
	private static void InstallHandler(RestClient rest, HttpMessageHandler handler)
	{
		var original = rest.HttpClient;
		var replacement = new HttpClient(handler);
		foreach (var header in original.DefaultRequestHeaders)
			replacement.DefaultRequestHeaders.TryAddWithoutValidation(header.Key, header.Value);
		typeof(RestClient).GetField("<HttpClient>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(rest, replacement);
		original.Dispose();
	}

	/// <summary>Records the HTTP request and returns a fixed JSON response.</summary>
	private sealed class RecordingHandler(string json) : HttpMessageHandler
	{
		/// <summary>Gets the path and query received by the test transport.</summary>
		public string? Path { get; private set; }
		/// <summary>Gets the received authorization scheme.</summary>
		public string? Scheme { get; private set; }
		/// <summary>Gets the received authorization token.</summary>
		public string? Token { get; private set; }
		/// <summary>Gets the request body.</summary>
		public string? Body { get; private set; }
		/// <summary>Returns the configured response after recording the request.</summary>
		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			this.Path = request.RequestUri!.PathAndQuery;
			this.Scheme = request.Headers.Authorization?.Scheme;
			this.Token = request.Headers.Authorization?.Parameter;
			this.Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
			return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
		}
	}
	/// <summary>Reads lobby and message responses without dropping metadata or member names.</summary>
	[Fact]
	public void Responses_DeserializeLobbyAndMessageFields()
	{
		var lobby = DiscordJson.DeserializeObject<DiscordLobby>("{\"id\":\"12\",\"application_id\":\"34\",\"members\":[{\"id\":\"56\",\"additional_name\":\"Cat\",\"flags\":1}]}", null);
		Assert.Equal(12UL, lobby.Id);
		Assert.Equal(DiscordLobbyMemberFlags.CanLinkLobby, Assert.Single(lobby.Members).Flags);
		Assert.Equal("Cat", lobby.Members[0].AdditionalName);
		var message = DiscordJson.DeserializeObject<DiscordLobbyMessage>("{\"id\":\"1\",\"lobby_id\":\"12\",\"content\":\"hi\",\"lobby_member\":{\"additional_name\":\"Cat\"},\"moderation_metadata\":{\"state\":\"ok\"}}", null);
		Assert.Equal("Cat", message.LobbyMember!.AdditionalName);
		Assert.Equal("ok", message.ModerationMetadata!["state"]);
	}
	/// <summary>Distinguishes an omitted additional name from an explicit clear.</summary>
	[Fact]
	public void MemberUpdate_PreservesOptionalNull()
	{
		var update = new DiscordLobbyMemberUpdate { Id = 42 };
		var omitted = JObject.Parse(DiscordJson.SerializeObject(update));
		Assert.Null(omitted["additional_name"]);
		update.AdditionalName = (string?)null;
		var cleared = JObject.Parse(DiscordJson.SerializeObject(update));
		Assert.Equal(JTokenType.Null, cleared["additional_name"]!.Type);
	}

	/// <summary>Checks lobby member limit and that bot-only clients cannot use bearer-only routes.</summary>
	[Fact]
	public void BotClient_RejectsOversizedBatchesAndBearerOperations()
	{
		using var client = new DiscordClient(new DiscordConfiguration { Token = "test" });
		var lobby = new DiscordSocialSdkClient(client);
		Assert.Throws<ArgumentOutOfRangeException>(() => { _ = lobby.CreateLobbyAsync(members: Enumerable.Range(1, 26).Select(x => new DiscordLobbyMemberUpdate { Id = (ulong)x })); });
		Assert.Throws<InvalidOperationException>(() => { _ = lobby.CreateOrJoinLobbyAsync("secret"); });
	}

	/// <summary>Checks that bearer-only clients cannot use bot routes or omit required scope.</summary>
	[Fact]
	public void OAuthClient_RejectsBotOperationsAndMissingScope()
	{
		using var client = new DiscordOAuth2Client(123, "test", "https://example.org/callback");
		var token = new DiscordAccessToken("token", "Bearer", 3600, "refresh", "identify");
		var lobby = new DiscordSocialSdkClient(client, token);
		Assert.Throws<InvalidOperationException>(() => { _ = lobby.GetLobbyAsync(123); });
		Assert.Throws<InvalidOperationException>(() => { _ = lobby.CreateOrJoinLobbyAsync("secret"); });
	}

	/// <summary>Checks unified clients preserve bot and bearer authorization boundaries.</summary>
	[Fact]
	public async Task SocialSdkClient_EnforcesAuthenticationForBothOperationGroups()
	{
		using var bot = new DiscordClient(new DiscordConfiguration { Token = "test" });
		using var oauth = new DiscordOAuth2Client(123, "test", "https://example.org/callback");
		var token = new DiscordAccessToken("token", "Bearer", 3600, "refresh", "sdk.social_layer");
		var botSocial = new DiscordSocialSdkClient(bot);
		var userSocial = new DiscordSocialSdkClient(oauth, token);
		Assert.Throws<InvalidOperationException>(() => { _ = botSocial.CreateOrJoinLobbyAsync("secret"); });
		Assert.Throws<InvalidOperationException>(() => { _ = userSocial.GetLobbyAsync(123); });
		await Assert.ThrowsAsync<InvalidOperationException>(() => userSocial.GetProfileAsync(1, 2, "player"));
	}
}
