using System;
using System.Collections.Generic;
using System.Linq;

using Newtonsoft.Json;

namespace DisCatSharp.Entities;

/// <summary>
///     Represents a titled item within a <see cref="DiscordCollapsibleComponent" />.
/// </summary>
public sealed class DiscordCollapsibleItem
{
	/// <summary>
	///     Initializes an item for payload deserialization.
	/// </summary>
	[JsonConstructor]
	internal DiscordCollapsibleItem()
	{ }

	/// <summary>
	///     Constructs an item with the components shown when it expands.
	/// </summary>
	/// <param name="label">The item's title.</param>
	/// <param name="components">The action rows, sections, text displays, media galleries, files, or separators to show.</param>
	/// <param name="description">An optional description of the item.</param>
	/// <param name="expanded">Whether the item starts expanded. Discord defaults to collapsed.</param>
	public DiscordCollapsibleItem(string label, IEnumerable<ICollapsibleItemComponent> components, string? description = null, bool? expanded = null)
	{
		ArgumentNullException.ThrowIfNull(label);
		ArgumentNullException.ThrowIfNull(components);
		this.Label = label;
		this.Description = description;
		this.Expanded = expanded;
		this.Components = components
			.Select(component => component as DiscordComponent
				?? throw new ArgumentException("Each collapsible item child must be a Discord component.", nameof(components)))
			.ToList()
			.AsReadOnly();
	}

	/// <summary>
	///     Gets the item's title.
	/// </summary>
	[JsonProperty("label")]
	public string Label { get; internal set; } = string.Empty;

	/// <summary>
	///     Gets the optional description of the item.
	/// </summary>
	[JsonProperty("description", NullValueHandling = NullValueHandling.Ignore)]
	public string? Description { get; internal set; }

	/// <summary>
	///     Gets whether the item starts expanded. An omitted value defaults to collapsed.
	/// </summary>
	[JsonProperty("expanded", NullValueHandling = NullValueHandling.Ignore)]
	public bool? Expanded { get; internal set; }

	/// <summary>
	///     Gets the components shown when the item expands.
	/// </summary>
	[JsonProperty("components")]
	public IReadOnlyList<DiscordComponent> Components { get; internal set; } = [];
}
