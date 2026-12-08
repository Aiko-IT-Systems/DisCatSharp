using System;

using DisCatSharp.Entities;
using DisCatSharp.Net.Abstractions;

using Xunit;

namespace DisCatSharp.Copilot.Tests.Utilities;

/// <summary>
///     Exercises opt-in image formats on Discord CDN entity helpers.
/// </summary>
public class DiscordCdnImageTests
{
	/// <summary>
	///     Requests guild assets without changing the existing GIF and PNG defaults.
	/// </summary>
	[Fact]
	public void GuildImagesSupportAvifAndPreserveDefaultUrls()
	{
		var guild = new DiscordGuild
		{
			Id = 12,
			IconHash = "a_icon",
			BannerHash = "a_banner",
			SplashHash = "splash",
			DiscoverySplashHash = "discovery"
		};

		AssertUrl("/icons/12/a_icon.avif?size=4096&animated=true", guild.GetIconUrl(MediaFormat.Avif, 4096));
		AssertUrl("/banners/12/a_banner.webp?animated=true", guild.GetBannerUrl(MediaFormat.WebP));
		AssertUrl("/splashes/12/splash.avif?size=1024", guild.GetSplashUrl(MediaFormat.Avif));
		AssertUrl("/discovery-splashes/12/discovery.avif?size=1024", guild.GetDiscoverySplashUrl(MediaFormat.Avif));
		AssertUrl("/icons/12/a_icon.gif?size=1024", guild.IconUrl);
		AssertUrl("/splashes/12/splash.png?size=1024", guild.SplashUrl);
		Assert.Null(new DiscordGuild().GetBannerUrl(MediaFormat.Avif));
	}

	/// <summary>
	///     Uses the guild-specific asset when present, then falls back to the global user asset.
	/// </summary>
	[Fact]
	public void MemberAvatarAndBannerKeepGuildAndUserFallbacks()
	{
		var user = new DiscordUser { Id = 34, AvatarHash = "avatar", BannerHash = "a_global" };
		var member = new DiscordMember(user) { GuildId = 12, GuildAvatarHash = "a_local", GuildBannerHash = "local" };

		AssertUrl("/guilds/12/users/34/avatars/a_local.avif?size=1024&animated=true", member.GetGuildAvatarUrl(MediaFormat.Avif));
		AssertUrl("/guilds/12/users/34/banners/local.avif?size=1024", member.GetGuildBannerUrl(MediaFormat.Avif));

		member.GuildAvatarHash = null;
		member.GuildBannerHash = null;
		AssertUrl("/avatars/34/avatar.avif?size=4096", member.GetGuildAvatarUrl(MediaFormat.Avif, 4096));
		AssertUrl("/banners/34/a_global.avif?size=1024&animated=true", member.GetGuildBannerUrl(MediaFormat.Avif));
	}

	/// <summary>
	///     Preserves the custom emoji default and sets animation for WebP and AVIF only.
	/// </summary>
	[Fact]
	public void CustomEmojiAddsAnimationOnlyToAnimatedFormats()
	{
		var emoji = new DiscordEmoji { Id = 56, IsAnimated = true };

		AssertUrl("/emojis/56.avif?animated=true", emoji.GetUrl(MediaFormat.Avif));
		AssertUrl("/emojis/56.webp?size=128&animated=true", emoji.GetUrl(MediaFormat.WebP, 128));
		AssertUrl("/emojis/56.jpg", emoji.GetUrl(MediaFormat.Jpeg));
		Assert.Equal(emoji.Url, emoji.GetUrl(MediaFormat.Auto));
		emoji.IsAnimated = false;
		AssertUrl("/emojis/56.avif", emoji.GetUrl(MediaFormat.Avif));
		Assert.Throws<InvalidOperationException>(() => new DiscordEmoji().GetUrl(MediaFormat.Avif));
	}

