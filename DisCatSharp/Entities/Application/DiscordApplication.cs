using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.Attributes;
using DisCatSharp.Enums;
using DisCatSharp.Net;
using DisCatSharp.Net.Abstractions;

using Newtonsoft.Json;

namespace DisCatSharp.Entities;

/// <summary>
///     Represents an OAuth2 application.
/// </summary>
public sealed class DiscordApplication : DiscordMessageApplication, IEquatable<DiscordApplication>
{
	/// <summary>
	///     Gets or sets a list of <see cref="DiscordApplicationAsset" />.
	/// </summary>
	private IReadOnlyList<DiscordApplicationAsset>? _assets;

	/// <summary>
	///     Initializes a new instance of the <see cref="DiscordApplication" /> class.
	/// </summary>
	internal DiscordApplication()
	{ }

	/// <summary>
	///     Initializes a new instance of the <see cref="DiscordApplication" /> class.
	/// </summary>
	/// <param name="tapp">The transport application to populate the data from.</param>
	internal DiscordApplication(TransportApplication tapp)
	{
		this.Discord = tapp.Discord;
		this.CustomInstallUrl = tapp.CustomInstallUrl;
		this.InstallParams = tapp.InstallParams;
		this.RoleConnectionsVerificationUrl = tapp.RoleConnectionsVerificationUrl.ValueOrDefault();
		this.Tags = [.. tapp.Tags];
		this.Id = tapp.Id;
		this.Name = tapp.Name;
		this.IconHash = tapp.IconHash;
		this.Bot = tapp.Bot is { } bot ? new DiscordUser(bot) { Discord = tapp.Discord } : null;
		this.Description = tapp.Description;
		this.Summary = tapp.Summary;

		if (tapp.Team is null)
		{
			this.Members =
			[
				..new[]
				{
					new DiscordUser(tapp.Owner)
					{
						Discord = tapp.Discord
					}
				}
			];
			this.Team = null;
			this.TeamName = null;
			this.Owner = new(tapp.Owner);
		}
		else
		{
			this.Team = new(tapp.Team);

			var members = tapp.Team.Members
				.Select(x => new DiscordTeamMember(x)
				{
					TeamId = this.Team.Id,
					TeamName = this.Team.Name,
					User = new(x.User)
					{
						Discord = tapp.Discord
					}
				})
				.ToArray();

			foreach (var member in members)
				if (member.User.Id == tapp.Team.OwnerId)
					member.Role = "owner";

			var users = members
				.Where(x => x.MembershipStatus is DiscordTeamMembershipStatus.Accepted)
				.Select(x => x.User)
				.ToArray();

			this.Members = [.. users];
			this.Team.Owner = members.First(x => x.Role is "owner").User;
			this.Team.Members = [.. members];
			this.TeamName = this.Team.Name;
			this.Owner = new(tapp.Owner);
		}

		this.GuildId = tapp.GuildId.ValueOrDefault();
		this.Slug = tapp.Slug.ValueOrDefault();
		this.PrimarySkuId = tapp.PrimarySkuId.ValueOrDefault();
		this.VerifyKey = tapp.VerifyKey.ValueOrDefault();
		this.CoverImageHash = tapp.CoverImageHash.ValueOrDefault();
		this.Guild = tapp.Guild.ValueOrDefault();
		this.ApproximateGuildCount = tapp.ApproximateGuildCount.ValueOrDefault();
		this.ApproximateUserInstallCount = tapp.ApproximateUserInstallCount.ValueOrDefault();
		this.ApproximateUserAuthorizationCount = tapp.ApproximateUserAuthorizationCount;
		this.BotApproximateGuildCount = tapp.BotApproximateGuildCount;
		this.RequiresCodeGrant = tapp.BotRequiresCodeGrant.ValueOrDefault();
		this.IsPublic = tapp.IsPublicBot.ValueOrDefault();
		this.RedirectUris = tapp.RedirectUris.HasValue ? tapp.RedirectUris.Value : [];
		this.InteractionsEndpointUrl = tapp.InteractionsEndpointUrl.ValueOrDefault();
		this.FlagsInternal = tapp.Flags;
		this.FlagsNewInternal = !string.IsNullOrWhiteSpace(tapp.FlagsNew) && long.TryParse(tapp.FlagsNew, NumberStyles.Integer, CultureInfo.InvariantCulture, out var flagsNewRaw)
			? (ApplicationFlags)flagsNewRaw
			: null;
		if (this.FlagsNewInternal is not null)
		{
			this.Flags = this.FlagsNewInternal.Value;
			this.UsesNewFlags = true;
		}
		else
		{
			this.Flags = this.FlagsInternal;
			this.UsesNewFlags = false;
		}
		this.EventWebhooksUrl = tapp.EventWebhooksUrl;
		this.EventWebhooksStatus = tapp.EventWebhooksStatus;
		this.EventWebhooksTypes = tapp.EventWebhooksTypes is { } ewt
			? ewt.AsReadOnly()
			: new List<string>().AsReadOnly();
		this.ParentId = tapp.ParentId.ValueOrDefault();
		this.RpcOrigins = tapp.RpcOrigins.AsReadOnly();
		this.IsHook = tapp.IsHook;
		this.Type = tapp.Type;
		this.TermsOfServiceUrl = tapp.TermsOfServiceUrl;
		this.PrivacyPolicyUrl = tapp.PrivacyPolicyUrl;
		this.InteractionsEventTypes = tapp.InteractionsEventTypes.AsReadOnly();
		this.InteractionsVersion = tapp.InteractionsVersion;
		this.ExplicitContentFilter = tapp.ExplicitContentFilter;
		this.RpcApplicationState = tapp.RpcApplicationState;
		this.StoreApplicationState = tapp.StoreApplicationState;
		this.VerificationState = tapp.VerificationState;
		this.IntegrationPublic = tapp.IntegrationPublic;
		this.IntegrationRequireCodeGrant = tapp.IntegrationRequireCodeGrant;
		this.DiscoverabilityState = tapp.DiscoverabilityState;
		this.DiscoveryEligibilityFlags = tapp.DiscoveryEligibilityFlags;
		this.MonetizationState = tapp.MonetizationState;
		this.VerificationEligibilityFlags = tapp.VerificationEligibilityFlags;
		this.MonetizationEligibilityFlags = tapp.MonetizationEligibilityFlags;
		this.InternalGuildRestriction = tapp.InternalGuildRestriction;
		this.StorefrontAvailable = tapp.StorefrontAvailable;
		this.IsMonetized = tapp.IsMonetized;
		this.IsVerified = tapp.IsVerified;
		this.IsDiscoverable = tapp.IsDiscoverable;
		this.MaxParticipants = tapp.MaxParticipants;
		this.ApprovedConsoles = [.. tapp.ApprovedConsoles];
		this.PricingLocalizationStrategy = tapp.PricingLocalizationStrategy;
		this.PrivateChannelObfuscationEnabled = tapp.PrivateChannelObfuscationEnabled;
		this.PrivilegedIntentsReview = tapp.PrivilegedIntentsReview;
		this.EligibleOAuth2Scopes = tapp.EligibleOAuth2Scopes is { } scopes ? scopes.AsReadOnly() : new List<string>().AsReadOnly();
		this.EmbeddedSurfaces = tapp.EmbeddedSurfaces is { } surfaces ? surfaces.AsReadOnly() : new List<int>().AsReadOnly();
		this.SelfServeNameChangeEnabled = tapp.SelfServeNameChangeEnabled;
		this.DeveloperSelfLabels = tapp.DeveloperSelfLabels?.AsReadOnly();
		this.AgeRestriction = tapp.AgeRestriction;
		this.CanEditDeveloperSelfLabels = tapp.CanEditDeveloperSelfLabels;
	}

