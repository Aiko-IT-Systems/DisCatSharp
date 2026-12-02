namespace DisCatSharp.Enums;

/// <summary>
///     Represents the stat a member's gaming leaderboard entry refers to.
///     Discord has not documented the full set of values; unknown values are preserved as their raw number.
/// </summary>
public enum GamingLeaderboardStat
{
	/// <summary>
	///     No stat.
	/// </summary>
	None = 0,

	/// <summary>
	///     Most time spent in games.
	/// </summary>
	MostGameTime = 1,

	/// <summary>
	///     Most days with game activity.
	/// </summary>
	MostGameDays = 2,

	/// <summary>
	///     Most unique games played.
	/// </summary>
	MostUniqueGames = 3
}
