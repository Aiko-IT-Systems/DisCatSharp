using System;

using DisCatSharp.Enums;

using Newtonsoft.Json;

namespace DisCatSharp.Entities;

/// <summary>
///     Represents an experimental color picker inside a modal label.
/// </summary>
public sealed class DiscordColorPickerComponent : DiscordComponent, ILabelComponent
{
	/// <summary>
	///     Gets the identifier returned with this input on submission.
	/// </summary>
	[JsonProperty("custom_id", NullValueHandling = NullValueHandling.Ignore)]
	public override string? CustomId { get; internal set; }

	/// <summary>
	///     Gets whether a color must be selected before the modal can be submitted.
	/// </summary>
	[JsonProperty("required", NullValueHandling = NullValueHandling.Ignore)]
	public bool? Required { get; internal set; }

	/// <summary>
	///     Gets the color preselected when the modal opens.
	/// </summary>
	[JsonIgnore]
	public DiscordColor? Default => this.DefaultRgb is int rgb ? new DiscordColor(rgb) : null;

	/// <summary>
	///     Gets the submitted color, or null if no color was selected.
	/// </summary>
	[JsonIgnore]
	public DiscordColor? Value => this.ValueRgb is int rgb ? new DiscordColor(rgb) : null;

	/// <summary>
	///     Stores the 24-bit RGB default sent on the wire.
	/// </summary>
	[JsonProperty("default", NullValueHandling = NullValueHandling.Ignore)]
	private int? DefaultRgb { get; set; }

	/// <summary>
	///     Stores the 24-bit RGB value returned on submission, preserving null and black separately.
	/// </summary>
	[JsonProperty("value", NullValueHandling = NullValueHandling.Ignore)]
	private int? ValueRgb { get; set; }

	/// <summary>
	///     Creates a color picker to attach to a modal label.
	/// </summary>
	/// <param name="customId">The developer-defined input identifier. A random identifier is generated if omitted.</param>
	/// <param name="required">Whether a selection is required. Omit to use Discord's default.</param>
	/// <param name="defaultColor">The optional preselected 24-bit RGB color.</param>
	/// <exception cref="ArgumentException">The custom ID is empty or longer than 100 characters.</exception>
	/// <exception cref="ArgumentOutOfRangeException">The default is outside the 24-bit RGB range.</exception>
	public DiscordColorPickerComponent(string? customId = null, bool? required = null, DiscordColor? defaultColor = null)
		: this()
	{
		if (customId is { Length: 0 or > 100 })
			throw new ArgumentException("Custom ID must be between 1 and 100 characters.", nameof(customId));

		if (defaultColor?.Value is < 0 or > 0xFFFFFF)
			throw new ArgumentOutOfRangeException(nameof(defaultColor));

		this.CustomId = customId ?? Guid.NewGuid().ToString();
		this.Required = required;
		this.DefaultRgb = defaultColor?.Value;
	}

	/// <summary>
	///     Creates an empty picker for deserialization without generating a custom ID.
	/// </summary>
	internal DiscordColorPickerComponent()
	{
		this.Type = ComponentType.ColorPicker;
	}

	/// <summary>
	///     Assigns a numeric component identifier within the modal.
	/// </summary>
	/// <param name="id">The identifier to assign.</param>
	/// <returns>This picker.</returns>
	public DiscordColorPickerComponent WithId(int id)
	{
		this.Id = id;
		return this;
	}
}