	/// <summary>
	///     Keeps static endpoints on their supported formats and does not infer animation from a hash.
	/// </summary>
	[Fact]
	public void StaticAssetsUseTheirOwnCdnPaths()
	{
		var application = new DiscordApplication { Id = 12, IconHash = "a_icon", CoverImageHash = "cover" };
		var asset = new DiscordApplicationAsset { Application = application, Id = "34" };
		var role = new DiscordRole { Id = 56, IconHash = "role" };
		var scheduledEvent = new DiscordScheduledEvent { Id = 78, CoverImageHash = "event" };
		var pack = new DiscordStickerPack { BannerAssetId = 90 };

		AssertUrl("/app-icons/12/a_icon.avif?size=1024", application.GetIconUrl(MediaFormat.Avif));
		AssertUrl("/app-icons/12/cover.avif?size=1024", application.GetCoverImageUrl(MediaFormat.Avif));
		AssertUrl("/app-assets/12/34.avif", asset.GetUrl(MediaFormat.Avif).AbsoluteUri);
		AssertUrl("/role-icons/56/role.avif?size=64", role.GetIconUrl(MediaFormat.Avif));
		AssertUrl("/guild-events/78/event.avif", scheduledEvent.GetCoverImageUrl(MediaFormat.Avif));
		AssertUrl("/app-assets/710982414301790216/store/90.avif?size=4096", pack.GetBannerUrl(MediaFormat.Avif));
		Assert.Throws<ArgumentOutOfRangeException>(() => application.GetIconUrl(MediaFormat.Gif));
		Assert.Throws<ArgumentOutOfRangeException>(() => role.GetIconUrl(MediaFormat.Mp3));
		Assert.Throws<ArgumentOutOfRangeException>(() => role.GetIconUrl(MediaFormat.Avif, 48));
	}

	/// <summary>
	///     Keeps the application icon, invite cover, and bot profile artwork distinct.
	/// </summary>
	[Fact]
	public void ApplicationMapsBotSeparatelyFromItsOwnArtwork()
	{
		var transport = new TransportApplication
		{
			Id = 12,
			IconHash = "icon",
			CoverImageHash = "invite",
			Owner = new TransportUser { Id = 34 },
			Bot = new TransportUser { Id = 56, AvatarHash = "a_avatar", BannerHash = "banner", IsBot = true }
		};
		var application = new DiscordApplication(transport);
		var bot = Assert.IsType<DiscordUser>(application.Bot);

		AssertUrl("/app-icons/12/icon.avif?size=1024", application.GetIconUrl(MediaFormat.Avif));
		AssertUrl("/app-icons/12/invite.avif?size=1024", application.GetCoverImageUrl(MediaFormat.Avif));
		AssertUrl("/app-icons/12/invite.png?size=1024", application.CoverImageUrl);
		AssertUrl("/avatars/56/a_avatar.avif?size=1024&animated=true", bot.GetAvatarUrl(MediaFormat.Avif));
		AssertUrl("/banners/56/banner.avif?size=4096", bot.GetBannerUrl(MediaFormat.Avif));

		transport.Bot = null;
		Assert.Null(new DiscordApplication(transport).Bot);
	}

	/// <summary>
	///     Requests the native sticker format on the supported host without guessing a conversion.
	/// </summary>
	/// <param name="format">The format Discord reports for the sticker.</param>
	/// <param name="extension">The extension for that format.</param>
	/// <param name="host">The host serving the sticker.</param>
	[Theory]
	[InlineData(StickerFormat.Png, "png", "cdn.discordapp.com")]
	[InlineData(StickerFormat.Apng, "png", "cdn.discordapp.com")]
	[InlineData(StickerFormat.Lottie, "json", "cdn.discordapp.com")]
	[InlineData(StickerFormat.Gif, "gif", "media.discordapp.net")]
	public void StickerUrlsUseTheNativeFormat(StickerFormat format, string extension, string host)
	{
		var sticker = new DiscordSticker { Id = 78, FormatType = format };

		Assert.True(sticker.TryGetUrl(format, out var url));
		AssertUrl($"/stickers/78.{extension}", url);
		Assert.Equal(host, new Uri(url!).Host);
		Assert.Equal(sticker.Url, url);
		Assert.False(sticker.TryGetUrl(format is StickerFormat.Png ? StickerFormat.Apng : StickerFormat.Png, out url));
		Assert.Null(url);
	}

	/// <summary>
	///     Ensures the formatted CDN URI has the correct path and query.
	/// </summary>
	/// <param name="expected">The expected path and query, including the leading slash.</param>
	/// <param name="url">The URI to inspect.</param>
	private static void AssertUrl(string expected, string? url)
		=> Assert.Equal(expected, new Uri(Assert.IsType<string>(url)).PathAndQuery);
}