	/// <summary>
	///     Gets the application's summary.
	/// </summary>
	[DiscordDeprecated("Empty string, will be removed in API v11")]
	public string? Summary { get; internal set; }

	/// <summary>
	///     Gets the application's icon.
	/// </summary>
	public override string? Icon
		=> !string.IsNullOrWhiteSpace(this.IconHash)
			? $"{DiscordDomain.GetDomain(CoreDomain.DiscordCdn).Url}{Endpoints.APP_ICONS}/{this.Id.ToString(CultureInfo.InvariantCulture)}/{this.IconHash}.png?size=1024"
			: null;

	/// <summary>
	///     Gets the application icon in the requested CDN image format.
	/// </summary>
	/// <param name="format">The image format, or <see cref="MediaFormat.Auto" /> to choose automatically.</param>
	/// <param name="size">The optional image size, a power of two from 16 to 4096.</param>
	/// <returns>The image URL, or <see langword="null" /> if the image is not set.</returns>
	public string? GetIconUrl(MediaFormat format, ushort? size = 1024)
		=> DiscordCdnImage.FromHash($"{Endpoints.APP_ICONS}/{this.Id.ToString(CultureInfo.InvariantCulture)}", this.IconHash, format, size);

	/// <summary>
	///     Gets the application's icon hash.
	/// </summary>
	public string? IconHash { get; internal set; }

