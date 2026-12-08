using System.Collections.Generic;
using System.Globalization;

using DisCatSharp.Enums;
using DisCatSharp.Net;

using Newtonsoft.Json;

namespace DisCatSharp.Entities;

/// <summary>
///     Represents a guild to which the user is invited.
/// </summary>
public class DiscordInviteGuild : SnowflakeObject
{
	/// <summary>
	///     Initializes a new instance of the <see cref="DiscordInviteGuild" /> class.
	/// </summary>
	internal DiscordInviteGuild()
	{ }

	/// <summary>
	///     Gets the name of the guild.
	/// </summary>
	[JsonProperty("name", NullValueHandling = NullValueHandling.Ignore)]
	public string Name { get; internal set; }

	/// <summary>
	///     Gets the guild icon's hash.
	/// </summary>
	[JsonProperty("icon", NullValueHandling = NullValueHandling.Ignore)]
	public string IconHash { get; internal set; }

	/// <summary>
	///     Gets the guild icon's url.
	/// </summary>
	[JsonIgnore]
	public string IconUrl
		=> !string.IsNullOrWhiteSpace(this.IconHash) ? $"{DiscordDomain.GetDomain(CoreDomain.DiscordCdn).Url}{Endpoints.ICONS}/{this.Id.ToString(CultureInfo.InvariantCulture)}/{this.IconHash}.jpg" : null;

	/// <summary>
	///     Gets the guild icon in the requested CDN image format.
	/// </summary>
	/// <param name="format">The image format, or <see cref="MediaFormat.Auto" /> to choose automatically.</param>
	/// <param name="size">The optional image size, a power of two from 16 to 4096.</param>
	/// <returns>The image URL, or <see langword="null" /> if the image is not set.</returns>
	public string? GetIconUrl(MediaFormat format, ushort? size = null)
		=> DiscordCdnImage.FromHash($"{Endpoints.ICONS}/{this.Id.ToString(CultureInfo.InvariantCulture)}", this.IconHash, format, size, supportsAnimation: true);

	/// <summary>
	///     Gets the hash of guild's invite splash.
	/// </summary>
	[JsonProperty("splash", NullValueHandling = NullValueHandling.Ignore)]
	internal string SplashHash { get; set; }

	/// <summary>
	///     Gets the URL of guild's invite splash.
	/// </summary>
	[JsonIgnore]
	public string SplashUrl
		=> !string.IsNullOrWhiteSpace(this.SplashHash) ? $"{DiscordDomain.GetDomain(CoreDomain.DiscordCdn).Url}{Endpoints.SPLASHES}/{this.Id.ToString(CultureInfo.InvariantCulture)}/{this.SplashHash}.jpg" : null;

	/// <summary>
	///     Gets the guild invite splash in the requested CDN image format.
	/// </summary>
	/// <param name="format">The image format, or <see cref="MediaFormat.Auto" /> to choose automatically.</param>
	/// <param name="size">The optional image size, a power of two from 16 to 4096.</param>
	/// <returns>The image URL, or <see langword="null" /> if the image is not set.</returns>
	public string? GetSplashUrl(MediaFormat format, ushort? size = null)
		=> DiscordCdnImage.FromHash($"{Endpoints.SPLASHES}/{this.Id.ToString(CultureInfo.InvariantCulture)}", this.SplashHash, format, size);

	/// <summary>
	///     Gets the guild's banner hash, when applicable.
	/// </summary>
	[JsonProperty("banner", NullValueHandling = NullValueHandling.Ignore)]
	public string Banner { get; internal set; }

	/// <summary>
	///     Gets the guild's banner in url form.
	/// </summary>
	[JsonIgnore]
	public string BannerUrl
		=> !string.IsNullOrWhiteSpace(this.Banner) ? $"{DiscordDomain.GetDomain(CoreDomain.DiscordCdn).Url}{Endpoints.BANNERS}/{this.Id}/{this.Banner}" : null;

	/// <summary>
	///     Gets the guild banner in the requested CDN image format.
	/// </summary>
	/// <param name="format">The image format, or <see cref="MediaFormat.Auto" /> to choose automatically.</param>
	/// <param name="size">The optional image size, a power of two from 16 to 4096.</param>
	/// <returns>The image URL, or <see langword="null" /> if the image is not set.</returns>
	public string? GetBannerUrl(MediaFormat format, ushort? size = null)
		=> DiscordCdnImage.FromHash($"{Endpoints.BANNERS}/{this.Id.ToString(CultureInfo.InvariantCulture)}", this.Banner, format, size, supportsAnimation: true);

	/// <summary>
	///     Gets the guild description, when applicable.
	/// </summary>
	[JsonProperty("description", NullValueHandling = NullValueHandling.Ignore)]
	public string Description { get; internal set; }

	/// <summary>
	///     Gets a collection of this guild's features.
	/// </summary>
	[JsonProperty("features", NullValueHandling = NullValueHandling.Ignore)]
	public IReadOnlyList<string> Features { get; internal set; }

	/// <summary>
	///     Gets the guild's verification level.
	/// </summary>
	[JsonProperty("verification_level", NullValueHandling = NullValueHandling.Ignore)]
	public VerificationLevel VerificationLevel { get; internal set; }

	/// <summary>
	///     Gets vanity URL code for this guild, when applicable.
	/// </summary>
	[JsonProperty("vanity_url_code")]
	public string VanityUrlCode { get; internal set; }

	/// <summary>
	///     Gets the guild's welcome screen, when applicable.
	/// </summary>
	[JsonProperty("welcome_screen", NullValueHandling = NullValueHandling.Ignore)]
	public DiscordGuildWelcomeScreen WelcomeScreen { get; internal set; }

	/// <summary>
	///     Gets the guild nsfw status.
	/// </summary>
	[JsonProperty("nsfw", NullValueHandling = NullValueHandling.Ignore)]
	public bool IsNsfw { get; internal set; }

	/// <summary>
	///     Gets the guild nsfw level.
	/// </summary>
	[JsonProperty("nsfw_level", NullValueHandling = NullValueHandling.Ignore)]
	public NsfwLevel NsfwLevel { get; internal set; }
}
