using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;

using DisCatSharp.Attributes;
using DisCatSharp.Enums;
using DisCatSharp.Net;
using DisCatSharp.Net.Serialization;

using Newtonsoft.Json;

namespace DisCatSharp.Entities;

/// <summary>
///     Represents the guild preview.
/// </summary>
public class DiscordGuildPreview : SnowflakeObject
{
	/// <summary>
	///     Gets the emojis.
	/// </summary>
	[JsonProperty("emojis", NullValueHandling = NullValueHandling.Ignore), JsonConverter(typeof(SnowflakeArrayAsDictionaryJsonConverter))]
	internal ConcurrentDictionary<ulong, DiscordEmoji> EmojisInternal = [];

	/// <summary>
	///     Gets the stickers.
	/// </summary>
	[JsonProperty("stickers", NullValueHandling = NullValueHandling.Ignore), JsonConverter(typeof(SnowflakeArrayAsDictionaryJsonConverter))]
	internal ConcurrentDictionary<ulong, DiscordSticker> StickersInternal = [];

	/// <summary>
	///     Initializes a new instance of the <see cref="DiscordGuildPreview" /> class.
	/// </summary>
	internal DiscordGuildPreview()
	{ }

	/// <summary>
	///     Gets the guild name.
	/// </summary>
	[JsonProperty("name", NullValueHandling = NullValueHandling.Ignore)]
	public string Name { get; internal set; }

	/// <summary>
	///     Gets the guild icon's hash.
	/// </summary>
	[JsonProperty("icon", NullValueHandling = NullValueHandling.Ignore)]
	public string? IconHash { get; internal set; }

	/// <summary>
	///     Gets the guild icon's url.
	/// </summary>
	[JsonIgnore]
	public string? IconUrl
		=> !string.IsNullOrWhiteSpace(this.IconHash) ? $"{DiscordDomain.GetDomain(CoreDomain.DiscordCdn).Url}{Endpoints.ICONS}/{this.Id.ToString(CultureInfo.InvariantCulture)}/{this.IconHash}.{(this.IconHash.StartsWith("a_", StringComparison.Ordinal) ? "gif" : "png")}?size=1024" : null;

	/// <summary>
	///     Gets the guild icon in the requested CDN image format.
	/// </summary>
	/// <param name="format">The image format, or <see cref="MediaFormat.Auto" /> to choose automatically.</param>
	/// <param name="size">The optional image size, a power of two from 16 to 4096.</param>
	/// <returns>The image URL, or <see langword="null" /> if the image is not set.</returns>
	public string? GetIconUrl(MediaFormat format, ushort? size = 1024)
		=> DiscordCdnImage.FromHash($"{Endpoints.ICONS}/{this.Id.ToString(CultureInfo.InvariantCulture)}", this.IconHash, format, size, supportsAnimation: true);

	/// <summary>
	///     Gets the guild splash's hash.
	/// </summary>
	[JsonProperty("splash", NullValueHandling = NullValueHandling.Ignore)]
	public string? SplashHash { get; internal set; }

	/// <summary>
	///     Gets the guild splash's url.
	/// </summary>
	[JsonIgnore]
	public string? SplashUrl
		=> !string.IsNullOrWhiteSpace(this.SplashHash) ? $"{DiscordDomain.GetDomain(CoreDomain.DiscordCdn).Url}{Endpoints.SPLASHES}/{this.Id.ToString(CultureInfo.InvariantCulture)}/{this.SplashHash}.png?size=1024" : null;

	/// <summary>
	///     Gets the guild invite splash in the requested CDN image format.
	/// </summary>
	/// <param name="format">The image format, or <see cref="MediaFormat.Auto" /> to choose automatically.</param>
	/// <param name="size">The optional image size, a power of two from 16 to 4096.</param>
	/// <returns>The image URL, or <see langword="null" /> if the image is not set.</returns>
	public string? GetSplashUrl(MediaFormat format, ushort? size = 1024)
		=> DiscordCdnImage.FromHash($"{Endpoints.SPLASHES}/{this.Id.ToString(CultureInfo.InvariantCulture)}", this.SplashHash, format, size);