	/// <summary>
	///     Gets the application's allowed RPC origins.
	/// </summary>
	public IReadOnlyList<string> RpcOrigins { get; internal set; }

	/// <summary>
	///     Gets the application's flags.
	/// </summary>
	public ApplicationFlags Flags { get; internal set; }

	/// <summary>
	/// 	Gets the application's flags.
	/// </summary>
	internal ApplicationFlags FlagsInternal { get; set; }

	/// <summary>
	/// 	Gets the application's flags, including the new flags if they exceed 53.
	/// </summary>
	internal ApplicationFlags? FlagsNewInternal { get; set; }

	/// <summary>
	///     Gets or sets whether flags exceed <c>53</c> and the new flags are used.
	/// </summary>
	public bool UsesNewFlags { get; internal set; } = false;

	/// <summary>
	///     Gets the application's team members.
	/// </summary>
	public List<DiscordUser> Members { get; internal set; }

	/// <summary>
	///     Gets the application's owner.
	/// </summary>
	public DiscordUser Owner { get; internal set; }

	/// <summary>
	///     Gets the application's bot user, if included in the response. Its profile avatar and banner
	///     are independent of the application's <see cref="Icon" /> and <see cref="CoverImageUrl" />.
	/// </summary>
	public DiscordUser? Bot { get; internal set; }

	/// <summary>
	///     Gets whether this application's bot user requires code grant.
	/// </summary>
	public bool? RequiresCodeGrant { get; internal set; }

	/// <summary>
	///     Gets whether this bot application is public.
	/// </summary>
	public bool? IsPublic { get; internal set; }

	/// <summary>
	///     Gets the terms of service url of the application.
	/// </summary>
	public string TermsOfServiceUrl { get; internal set; }

	/// <summary>
	///     Gets the privacy policy url of the application.
	/// </summary>
	public string PrivacyPolicyUrl { get; internal set; }

	/// <summary>
	///     Gets the team name of the application.
	/// </summary>
	public string? TeamName { get; internal set; }

	/// <summary>
	///     Gets the hash of the application's default Rich Presence invite cover image.
	/// </summary>
	public string? CoverImageHash { get; internal set; }

	/// <summary>
	///     Gets the application's default Rich Presence invite cover image URL.
	/// </summary>
	public override string? CoverImageUrl
		=> this.GetCoverImageUrl(MediaFormat.Png);

	/// <summary>
	///     Gets the application's default Rich Presence invite cover in the requested CDN image format.
	/// </summary>
	/// <param name="format">The image format, or <see cref="MediaFormat.Auto" /> to choose automatically.</param>
	/// <param name="size">The optional image size, a power of two from 16 to 4096.</param>
	/// <returns>The image URL, or <see langword="null" /> if the image is not set.</returns>
	public string? GetCoverImageUrl(MediaFormat format, ushort? size = 1024)
		=> DiscordCdnImage.FromHash($"{Endpoints.APP_ICONS}/{this.Id.ToString(CultureInfo.InvariantCulture)}", this.CoverImageHash, format, size);

	/// <summary>
	///     Gets the team which owns this application.
	/// </summary>
	public DiscordTeam? Team { get; internal set; }

