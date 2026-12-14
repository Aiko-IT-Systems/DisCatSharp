using Newtonsoft.Json;

namespace DisCatSharp.Entities;

/// <summary>
///     Represents the effective age-restriction status of a Discord application and whether Discord or the developer applied it.
/// </summary>
public sealed class DiscordApplicationAgeRestriction
{
	/// <summary>
	///     Gets the status reported by Discord, or <see langword="null" /> when the response does not provide it.
	/// </summary>
	/// <remarks>
	///     Known values are <c>EVERYONE</c> (no app age restriction) and <c>ADULT</c> (age-restricted to adults).
	///     Other values are preserved as returned. Do not treat an unknown or missing status as unrestricted.
	/// </remarks>
	[JsonProperty("status", NullValueHandling = NullValueHandling.Ignore)]
	public string? Status { get; internal set; }

	/// <summary>
	///     Gets whether Discord applied an age restriction, or <see langword="null" /> when it does not report that source.
	///     Editing developer labels does not remove a restriction applied by Discord.
	/// </summary>
	[JsonProperty("restricted_by_discord", NullValueHandling = NullValueHandling.Ignore)]
	public bool? RestrictedByDiscord { get; internal set; }

	/// <summary>
	///     Gets whether the developer applied an age restriction, or <see langword="null" /> when Discord does not report that source.
	/// </summary>
	[JsonProperty("restricted_by_developer", NullValueHandling = NullValueHandling.Ignore)]
	public bool? RestrictedByDeveloper { get; internal set; }
}