	/// <summary>
	///     Gets the guild discovery splash's hash.
	/// </summary>
	[JsonProperty("discovery_splash", NullValueHandling = NullValueHandling.Ignore)]
	public string? DiscoverySplashHash { get; internal set; }

	/// <summary>
	///     Gets the guild discovery splash's url.
	/// </summary>
	[JsonIgnore]
	public string? DiscoverySplashUrl
		=> !string.IsNullOrWhiteSpace(this.DiscoverySplashHash) ? $"{DiscordDomain.GetDomain(CoreDomain.DiscordCdn).Url}{Endpoints.GUILD_DISCOVERY_SPLASHES}/{this.Id.ToString(CultureInfo.InvariantCulture)}/{this.DiscoverySplashHash}.png?size=1024" : null;

	/// <summary>
	///     Gets the guild discovery splash in the requested CDN image format.
	/// </summary>
	/// <param name="format">The image format, or <see cref="MediaFormat.Auto" /> to choose automatically.</param>
	/// <param name="size">The optional image size, a power of two from 16 to 4096.</param>
	/// <returns>The image URL, or <see langword="null" /> if the image is not set.</returns>
	public string? GetDiscoverySplashUrl(MediaFormat format, ushort? size = 1024)
		=> DiscordCdnImage.FromHash($"{Endpoints.GUILD_DISCOVERY_SPLASHES}/{this.Id.ToString(CultureInfo.InvariantCulture)}", this.DiscoverySplashHash, format, size);

	/// <summary>
	///     Gets the guild home header's hash.
	/// </summary>
	[JsonProperty("home_header", NullValueHandling = NullValueHandling.Ignore)]
	public string? HomeHeaderHash { get; internal set; }

	/// <summary>
	///     Gets the guild home header's url.
	/// </summary>
	[JsonIgnore, RequiresFeature(Attributes.Features.Onboarding, "Requires to have guide enabled.")]
	public string? HomeHeaderUrl
		=> !string.IsNullOrWhiteSpace(this.HomeHeaderHash) ? $"{DiscordDomain.GetDomain(CoreDomain.DiscordCdn).Url}{Endpoints.GUILD_HOME_HEADERS}/{this.Id.ToString(CultureInfo.InvariantCulture)}/{this.HomeHeaderHash}.jpg?size=1280" : null;

	/// <summary>
	///     Gets a collection of this guild's emojis.
	/// </summary>
	[JsonIgnore]
	public IReadOnlyDictionary<ulong, DiscordEmoji> Emojis => new ReadOnlyConcurrentDictionary<ulong, DiscordEmoji>(this.EmojisInternal);

	/// <summary>
	///     Gets a collection of this guild's stickers.
	/// </summary>
	[JsonIgnore]
	public IReadOnlyDictionary<ulong, DiscordSticker> Stickers => new ReadOnlyConcurrentDictionary<ulong, DiscordSticker>(this.StickersInternal);

	/// <summary>
	///     Gets a collection of this guild's features.
	/// </summary>
	[JsonProperty("features", NullValueHandling = NullValueHandling.Ignore)]
	public IReadOnlyList<string> Features { get; internal set; } = [];

	/// <summary>
	///     Gets the approximate member count.
	/// </summary>
	[JsonProperty("approximate_member_count")]
	public int ApproximateMemberCount { get; internal set; }

	/// <summary>
	///     Gets the approximate presence count.
	/// </summary>
	[JsonProperty("approximate_presence_count")]
	public int ApproximatePresenceCount { get; internal set; }

	/// <summary>
	///     Gets the description for the guild, if the guild is discoverable.
	/// </summary>
	[JsonProperty("description", NullValueHandling = NullValueHandling.Ignore)]
	public string? Description { get; internal set; }

	/// <summary>
	///     Gets the system channel flags for the guild.
	/// </summary>
	[JsonProperty("system_channel_flags", NullValueHandling = NullValueHandling.Ignore)]
	public SystemChannelFlags SystemChannelFlags { get; internal set; }

	/// <summary>
	///     Gets this hub type for the guild, if the guild is a hub.
	/// </summary>
	[JsonProperty("hub_type", NullValueHandling = NullValueHandling.Ignore)]
	public HubType HubType { get; internal set; }
}
