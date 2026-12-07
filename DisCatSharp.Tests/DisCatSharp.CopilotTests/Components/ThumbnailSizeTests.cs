using DisCatSharp.Entities;
using DisCatSharp.Enums;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Xunit;

namespace DisCatSharp.Copilot.Tests.Components;

/// <summary>
///     Covers thumbnail sizing on the section accessory wire shape.
/// </summary>
public class ThumbnailSizeTests
{
	/// <summary>
	///     Verifies each requested size serializes as an integer on the accessory and reads back through the component converter.
	/// </summary>
	[Theory]
	[InlineData(ThumbnailSize.LargeResponsive, 0)]
	[InlineData(ThumbnailSize.Large, 1)]
	[InlineData(ThumbnailSize.MediumResponsive, 2)]
	[InlineData(ThumbnailSize.Medium, 3)]
	[InlineData(ThumbnailSize.Small, 4)]
	public void ThumbnailSize_RoundTripsOnSectionAccessory(ThumbnailSize size, int expected)
	{
		var section = new DiscordSectionComponent([new("Hello")])
			.WithThumbnailComponent("https://example.com/image.png", "Alt text", true, size);
		var payload = JObject.FromObject(new DiscordSectionComponent(section));
		var accessory = Assert.IsType<JObject>(payload["accessory"]);
		Assert.Equal(11, (int)accessory["type"]!);
		var sizeValue = Assert.IsType<JValue>(accessory["size"]);
		Assert.Equal(JTokenType.Integer, sizeValue.Type);
		Assert.Equal(expected, (int)sizeValue);
		Assert.Null(accessory["media"]!["size"]);
		Assert.Equal("Alt text", (string?)accessory["description"]);
		Assert.True((bool)accessory["spoiler"]!);

		var result = Assert.IsType<DiscordSectionComponent>(JsonConvert.DeserializeObject<DiscordComponent>(payload.ToString()));
		Assert.Equal(size, Assert.IsType<DiscordThumbnailComponent>(result.Accessory).Size);
	}

	/// <summary>
	///     Verifies the original builder leaves size absent rather than sending the zero-valued enum member.
	/// </summary>
	[Fact]
	public void ThumbnailSize_OriginalOverloadOmitsSize()
	{
		var section = new DiscordSectionComponent([new("Hello")])
			.WithThumbnailComponent("https://example.com/image.png", null, true);
		var payload = JObject.FromObject(section);
		Assert.Null(payload["accessory"]!["size"]);
		var result = Assert.IsType<DiscordSectionComponent>(JsonConvert.DeserializeObject<DiscordComponent>(payload.ToString()));
		Assert.Null(Assert.IsType<DiscordThumbnailComponent>(result.Accessory).Size);
	}
}
