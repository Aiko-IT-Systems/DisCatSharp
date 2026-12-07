using DisCatSharp.Entities;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Xunit;

namespace DisCatSharp.Copilot.Tests.Components;

/// <summary>
///     Covers the experimental picker wire shape and typed modal submissions.
/// </summary>
public class ColorPickerTests
{
	/// <summary>
	///     Verifies a modal sends a Label-wrapped picker with its numeric RGB default.
	/// </summary>
	[Fact]
	public void ColorPicker_ModalSerializesRequiredAndDefault()
	{
		var label = new DiscordLabelComponent("Banner").WithColorPickerComponent(
			new DiscordColorPickerComponent("banner", required: false, defaultColor: new DiscordColor(0x5865F2)).WithId(42));
		var modal = new DiscordInteractionModalBuilder("Team setup", "team-setup").AddLabelComponent(label);
		var json = JArray.FromObject(modal.Components!);
		var field = json[0]!["component"]!;
		Assert.Equal(18, (int)json[0]!["type"]!);
		Assert.Equal(28, (int)field["type"]!);
		Assert.Equal(42, (int)field["id"]!);
		Assert.Equal("banner", (string)field["custom_id"]!);
		Assert.False((bool)field["required"]!);
		Assert.Equal(0x5865F2, (int)field["default"]!);
		Assert.Null(field["value"]);
	}

	/// <summary>
	///     Verifies omitted configuration stays absent instead of defaulting a picker to black.
	/// </summary>
	[Fact]
	public void ColorPicker_OmitsUnspecifiedOptions()
	{
		var field = JObject.FromObject(new DiscordColorPickerComponent("accent"));
		Assert.Null(field["required"]);
		Assert.Null(field["default"]);
		Assert.Null(field["value"]);
	}

	/// <summary>
	///     Verifies typed modal submissions distinguish black, nonzero RGB and no selection.
	/// </summary>
	[Theory]
	[InlineData("0", 0)]
	[InlineData("5793266", 0x5865F2)]
	[InlineData("null", null)]
	public void ColorPicker_DeserializesSubmittedColor(string valueJson, int? expected)
	{
		var json = $$"""
			{"components":[{"type":18,"id":2,"component":{"type":28,"id":3,"custom_id":"accent","value":{{valueJson}} } } ] }
			""";
		var data = JsonConvert.DeserializeObject<DiscordInteractionData>(json)!;
		var label = Assert.IsType<DiscordLabelComponent>(Assert.Single(data.ModalComponents));
		var field = Assert.IsType<DiscordColorPickerComponent>(label.Component);
		Assert.Equal("accent", field.CustomId);
		Assert.Equal(3, field.Id);
		Assert.Equal(expected, field.Value?.Value);
		Assert.Null(field.Default);
	}
}
