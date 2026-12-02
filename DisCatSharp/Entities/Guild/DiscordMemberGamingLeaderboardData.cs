using System;

using DisCatSharp.Enums;

using Newtonsoft.Json;

namespace DisCatSharp.Entities;

/// <summary>
///     Represents a member's gaming leaderboard data in a guild.
/// </summary>
public sealed class DiscordMemberGamingLeaderboardData : ObservableApiObject
{
	/// <summary>
	///     Gets the stat the member last won the leaderboard for.
	/// </summary>
	[JsonProperty("winning_stat", NullValueHandling = NullValueHandling.Ignore)]
	public GamingLeaderboardStat WinningStat { get; internal set; }

	/// <summary>
	///     Gets how many consecutive times the member has won.
	/// </summary>
	[JsonProperty("winning_streak", NullValueHandling = NullValueHandling.Ignore)]
	public int WinningStreak { get; internal set; }

	/// <summary>
	///     Gets the start of the week the member last won, if any.
	/// </summary>
	[JsonProperty("winning_week", NullValueHandling = NullValueHandling.Ignore)]
	public DateTimeOffset? WinningWeek { get; internal set; }

	/// <summary>
	///     Gets the value (count) of <see cref="WinningStat" /> the member won with, if any.
	/// </summary>
	[JsonProperty("winning_value", NullValueHandling = NullValueHandling.Ignore)]
	public long? WinningValue { get; internal set; }

	/// <summary>
	///     Gets the stat the member is currently leading the leaderboard for.
	/// </summary>
	[JsonProperty("current_leader_stat", NullValueHandling = NullValueHandling.Ignore)]
	public GamingLeaderboardStat CurrentLeaderStat { get; internal set; }

	/// <summary>
	///     Gets the start of the week the member is currently leading, if any.
	/// </summary>
	[JsonProperty("current_leader_week", NullValueHandling = NullValueHandling.Ignore)]
	public DateTimeOffset? CurrentLeaderWeek { get; internal set; }
}
