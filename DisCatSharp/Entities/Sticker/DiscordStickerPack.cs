using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.Enums;
using DisCatSharp.Net;

using Newtonsoft.Json;

namespace DisCatSharp.Entities;

/// <summary>
///     Represents a Discord sticker pack.
/// </summary>
public sealed class DiscordStickerPack : SnowflakeObject
{
	[JsonProperty("stickers")]
	internal List<DiscordSticker> StickersInternal = [];

	/// <summary>
	///     Initializes a new instance of the <see cref="DiscordStickerPack" /> class.
	/// </summary>
	internal DiscordStickerPack()
	{ }

	/// <summary>
	///     Gets the stickers contained in this pack.
	/// </summary>
	[JsonIgnore]
	public IReadOnlyList<DiscordSticker> Stickers => this.StickersInternal;

	/// <summary>
	///     Gets the name of this sticker pack.
	/// </summary>
	[JsonProperty("name")]
	public string Name { get; internal set; }

	/// <summary>
	///     Gets the sku id.
	/// </summary>
	[JsonProperty("sku_id")]
	public ulong SkuId { get; internal set; }

	/// <summary>
	///     Gets the Id of this pack's cover sticker.
	/// </summary>
	[JsonProperty("cover_sticker_id")]
	public ulong CoverStickerId { get; internal set; }

	/// <summary>
	///     Gets the pack's cover sticker.
	/// </summary>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	public Task<DiscordSticker> GetCoverStickerAsync(CancellationToken cancellationToken = default)
		=> this.Discord.ApiClient.GetStickerAsync(this.CoverStickerId, cancellationToken: cancellationToken);

	/// <summary>
	///     Gets the Id of this pack's banner.
	/// </summary>
	[JsonProperty("banner_asset_id")]
	public ulong BannerAssetId { get; internal set; }

	/// <summary>
	///     Gets the descriptions of this pack.
	/// </summary>
	[JsonProperty("description")]
	public string Description { get; internal set; }

	/// <summary>
	///     Gets the pack's banner url.
	/// </summary>
	[JsonIgnore]
	public string BannerUrl
		=> $"{DiscordDomain.GetDomain(CoreDomain.DiscordCdn).Url}{Endpoints.APP_ASSETS}{Endpoints.STICKER_APPLICATION}{Endpoints.STORE}/{this.BannerAssetId}.png?size=4096";

	/// <summary>
	///     Gets the sticker pack's store banner. Individual stickers use their native format instead.
	/// </summary>
	/// <param name="format">The image format, or <see cref="MediaFormat.Auto" /> for PNG.</param>
	/// <param name="size">The optional image size, a power of two from 16 to 4096.</param>
	/// <returns>The sticker pack banner URL.</returns>
	public string GetBannerUrl(MediaFormat format, ushort? size = 4096)
		=> DiscordCdnImage.Create($"{Endpoints.APP_ASSETS}{Endpoints.STICKER_APPLICATION}{Endpoints.STORE}/{this.BannerAssetId.ToString(CultureInfo.InvariantCulture)}", format, size);
}
