using System;
using System.Collections.Generic;
using System.Linq;

using DisCatSharp.Enums;

using Newtonsoft.Json;

namespace DisCatSharp.Entities;

/// <summary>
///     Represents a Components V2 layout that expands or collapses groups of message components.
/// </summary>
public sealed class DiscordCollapsibleComponent : DiscordComponent
{
	/// <summary>
	///     Initializes a collapsible for payload deserialization.
	/// </summary>
	internal DiscordCollapsibleComponent()
	{
		this.Type = ComponentType.Collapsible;
	}

	/// <summary>
	///     Constructs a collapsible with the supplied items.
	/// </summary>
	/// <param name="items">The one to ten items displayed by the collapsible.</param>
	public DiscordCollapsibleComponent(IEnumerable<DiscordCollapsibleItem> items)
		: this()
	{
		ArgumentNullException.ThrowIfNull(items);
		var itemList = items.ToList();
		if (itemList.Count is < 1 or > 10)
			throw new ArgumentException("A collapsible must contain between 1 and 10 items.", nameof(items));
		if (itemList.Any(item => item is null))
			throw new ArgumentException("A collapsible cannot contain null items.", nameof(items));

		this.Items = itemList.AsReadOnly();
	}

	/// <summary>
	///     Gets the items displayed by the collapsible.
	/// </summary>
	[JsonProperty("items")]
	public IReadOnlyList<DiscordCollapsibleItem> Items { get; internal set; } = [];

	/// <summary>
	///     Assigns a component identifier.
	/// </summary>
	/// <param name="id">The identifier assigned by the application.</param>
	/// <returns>This collapsible.</returns>
	public DiscordCollapsibleComponent WithId(int id)
	{
		this.Id = id;
		return this;
	}

	/// <inheritdoc />
	public override IEnumerable<DiscordComponent> GetChildren()
		=> this.Items.SelectMany(item => item.Components);
}
