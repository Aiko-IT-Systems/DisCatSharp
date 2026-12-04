using Newtonsoft.Json;

namespace DisCatSharp.Entities;

/// <summary>
///     Represents the age restriction state for a Discord application.
/// </summary>
public sealed class DiscordApplicationAgeRestriction
{
	/// <summary>
	///     Gets the age restriction status reported by Discord.
	/// </summary>
	[JsonProperty("status", NullValueHandling = NullValueHandling.Ignore)]
	public string? Status { get; internal set; }

	/// <summary>
	///     Gets whether the application was age restricted by Discord.
	/// </summary>
	[JsonProperty("restricted_by_discord", NullValueHandling = NullValueHandling.Ignore)]
	public bool? RestrictedByDiscord { get; internal set; }

	/// <summary>
	///     Gets whether the application was age restricted by its developer.
	/// </summary>
	[JsonProperty("restricted_by_developer", NullValueHandling = NullValueHandling.Ignore)]
	public bool? RestrictedByDeveloper { get; internal set; }
}