	/// <summary>
	///     Gets the hex encoded key for verification in interactions and the GameSDK's GetTicket
	/// </summary>
	public string VerifyKey { get; internal set; }

	/// <summary>
	///     If this application is a game sold on Discord, this field will be the guild to which it has been linked
	/// </summary>
	public ulong? GuildId { get; internal set; }

	/// <summary>
	///     Gets the partial guild if set as support server.
	/// </summary>
	public DiscordGuild? Guild { get; internal set; }

	/// <summary>
	///     If this application is a game sold on Discord, this field will be the id of the "Game SKU" that is created, if
	///     exists
	/// </summary>
	public ulong? PrimarySkuId { get; internal set; }

	/// <summary>
	///     If this application is a game sold on Discord, this field will be the URL slug that links to the store page
	/// </summary>
	public string Slug { get; internal set; }

	/// <summary>
	///     A custom url for the Add To Server button.
	/// </summary>
	public string CustomInstallUrl { get; internal set; }

	/// <summary>
	///     Install parameters for adding the application to a guild.
	/// </summary>
	public DiscordApplicationInstallParams InstallParams { get; internal set; }

	/// <summary>
	///     The application's role connection verification entry point,
	///     which when configured will render the app as a verification method in the guild role verification configuration.
	/// </summary>
	public string? RoleConnectionsVerificationUrl { get; internal set; }

	/// <summary>
	///     The application tags.
	///     Not used atm.
	/// </summary>
	public IReadOnlyList<string> Tags { get; internal set; }

	/// <summary>
	///     The configured webhook url events are dispatched to, if any.
	/// </summary>
	public string? EventWebhooksUrl { get; internal set; }

	/// <summary>
	///     The status of the application's event webhooks subscription.
	/// </summary>
	public ApplicationEventWebhookStatus? EventWebhooksStatus { get; internal set; }

	/// <summary>
	///     The list of event types this application is subscribed to via webhooks.
	/// </summary>
	public IReadOnlyList<string> EventWebhooksTypes { get; internal set; } = [];

	/// <summary>
	///     Whether the application is hooked.
	/// </summary>
	public bool IsHook { get; internal set; }

	/// <summary>
	///     Gets the application type.
	///     Mostly null.
	/// </summary>
	public ApplicationType? Type { get; internal set; }

	/// <summary>
	///     Gets the approximate guild count
	/// </summary>
	public int? ApproximateGuildCount { get; internal set; }

	/// <summary>
	///     Gets the approximate user install count
	/// </summary>
	public int? ApproximateUserInstallCount { get; internal set; }

	/// <summary>
	///     Gets the approximate user authorization count.
	/// </summary>
	public int? ApproximateUserAuthorizationCount { get; internal set; }

	/// <summary>
	///     Gets the approximate guild count for the application's bot.
	/// </summary>
	public int? BotApproximateGuildCount { get; internal set; }

	/// <summary>
	///     Gets the interactions endpoint url.
	/// </summary>
	public string InteractionsEndpointUrl { get; set; }

	/// <summary>
	///     Gets the redirect uris.
	/// </summary>
	public List<string> RedirectUris { get; set; } = [];

	/// <summary>
	///     Gets the integration types config.
	/// </summary>
	public DiscordIntegrationTypesConfig? IntegrationTypesConfig { get; set; }

	/// <summary>
	///     Gets whether the application is monetized.
	/// </summary>
	public bool IsMonetized { get; internal set; }

	/// <summary>
	///     Gets whether the application is verified.
	/// </summary>
	public bool IsVerified { get; internal set; }

	/// <summary>
	///     Gets whether the application is discoverable.
	/// </summary>
	public bool IsDiscoverable { get; internal set; }

	/// <summary>
	///     Gets whether the storefront is available.
	/// </summary>
	public bool StorefrontAvailable { get; internal set; }

	/// <summary>
	///     Gets the interaction event types.
	/// </summary>
	public IReadOnlyList<string> InteractionsEventTypes { get; internal set; } = [];

	/// <summary>
	///     Gets the interactions version.
	/// </summary>
	public ApplicationInteractionsVersion InteractionsVersion { get; internal set; }

