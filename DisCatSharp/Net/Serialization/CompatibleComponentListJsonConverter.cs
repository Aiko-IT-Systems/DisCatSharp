using System;
using System.Collections.Generic;
using System.Linq;

using DisCatSharp.Entities;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DisCatSharp.Net.Serialization;

/// <summary>
///     Reads a concrete component list without failing on future child types that the public collection cannot represent.
/// </summary>
/// <typeparam name="TComponent">The component type exposed by the receiving collection.</typeparam>
internal sealed class CompatibleComponentListJsonConverter<TComponent> : JsonConverter where TComponent : DiscordComponent
{
	/// <inheritdoc />
	public override bool CanWrite => false;

	/// <inheritdoc />
	public override bool CanConvert(Type objectType)
		=> objectType.IsAssignableFrom(typeof(List<TComponent>));

	/// <inheritdoc />
	public override object? ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
	{
		if (reader.TokenType is JsonToken.Null)
			return existingValue;

		var components = JArray.Load(reader).Select(item => item.ToObject<DiscordComponent>(serializer)).OfType<TComponent>().ToList();
		return objectType == typeof(IReadOnlyList<TComponent>) ? components.AsReadOnly() : components;
	}

	/// <inheritdoc />
	public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
		=> throw new NotImplementedException();
}
