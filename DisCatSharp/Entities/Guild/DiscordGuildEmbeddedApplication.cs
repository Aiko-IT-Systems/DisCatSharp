using DisCatSharp.Enums;
using DisCatSharp.Net.Abstractions;

using Newtonsoft.Json;

namespace DisCatSharp.Entities;

/// <summary>
///     Represents an installed application and its eligibility for the requested embedded surface.
/// </summary>
public sealed class DiscordGuildEmbeddedApplication : ObservableApiObject
{
	/// <summary>
	///     Gets the partial application and bot identity returned by Discord.
	/// </summary>
	[JsonProperty("application", Required = Required.Always)]
	public DiscordEmbeddedApplication Application { get; internal set; }

	/// <summary>
	///     Gets the application's eligibility in the context of this request.
	/// </summary>
	[JsonProperty("status", Required = Required.Always)]
	public DiscordGuildEmbeddedApplicationStatus Status { get; internal set; }
}

/// <summary>
///     Represents an installed application's eligibility for the requested embedded surface.
/// </summary>
public sealed class DiscordGuildEmbeddedApplicationStatus : ObservableApiObject
{
	/// <summary>
	///     Gets whether Discord reports that the application can run on the requested surface.
	/// </summary>
	[JsonProperty("supported", Required = Required.Always)]
	public bool Supported { get; internal set; }

	/// <summary>
	///     Gets the reason Discord supplied for an unsupported application, if any.
	/// </summary>
	[JsonProperty("reason")]
	public GuildEmbeddedApplicationUnsupportedReason? Reason { get; internal set; }
}