	/// <summary>
	///     Gets the explicit content filter level.
	/// </summary>
	public ApplicationExplicitContentFilter ExplicitContentFilter { get; internal set; }

	/// <summary>
	///     Gets the RPC application state.
	/// </summary>
	public RpcApplicationState RpcApplicationState { get; internal set; }

	/// <summary>
	///     Gets the store application state.
	/// </summary>
	public StoreApplicationState StoreApplicationState { get; internal set; }

	/// <summary>
	///     Gets the verification state.
	/// </summary>
	public ApplicationVerificationState VerificationState { get; internal set; }

	/// <summary>
	///     Gets whether the integration is public.
	/// </summary>
	public bool IntegrationPublic { get; internal set; }

	/// <summary>
	///     Gets whether the integration requires code grant.
	/// </summary>
	public bool IntegrationRequireCodeGrant { get; internal set; }

	/// <summary>
	///     Gets the discoverability state.
	/// </summary>
	public ApplicationDiscoverabilityState DiscoverabilityState { get; internal set; }

	/// <summary>
	///     Gets the discovery eligibility flags.
	/// </summary>
	public ApplicationDiscoveryEligibilityFlags DiscoveryEligibilityFlags { get; internal set; }

	/// <summary>
	///     Gets the monetization state.
	/// </summary>
	public ApplicationMonetizationState MonetizationState { get; internal set; }

	/// <summary>
	///     Gets the verification eligibility flags.
	/// </summary>
	public ApplicationVerificationEligibilityFlags VerificationEligibilityFlags { get; internal set; }

	/// <summary>
	///     Gets the monetization eligibility flags.
	/// </summary>
	public ApplicationMonetizationEligibilityFlags MonetizationEligibilityFlags { get; internal set; }

	/// <summary>
	///     Gets the internal guild restriction level.
	/// </summary>
	public InternalGuildRestriction InternalGuildRestriction { get; internal set; }

	/// <summary>
	///     Gets the maximum participants for the application's embedded activity.
	/// </summary>
	public int? MaxParticipants { get; internal set; }

	/// <summary>
	///     Gets the approved console types for the application's social SDK builds.
	/// </summary>
	public IReadOnlyList<ApprovableConsoleType> ApprovedConsoles { get; internal set; } = [];

	/// <summary>
	///     Gets the pricing localization strategy used for the application's store presence.
	/// </summary>
	public string? PricingLocalizationStrategy { get; internal set; }

	/// <summary>
	///     Gets whether private channel obfuscation is enabled for the application.
	/// </summary>
	public bool PrivateChannelObfuscationEnabled { get; internal set; }

	/// <summary>
	///     Gets the privileged intents review status for the application.
	/// </summary>
	public DiscordPrivilegedIntentsReview? PrivilegedIntentsReview { get; internal set; }

	/// <summary>
	///     Gets the eligible OAuth2 scopes for the application.
	/// </summary>
	public IReadOnlyList<string> EligibleOAuth2Scopes { get; internal set; } = [];

	/// <summary>
	///     Gets the embedded surfaces the application is available on.
	/// </summary>
	/// <remarks>
	///     Known values (not officially documented by Discord yet):
	///     <list type="bullet">
	///         <item><description><c>0</c>: Default embedded activity surface (voice channels, DMs, group DMs, and text channels).</description></item>
	///         <item><description><c>1</c>: App channel.</description></item>
	///         <item><description><c>2</c>: Voice Channel (pinning).</description></item>
	///         <item><description><c>3</c>: Unknown.</description></item>
	///         <item><description><c>4</c>: Game Overlay.</description></item>
	///     </list>
	///     Unknown values are preserved as-is.
	/// </remarks>
	public IReadOnlyList<int> EmbeddedSurfaces { get; internal set; } = [];

	/// <summary>
	///     Gets whether self-serve name changes are enabled for the application.
	/// </summary>
	public bool SelfServeNameChangeEnabled { get; internal set; }

