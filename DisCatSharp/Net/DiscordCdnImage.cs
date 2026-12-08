using System;
using System.Globalization;
using System.Numerics;

using DisCatSharp.Enums;

namespace DisCatSharp.Net;

/// <summary>
///     Formats URLs for Discord CDN endpoints that allow the caller to choose an image format.
/// </summary>
internal static class DiscordCdnImage
{
	/// <summary>
	///     Builds a URL for a hash-based CDN image, if the CDN image exists.
	/// </summary>
	/// <param name="path">The endpoint and IDs before the image hash, beginning with a slash.</param>
	/// <param name="hash">The Discord image hash, or null or empty if the image is not set.</param>
	/// <param name="format">The image format to request.</param>
	/// <param name="size">The optional CDN image size.</param>
	/// <param name="supportsAnimation">Whether the endpoint serves animated images.</param>
	/// <returns>The URL, or null if the image hash is absent.</returns>
	internal static string? FromHash(string path, string? hash, MediaFormat format, ushort? size, bool supportsAnimation = false)
		=> string.IsNullOrWhiteSpace(hash)
			? null
			: Create($"{path}/{hash}", format, size, supportsAnimation, isAnimated: supportsAnimation && hash.StartsWith("a_", StringComparison.Ordinal));

	/// <summary>
	///     Builds a URL for a CDN image with an explicit format and optional size and animation query parameters.
	/// </summary>
	/// <param name="path">The complete image path, beginning with a slash and without an extension.</param>
	/// <param name="format">The image format to request. Auto chooses GIF for animated images and PNG otherwise.</param>
	/// <param name="size">The optional CDN image size, a power of two from 16 to 4096.</param>
	/// <param name="supportsAnimation">Whether the endpoint supports GIF and animated WebP or AVIF.</param>
	/// <param name="isAnimated">Whether the specific image is animated.</param>
	/// <returns>The URL of the CDN image.</returns>
	/// <exception cref="ArgumentOutOfRangeException">The format or size is not supported on this endpoint.</exception>
	internal static string Create(string path, MediaFormat format, ushort? size, bool supportsAnimation = false, bool isAnimated = false)
	{
		if (size is { } pixels && (pixels is < 16 or > 4096 || !BitOperations.IsPow2((uint)pixels)))
			throw new ArgumentOutOfRangeException(nameof(size));

		var extension = format switch
		{
			MediaFormat.Jpeg => "jpg",
			MediaFormat.Png => "png",
			MediaFormat.WebP => "webp",
			MediaFormat.Avif => "avif",
			MediaFormat.Gif when supportsAnimation => "gif",
			MediaFormat.Auto => supportsAnimation && isAnimated ? "gif" : "png",
			_ => throw new ArgumentOutOfRangeException(nameof(format))
		};

		var query = size is { } value ? $"?size={value.ToString(CultureInfo.InvariantCulture)}" : string.Empty;
		if (supportsAnimation && isAnimated && format is MediaFormat.WebP or MediaFormat.Avif)
			query += size.HasValue ? "&animated=true" : "?animated=true";

		return $"{DiscordDomain.GetDomain(CoreDomain.DiscordCdn).Url}{path}.{extension}{query}";
	}
}
