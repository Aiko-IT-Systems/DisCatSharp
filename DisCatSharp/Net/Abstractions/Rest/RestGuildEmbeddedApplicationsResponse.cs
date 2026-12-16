using System.Collections.Generic;

using DisCatSharp.Entities;

using Newtonsoft.Json;

namespace DisCatSharp.Net.Abstractions;

/// <summary>
///     Represents the response envelope for the guild embedded applications list.
/// </summary>
internal sealed class RestGuildEmbeddedApplicationsResponse : ObservableApiObject
{
	/// <summary>
	///     Gets the applications Discord included in the guild response.
	/// </summary>
	[JsonProperty("items", Required = Required.Always)]
	public List<DiscordGuildEmbeddedApplication> Items { get; set; }
}