	/// <summary>
	///     Gets the developer-selected age-restriction label IDs as strings, or <see langword="null" /> when Discord does not provide the list.
	/// </summary>
	/// <remarks>
	///     The Developer Portal currently offers <c>1</c> (Sexually Explicit Content), <c>2</c> (Gambling),
	///     <c>3</c> (Gore), <c>4</c> (Dangerous or Regulated Goods), and <c>5</c> (Other Adult Content).
	///     An empty list means no developer labels were reported, not that the app is unrestricted.
	///     Use <see cref="AgeRestriction" /> for the effective status, and allow for new label IDs.
	///     See Discord's <see href="https://github.com/discord/discord-api-docs/pull/8777">age-restricted labels announcement</see>.
	/// </remarks>
	public IReadOnlyList<string>? DeveloperSelfLabels { get; internal set; }

	/// <summary>
	///     Gets the effective age restriction and its reported sources, or <see langword="null" /> when Discord does not provide them.
	/// </summary>
	public DiscordApplicationAgeRestriction? AgeRestriction { get; internal set; }

	/// <summary>
	///     Gets whether Discord allows the developer to edit the self labels, or <see langword="null" /> when Discord does not report that capability.
	/// </summary>
	public bool? CanEditDeveloperSelfLabels { get; internal set; }

	/// <summary>
	///    Gets or sets the parent application id.
	/// </summary>
	public ulong? ParentId { get; internal set; }

	/// <summary>
	///     Checks whether this <see cref="DiscordApplication" /> is equal to another <see cref="DiscordApplication" />.
	/// </summary>
	/// <param name="e"><see cref="DiscordApplication" /> to compare to.</param>
	/// <returns>Whether the <see cref="DiscordApplication" /> is equal to this <see cref="DiscordApplication" />.</returns>
	public bool Equals(DiscordApplication e)
		=> e is not null && (ReferenceEquals(this, e) || this.Id == e.Id);

	/// <summary>
	///     Gets the application's Rich Presence invite cover URL. For a bot profile avatar, use <see cref="Bot" /> instead.
	/// </summary>
	/// <param name="fmt">Format of the image to get.</param>
	/// <param name="size">Maximum size of the cover image. Must be a power of two, minimum 16, maximum 2048.</param>
	/// <returns>URL of the application's cover image.</returns>
	[DiscordDeprecated("Use GetCoverImageUrl for the application cover, or Bot.GetAvatarUrl for the bot avatar.")]
	public string? GetAvatarUrl(MediaFormat fmt, ushort size = 1024)
	{
		if (fmt == MediaFormat.Unknown)
			throw new ArgumentException("You must specify valid image format.", nameof(fmt));

		if (size is < 16 or > 2048)
			throw new ArgumentOutOfRangeException(nameof(size));

		var log = Math.Log(size, 2);
		if (log < 4 || log > 11 || log % 1 is not 0)
			throw new ArgumentOutOfRangeException(nameof(size));

		var sfmt = fmt switch
		{
			MediaFormat.Gif => "gif",
			MediaFormat.Jpeg => "jpg",
			MediaFormat.Auto or MediaFormat.Png => "png",
			MediaFormat.WebP => "webp",
			MediaFormat.Avif => "avif",
			_ => throw new ArgumentOutOfRangeException(nameof(fmt))
		};
		var ssize = size.ToString(CultureInfo.InvariantCulture);
		return !string.IsNullOrWhiteSpace(this.CoverImageHash)
			? $"{DiscordDomain.GetDomain(CoreDomain.DiscordCdn).Url}{Endpoints.APP_ICONS}/{this.Id.ToString(CultureInfo.InvariantCulture)}/{this.CoverImageHash}.{sfmt}?size={ssize}"
			: null;
	}

	/// <summary>
	///     Retrieves this application's assets.
	/// </summary>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <returns>This application's assets.</returns>
	public async Task<IReadOnlyList<DiscordApplicationAsset>> GetAssetsAsync(CancellationToken cancellationToken = default)
	{
		this._assets ??= await this.Discord.ApiClient.GetApplicationAssetsAsync(this, cancellationToken: cancellationToken).ConfigureAwait(false);

		return this._assets;
	}

