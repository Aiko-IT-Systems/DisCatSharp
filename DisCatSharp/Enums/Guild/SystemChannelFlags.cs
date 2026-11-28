using System;

using DisCatSharp.Attributes;

namespace DisCatSharp.Enums;

/// <summary>
///     Represents a system channel flags extension.
/// </summary>
public static class SystemChannelFlagsExtension
{
	/// <summary>
	///     Calculates whether these system channel flags contain a specific flag.
	/// </summary>
	/// <param name="baseFlags">The existing flags.</param>
	/// <param name="flag">The flag to search for.</param>
	/// <returns></returns>
	public static bool HasSystemChannelFlag(this SystemChannelFlags baseFlags, SystemChannelFlags flag)
		=> (baseFlags & flag) == flag;

	/// <inheritdoc cref="HasSystemChannelFlag(SystemChannelFlags, SystemChannelFlags)" />
	public static bool HasSystemChannelFlag(this SystemChannelFlags? baseFlags, SystemChannelFlags flag)
		=> baseFlags.HasValue && (baseFlags & flag) == flag;
}

/// <summary>
///     Represents settings for a guild's system channel.
/// </summary>
[Flags]
public enum SystemChannelFlags : long
{
	/// <summary>
	///     Member join messages are disabled.
	/// </summary>
	SuppressJoinNotifications = 1L << 0,

	/// <summary>
	///     Server boost messages are disabled.
	/// </summary>
	SuppressPremiumSubscriptions = 1L << 1,

	/// <summary>
	///     Server setup tips are disabled.
	/// </summary>
	SuppressGuildReminderNotifications = 1L << 2,

	/// <summary>
	///     Suppress member join sticker replies.
	/// </summary>
	SuppressJoinNotificationReplies = 1L << 3,

	/// <summary>
	///     Role subscription purchase messages are disabled.
	/// </summary>
	SuppressRoleSubscriptionPurchaseNotification = 1L << 4,

	/// <summary>
	///     Suppress role subscription purchase sticker replies.
	/// </summary>
	SuppressRoleSubbscriptionPurchaseNotificationReplies = 1L << 5,

	/// <summary>
	///     Suppress deadchat channel prompts.
	/// </summary>
	[DiscordDeprecated]
	SuppressChannelPromptDeadchat = 1L << 7,

	/// <summary>
	///     Suppress emoji added notifications.
	/// </summary>
	[DiscordDeprecated]
	SuppressUgcAddedNotifications = 1L << 8,

	/// <summary>
	///     Suppress emoji added notifications.
	/// </summary>
	[DiscordDeprecated]
	SuppressEmojiAddedNotifications = SuppressUgcAddedNotifications,

	/// <summary>
	///     Suppress gaming leaderboard notifications.
	/// </summary>
	[DiscordInExperiment]
	SuppressGamingLeaderboardNotifications = 1L << 10,

	/// <summary>
	///     Suppress guild space whiteboard notifications.
	/// </summary>
	[DiscordInExperiment]
	SuppressGuildSpaceWhiteboardNotifications = 1L << 11,

	/// <summary>
	///     Suppress guild space music notifications.
	/// </summary>
	[DiscordInExperiment]
	SuppressGuildSpaceMusicNotifications = 1L << 12,

	/// <summary>
	///      The flags are unknown.
	/// </summary>
	Unknown = long.MaxValue
}
