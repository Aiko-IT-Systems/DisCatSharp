using System;
using System.Collections.Generic;
using System.Linq;

using DisCatSharp.Enums;
using DisCatSharp.Net.Serialization;

using Newtonsoft.Json;

namespace DisCatSharp.Entities;

/// <summary>
///     Represents a section component.
/// </summary>
public sealed class DiscordSectionComponent : DiscordComponent, ICollapsibleItemComponent
{
	/// <summary>
	///     Constructs a new <see cref="DiscordSectionComponent" />.
	/// </summary>
	public DiscordSectionComponent()
	{
		this.Type = ComponentType.Section;
	}

	/// <summary>
	///     Constructs a new section component based on another section component.
	/// </summary>
	/// <param name="other">The section component to copy.</param>
	public DiscordSectionComponent(DiscordSectionComponent other)
		: this()
	{
		this.Components = other.Components;
		this.Accessory = other.Accessory;
		this.Id = other.Id;
	}

	/// <summary>
	///     Constructs a new section component field with the specified options.
	/// </summary>
	/// <param name="components">The section components. Max of <c>3</c>.</param>
	public DiscordSectionComponent(IEnumerable<DiscordTextDisplayComponent> components)
		: this()
	{
		var comps = components.ToList();
		if (comps.Count > 3)
			throw new ArgumentException("You can only have up to 3 components in a section.");

		this.Components = [.. comps];
	}

	/// <summary>
	///     The components for the section.
	/// </summary>
	[JsonProperty("components", NullValueHandling = NullValueHandling.Ignore)]
	[JsonConverter(typeof(CompatibleComponentListJsonConverter<DiscordTextDisplayComponent>))]
	public List<DiscordTextDisplayComponent> Components { get; internal set; } = [];

	/// <summary>
	///     The accessory for the section.
	///     Can be a <see cref="DiscordThumbnailComponent" />, <see cref="DiscordButtonComponent" />, or <see cref="DiscordOverflowMenuComponent" />.
	///     Unrecognized inbound accessories are represented by their base <see cref="DiscordSectionAccessory" />.
	/// </summary>
	[JsonProperty("accessory", NullValueHandling = NullValueHandling.Ignore)]
	public DiscordSectionAccessory Accessory { get; internal set; }

	/// <inheritdoc/>
	public override IEnumerable<DiscordComponent> GetChildren()
	{
		foreach (var comp in this.Components)
			yield return comp;
		if (this.Accessory is not null)
			yield return this.Accessory;
	}

	/// <summary>
	///     Adds a thumbnail component to the section as accessory.
	/// </summary>
	/// <param name="url">The thumbnail url.</param>
	/// <param name="description">The description of the thumbnail.</param>
	/// <param name="spoiler">Whether this thumbnail should be marked as spoiler.</param>
	/// <param name="size">The requested thumbnail display size.</param>
	/// <returns>The current <see cref="DiscordSectionComponent" />.</returns>
	public DiscordSectionComponent WithThumbnailComponent(string url, string? description = null, bool? spoiler = null, ThumbnailSize? size = null)
	{
		this.Accessory = new DiscordThumbnailComponent(url, description, spoiler, size);
		return this;
	}

	/// <summary>
	///     Adds a button component to the section as accessory.
	/// </summary>
	/// <param name="button">The button to add.</param>
	/// <returns>The current <see cref="DiscordSectionComponent" />.</returns>
	public DiscordSectionComponent WithButtonComponent(DiscordBaseButtonComponent button)
	{
		this.Accessory = button;
		return this;
	}

	/// <summary>
	///     Adds an overflow menu to the section as its accessory.
	/// </summary>
	/// <param name="menu">The overflow menu to add.</param>
	/// <returns>The current <see cref="DiscordSectionComponent" />.</returns>
	public DiscordSectionComponent WithOverflowMenuComponent(DiscordOverflowMenuComponent menu)
	{
		this.Accessory = menu;
		return this;
	}

	/// <summary>
	///     Assigns a unique id to this component.
	/// </summary>
	/// <param name="id">The id to assign.</param>
	public DiscordSectionComponent WithId(int id)
	{
		this.Id = id;
		return this;
	}

	/// <summary>
	///     Adds a text display components to the section.
	/// </summary>
	/// <param name="component">The component to add.</param>
	/// <exception cref="ArgumentException">Thrown if the number of components exceeds 3.</exception>
	public DiscordSectionComponent AddTextDisplayComponent(DiscordTextDisplayComponent component)
	{
		if (this.Components.Count >= 3)
			throw new ArgumentException("You can only have up to 3 components in a section.");

		this.Components.Add(component);
		return this;
	}

	/// <summary>
	///     Adds multiple text display components to the section.
	/// </summary>
	/// <param name="components">The components to add.</param>
	/// <exception cref="ArgumentException">Thrown if the number of components exceeds 3.</exception>
	public DiscordSectionComponent AddTextDisplayComponents(IEnumerable<DiscordTextDisplayComponent> components)
	{
		if (this.Components.Count >= 3)
			throw new ArgumentException("You can only have up to 3 components in a section.");

		this.Components.AddRange(components);
		return this;
	}
}