	/// <summary>
	///     Generates an oauth url for the application.
	/// </summary>
	/// <param name="permissions">The permissions.</param>
	/// <returns>OAuth Url</returns>
	public string GenerateBotOAuth(Permissions permissions = Permissions.None)
	{
		permissions &= PermissionMethods.FullPerms;
		// hey look, it's not all annoying and blue :P
		return new QueryUriBuilder($"{DiscordDomain.GetDomain(CoreDomain.Discord).Url}{Endpoints.OAUTH2}{Endpoints.AUTHORIZE}")
			.AddParameter("client_id", this.Id.ToString(CultureInfo.InvariantCulture))
			.AddParameter("scope", "bot")
			.AddParameter("permissions", ((long)permissions).ToString(CultureInfo.InvariantCulture))
			.ToString();
	}

	/// <summary>
	///     Checks whether this <see cref="DiscordApplication" /> is equal to another object.
	/// </summary>
	/// <param name="obj">Object to compare to.</param>
	/// <returns>Whether the object is equal to this <see cref="DiscordApplication" />.</returns>
	public override bool Equals(object obj)
		=> this.Equals(obj as DiscordApplication);

	/// <summary>
	///     Gets the hash code for this <see cref="DiscordApplication" />.
	/// </summary>
	/// <returns>The hash code for this <see cref="DiscordApplication" />.</returns>
	public override int GetHashCode()
		=> this.Id.GetHashCode();

	/// <summary>
	///     Gets whether the two <see cref="DiscordApplication" /> objects are equal.
	/// </summary>
	/// <param name="e1">First application to compare.</param>
	/// <param name="e2">Second application to compare.</param>
	/// <returns>Whether the two applications are equal.</returns>
	public static bool operator ==(DiscordApplication e1, DiscordApplication e2)
	{
		var o1 = e1 as object;
		var o2 = e2 as object;

		return (o1 != null || o2 == null) && (o1 == null || o2 != null) && ((o1 == null && o2 == null) || e1.Id == e2.Id);
	}

	/// <summary>
	///     Gets whether the two <see cref="DiscordApplication" /> objects are not equal.
	/// </summary>
	/// <param name="e1">First application to compare.</param>
	/// <param name="e2">Second application to compare.</param>
	/// <returns>Whether the two applications are not equal.</returns>
	public static bool operator !=(DiscordApplication e1, DiscordApplication e2)
		=> !(e1 == e2);
}

/// <summary>
///     Represents an discord asset.
/// </summary>
public abstract class DiscordAsset
{
	/// <summary>
	///     Gets the ID of this asset.
	/// </summary>
	public virtual string Id { get; set; }

	/// <summary>
	///     Gets the URL of this asset.
	/// </summary>
	public abstract Uri Url { get; }
}

/// <summary>
///     Represents an asset for an OAuth2 application.
/// </summary>
public sealed class DiscordApplicationAsset : DiscordAsset, IEquatable<DiscordApplicationAsset>
{
	/// <summary>
	///     Initializes a new instance of the <see cref="DiscordApplicationAsset" /> class.
	/// </summary>
	internal DiscordApplicationAsset()
	{ }

	/// <summary>
	///     Initializes a new instance of the <see cref="DiscordApplicationAsset" /> class.
	/// </summary>
	/// <param name="app">The app.</param>
	internal DiscordApplicationAsset(DiscordApplication app)
	{
		this.Discord = app.Discord;
	}

	/// <summary>
	///     Gets the Discord client instance for this asset.
	/// </summary>
	internal BaseDiscordClient Discord { get; set; }

	/// <summary>
	///     Gets the asset's name.
	/// </summary>
	[JsonProperty("name")]
	public string Name { get; internal set; }

	/// <summary>
	///     Gets the asset's type.
	/// </summary>
	[JsonProperty("type")]
	public ApplicationAssetType Type { get; internal set; }

	/// <summary>
	///     Gets the application this asset belongs to.
	/// </summary>
	public DiscordApplication Application { get; internal set; }

	/// <summary>
	///     Gets the Url of this asset.
	/// </summary>
	public override Uri Url
		=> new($"{DiscordDomain.GetDomain(CoreDomain.DiscordCdn).Url}{Endpoints.APP_ASSETS}/{this.Application.Id.ToString(CultureInfo.InvariantCulture)}/{this.Id}.png");

