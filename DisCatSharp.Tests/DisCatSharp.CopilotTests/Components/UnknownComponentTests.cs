using System.Collections.Generic;
using System.Linq;

using DisCatSharp.Entities;
using DisCatSharp.Enums;
using DisCatSharp.Net.Serialization;

using Newtonsoft.Json.Linq;

using Xunit;

namespace DisCatSharp.Copilot.Tests.Components;

/// <summary>
///     Covers incoming component types that are newer than the running library.
/// </summary>
public class UnknownComponentTests
{
	/// <summary>
	///     Keeps the message, its known children, and the unknown accessory's common fields.
	/// </summary>
	[Fact]
	public void MessageKeepsSectionWithUnknownAccessoryAndChild()
	{
		var message = JObject.Parse("""
		                            {"id":"1","channel_id":"2","components":[{"type":17,"components":[
		                              {"type":9,"components":[{"type":9000},{"type":10,"content":"Keep me"}],
		                               "accessory":{"type":9001,"id":4,"custom_id":"future_accessory"}},
		                              {"type":9002,"id":5},
		                              {"type":10,"content":"After the section"}]}]}
		                            """).ToDiscordObject<DiscordMessage>();

		var container = Assert.IsType<DiscordContainerComponent>(Assert.Single(message.Components));
		var section = Assert.IsType<DiscordSectionComponent>(container.Components[0]);
		Assert.Equal("Keep me", Assert.Single(section.Components).Content);
		var accessory = Assert.IsType<DiscordSectionAccessory>(section.Accessory);
		Assert.Equal((ComponentType)9001, accessory.Type);
		Assert.Equal(4, accessory.Id);
		Assert.Equal("future_accessory", accessory.CustomId);
		Assert.Same(accessory, section.GetChildren().Last());
		Assert.Equal((ComponentType)9002, Assert.IsType<DiscordComponent>(container.Components[1]).Type);
		Assert.IsType<DiscordTextDisplayComponent>(container.Components[2]);
	}

	/// <summary>
	///     Uses label placement tags for known children and retains a metadata-only placeholder for unfamiliar ones.
	/// </summary>
	[Fact]
	public void LabelRetainsUnknownChildWithoutChangingKnownChildMapping()
	{
		var unknown = JObject.Parse("""{"type":18,"label":"Future","component":{"type":9003,"id":7,"custom_id":"future_input"}}""")
			.ToDiscordObject<DiscordComponent>();
		var label = Assert.IsType<DiscordLabelComponent>(unknown);
		var child = Assert.IsAssignableFrom<DiscordComponent>(label.Component);
		Assert.Equal((ComponentType)9003, label.SubComponentType);
		Assert.Equal(7, child.Id);
		Assert.Equal("future_input", child.CustomId);
		Assert.Same(child, Assert.Single(label.GetChildren()));

		var known = JObject.Parse("""{"type":18,"label":"Known","component":{"type":4,"custom_id":"input","style":1}}""")
			.ToDiscordObject<DiscordComponent>();
		Assert.IsType<DiscordTextInputComponent>(Assert.IsType<DiscordLabelComponent>(known).Component);
	}

	/// <summary>
	///     Skips future menu entries on read, including groups with no recognized actions.
	/// </summary>
	[Fact]
	public void OverflowMenuRetainsRecognizedItemsAcrossUnknownChildren()
	{
		var menu = Assert.IsType<DiscordOverflowMenuComponent>(JObject.Parse("""
		                                                                     {"type":25,"groups":[
		                                                                       {"label":"Future","components":[{"type":9004}]},
		                                                                       {"label":"Mixed","components":[
		                                                                         {"type":9004},{"type":26,"style":1,"label":"Keep","custom_id":"keep"}]}]}
		                                                                     """).ToDiscordObject<DiscordComponent>());

		Assert.Equal("Future", menu.Groups[0].Label);
		Assert.Empty(menu.Groups[0].Components);
		Assert.Equal("keep", Assert.Single(menu.Groups[1].Components).CustomId);
		Assert.True(Assert.IsAssignableFrom<IList<DiscordMenuActionItemComponent>>(menu.Groups[1].Components).IsReadOnly);
	}
}
