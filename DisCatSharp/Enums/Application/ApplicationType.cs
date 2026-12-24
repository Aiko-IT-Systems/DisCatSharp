using DisCatSharp.Attributes;

namespace DisCatSharp.Enums;

/// <summary>
///     Represents the application type.
/// </summary>
public enum ApplicationType
{
	/// <summary>
	///     A game integrating with Discord through the legacy GameSDK or sold on the defunct game store.
	/// </summary>
	[DiscordDeprecated]
	DeprecatedGame = 1,

	/// <summary>
	///     A music service integrating with Discord.
	/// </summary>
	[DiscordDeprecated]
	Music = 2,

	/// <summary>
	/// 	A limited application used for ticketed event SKUs.
	/// </summary>
	[DiscordDeprecated]
	TicketedEvents = 3,

	/// <summary>
	/// 	A limited application used for creator monetization (e.g. role subscription) SKUs.
	/// </summary>
	CreatorMonetization = 4,

	/// <summary>
	/// 	A game integrating with Discord.
	/// </summary>
	Game = 5
}
