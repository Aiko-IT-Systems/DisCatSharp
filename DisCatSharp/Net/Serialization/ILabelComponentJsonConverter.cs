using System;

using DisCatSharp.Entities;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DisCatSharp.Net.Serialization;

/// <summary>
///     Represents a label component json converter.
/// </summary>
internal sealed class ILabelComponentJsonConverter : JsonConverter
{
	/// <inheritdoc />
	public override bool CanWrite => false;

	/// <inheritdoc />
	public override bool CanConvert(Type objectType)
		=> typeof(ILabelComponent).IsAssignableFrom(objectType);

	/// <inheritdoc />
	public override object? ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
	{
		if (reader.TokenType == JsonToken.Null)
			return null;

		var component = JObject.Load(reader).ToObject<DiscordComponent>(serializer)!;
		return component as ILabelComponent ?? new UnknownLabelComponent
		{
			Type = component.Type,
			Id = component.Id,
			CustomId = component.CustomId
		};
	}

	/// <summary>
	///     Retains an inbound label child's common fields when its concrete model is unavailable.
	/// </summary>
	private sealed class UnknownLabelComponent : DiscordComponent, ILabelComponent;

	/// <inheritdoc />
	public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
		=> throw new NotImplementedException();
}
