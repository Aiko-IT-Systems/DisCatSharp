using System.Globalization;

using DisCatSharp.Enums;

using Newtonsoft.Json;

namespace DisCatSharp.Entities;

/// <summary>
///     Represents a partial application in a guild's embedded application list.
/// </summary>
public sealed class DiscordEmbeddedApplication : SnowflakeObject
{
	/// <summary>
	///     Gets the application's name, if provided.
	/// </summary>
	[JsonProperty("name")]
	public string? Name { get; internal set; }

	/// <summary>
	///     Gets the application's description, if provided.
	/// </summary>
	[JsonProperty("description")]
	public string? Description { get; internal set; }

	/// <summary>
	///     Gets the application's legacy summary, if provided.
	/// </summary>
	[JsonProperty("summary")]
	public string? Summary { get; internal set; }

	/// <summary>
	///     Gets the hash of the application's icon, if it has one.
	/// </summary>
	[JsonProperty("icon")]
	public string? IconHash { get; internal set; }

	/// <summary>
	///     Gets the hash of the application's cover image, if provided.
	/// </summary>
	[JsonProperty("cover_image")]
	public string? CoverImageHash { get; internal set; }

	/// <summary>
	///     Gets the partial bot user for this application, if Discord provided one.
	/// </summary>
	[JsonProperty("bot")]
	public DiscordUser? Bot { get; internal set; }

	/// <summary>
	///     Gets the application's flags, preferring the extended bitfield when it can be parsed.
	/// </summary>
	[JsonIgnore]
	public ApplicationFlags Flags => this.ParsedFlagsNew ?? this.LegacyFlags ?? ApplicationFlags.None;

	/// <summary>
	///     Gets whether the effective flags came from the extended bitfield.
	/// </summary>
	[JsonIgnore]
	public bool UsesNewFlags => this.ParsedFlagsNew.HasValue;

	/// <summary>
	///     Gets the original extended bitfield string reported by Discord, if provided.
	/// </summary>
	[JsonProperty("flags_new")]
	public string? RawFlagsNew { get; internal set; }

	/// <summary>
	///     Gets the legacy numeric flags for responses without a usable extended bitfield.
	/// </summary>
	[JsonProperty("flags")]
	internal ApplicationFlags? LegacyFlags { get; set; }

	/// <summary>
	///     Gets the extended bitfield represented by <see cref="ApplicationFlags" />, if parsable.
	/// </summary>
	private ApplicationFlags? ParsedFlagsNew => long.TryParse(this.RawFlagsNew, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
		? (ApplicationFlags)value
		: null;

	/// <summary>
	///     Gets the raw application type code, if provided.
	/// </summary>
	[JsonProperty("type")]
	public int? Type { get; internal set; }

	/// <summary>
	///     Gets the application's primary SKU ID, if provided.
	/// </summary>
	[JsonProperty("primary_sku_id")]
	public ulong? PrimarySkuId { get; internal set; }

	/// <summary>
	///     Gets whether Discord reports that the application is discoverable, if provided.
	/// </summary>
	[JsonProperty("is_discoverable")]
	public bool? IsDiscoverable { get; internal set; }

	/// <summary>
	///     Gets whether Discord reports that the application is monetized, if provided.
	/// </summary>
	[JsonProperty("is_monetized")]
	public bool? IsMonetized { get; internal set; }

	/// <summary>
	///     Gets whether Discord reports that the application is verified, if provided.
	/// </summary>
	[JsonProperty("is_verified")]
	public bool? IsVerified { get; internal set; }

	/// <summary>
	///     Gets the application's content classification, if provided.
	/// </summary>
	[JsonProperty("content_classification")]
	public DiscordEmbeddedApplicationContentClassification? ContentClassification { get; internal set; }

	/// <summary>
	///     Gets the application's connection entry point URL, if provided.
	/// </summary>
	[JsonProperty("connection_entrypoint_url")]
	public string? ConnectionEntrypointUrl { get; internal set; }

	/// <summary>
	///     Gets the application's deep link URI, if provided.
	/// </summary>
	[JsonProperty("deeplink_uri")]
	public string? DeeplinkUri { get; internal set; }
}

/// <summary>
///     Represents the content classification reported for an embedded application.
/// </summary>
public sealed class DiscordEmbeddedApplicationContentClassification : ObservableApiObject
{
	/// <summary>
	///     Gets whether the application developer marked its content as age-restricted, if reported.
	/// </summary>
	[JsonProperty("developer_age_restricted")]
	public bool? DeveloperAgeRestricted { get; internal set; }
}
