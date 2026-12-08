using System;
using System.IO;

using DisCatSharp.Entities;

using Xunit;

namespace DisCatSharp.Copilot.Tests.Utilities;

/// <summary>
///     Covers AVIF data URIs and Discord CDN URLs without network requests.
/// </summary>
public class AvifMediaTests
{
	/// <summary>
	///     Recognizes still, animated, and compatible AVIF brands in file-type boxes.
	/// </summary>
	/// <param name="header">A hexadecimal ISO BMFF file-type box.</param>
	[Theory]
	[InlineData("00000018667479706176696600000000617669666D696631")]
	[InlineData("00000018667479706176697300000000617669736D736631")]
	[InlineData("00000018667479706D696631000000006D69663161766966")]
	[InlineData("000000016674797000000000000000186176696600000000")]
	public void MediaToolRecognizesAvifBrands(string header)
	{
		var bytes = Convert.FromHexString(header);
		using var media = new MediaTool(new MemoryStream(bytes));
		Assert.Equal(MediaFormat.Avif, media.GetFormat());
		Assert.Equal($"data:image/avif;base64,{Convert.ToBase64String(bytes)}", media.GetBase64());
	}

	/// <summary>
	///     Rejects non-AVIF containers and does not read brands outside the file-type box.
	/// </summary>
	/// <param name="header">A hexadecimal header without a valid AVIF brand.</param>
	[Theory]
	[InlineData("000000146674797068656963000000006D696631")]
	[InlineData("00000018667479706176696600000000")]
	[InlineData("00000010667479706D6966310000000061766966")]
	[InlineData("000000016674797000000000")]
	public void MediaToolRejectsInvalidAvifHeaders(string header)
	{
		using var media = new MediaTool(new MemoryStream(Convert.FromHexString(header)));
		Assert.Throws<InvalidDataException>(() => media.GetFormat());
		Assert.Throws<InvalidDataException>(() => media.GetFormat());
	}

	/// <summary>
	///     Requests AVIF, adding the animation flag only for an animated avatar hash.
	/// </summary>
	/// <param name="hash">The avatar hash provided by Discord.</param>
	/// <param name="query">The expected CDN query string.</param>
	[Theory]
	[InlineData("avatar", "?size=256")]
	[InlineData("a_avatar", "?size=256&animated=true")]
	public void UserAvatarUsesAvif(string hash, string query)
	{
		var user = new DiscordUser { Id = 42, AvatarHash = hash };

		var url = new Uri(user.GetAvatarUrl(MediaFormat.Avif, 256));

		Assert.Equal($"/avatars/42/{hash}.avif", url.AbsolutePath);
		Assert.Equal(query, url.Query);
	}

	/// <summary>
	///     Uses the PNG default avatar when there is no custom avatar to request as AVIF.
	/// </summary>
	[Fact]
	public void UserWithoutAvatarFallsBackToDefaultPng()
	{
		var user = new DiscordUser { Id = 1UL << 22, Discriminator = "0" };

		Assert.Equal(user.DefaultAvatarUrl, user.GetAvatarUrl(MediaFormat.Avif));
		Assert.Equal("/embed/avatars/1.png", new Uri(user.DefaultAvatarUrl).AbsolutePath);
	}

	/// <summary>
	///     Uses the application cover hash, not the icon hash, for the AVIF URL.
	/// </summary>
	[Fact]
	public void ApplicationCoverUsesAvif()
	{
		var application = new DiscordApplication { Id = 42, IconHash = "icon", CoverImageHash = "cover" };

		var url = new Uri(Assert.IsType<string>(application.GetAvatarUrl(MediaFormat.Avif, 512)));

		Assert.Equal("/app-icons/42/cover.avif", url.AbsolutePath);
		Assert.Equal("?size=512", url.Query);
		Assert.EndsWith("/app-icons/42/cover.png?size=1024", application.CoverImageUrl);

		application.CoverImageHash = null;
		Assert.Null(application.GetAvatarUrl(MediaFormat.Avif));
	}
}