	/// <summary>
	///     Gets the application asset in the requested CDN image format.
	/// </summary>
	/// <param name="format">The image format, or <see cref="MediaFormat.Auto" /> for PNG.</param>
	/// <param name="size">The optional image size, a power of two from 16 to 4096.</param>
	/// <returns>The application asset URL.</returns>
	public Uri GetUrl(MediaFormat format, ushort? size = null)
		=> new(DiscordCdnImage.Create($"{Endpoints.APP_ASSETS}/{this.Application.Id.ToString(CultureInfo.InvariantCulture)}/{this.Id}", format, size));

	/// <summary>
	///     Checks whether this <see cref="DiscordApplicationAsset" /> is equal to another
	///     <see cref="DiscordApplicationAsset" />.
	/// </summary>
	/// <param name="e"><see cref="DiscordApplicationAsset" /> to compare to.</param>
	/// <returns>Whether the <see cref="DiscordApplicationAsset" /> is equal to this <see cref="DiscordApplicationAsset" />.</returns>
	public bool Equals(DiscordApplicationAsset e)
		=> e is not null && (ReferenceEquals(this, e) || this.Id == e.Id);

	/// <summary>
	///     Checks whether this <see cref="DiscordApplicationAsset" /> is equal to another object.
	/// </summary>
	/// <param name="obj">Object to compare to.</param>
	/// <returns>Whether the object is equal to this <see cref="DiscordApplicationAsset" />.</returns>
	public override bool Equals(object obj)
		=> this.Equals(obj as DiscordApplicationAsset);

	/// <summary>
	///     Gets the hash code for this <see cref="DiscordApplication" />.
	/// </summary>
	/// <returns>The hash code for this <see cref="DiscordApplication" />.</returns>
	public override int GetHashCode()
		=> this.Id.GetHashCode();

	/// <summary>
	///     Gets whether the two <see cref="DiscordApplicationAsset" /> objects are equal.
	/// </summary>
	/// <param name="e1">First application asset to compare.</param>
	/// <param name="e2">Second application asset to compare.</param>
	/// <returns>Whether the two application assets not equal.</returns>
	public static bool operator ==(DiscordApplicationAsset e1, DiscordApplicationAsset e2)
	{
		var o1 = e1 as object;
		var o2 = e2 as object;

		return (o1 != null || o2 == null) && (o1 == null || o2 != null) && ((o1 == null && o2 == null) || e1.Id == e2.Id);
	}

	/// <summary>
	///     Gets whether the two <see cref="DiscordApplicationAsset" /> objects are not equal.
	/// </summary>
	/// <param name="e1">First application asset to compare.</param>
	/// <param name="e2">Second application asset to compare.</param>
	/// <returns>Whether the two application assets are not equal.</returns>
	public static bool operator !=(DiscordApplicationAsset e1, DiscordApplicationAsset e2)
		=> !(e1 == e2);
}

/// <summary>
///     Represents an spotify asset.
/// </summary>
public sealed class DiscordSpotifyAsset : DiscordAsset
{
	private readonly Lazy<Uri> _url;

	/// <summary>
	///     Initializes a new instance of the <see cref="DiscordSpotifyAsset" /> class.
	/// </summary>
	public DiscordSpotifyAsset()
	{
		this._url = new(() =>
		{
			var ids = this.Id.Split(':');
			var id = ids[1];
			return new($"https://i.scdn.co/image/{id}");
		});
	}

	/// <summary>
	///     Gets the URL of this asset.
	/// </summary>
	public override Uri Url
		=> this._url.Value;
}

/// <summary>
///     Determines the type of the asset attached to the application.
/// </summary>
public enum ApplicationAssetType
{
	/// <summary>
	///     Unknown type. This indicates something went terribly wrong.
	/// </summary>
	Unknown = 0,

	/// <summary>
	///     This asset can be used as small image for rich presences.
	/// </summary>
	SmallImage = 1,

	/// <summary>
	///     This asset can be used as large image for rich presences.
	/// </summary>
	LargeImage = 2
}
