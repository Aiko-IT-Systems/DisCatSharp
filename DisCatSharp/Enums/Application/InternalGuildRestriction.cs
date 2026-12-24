namespace DisCatSharp.Enums;

/// <summary>
///     Represents the internal guild restriction level.
/// </summary>
public enum InternalGuildRestriction
{
	/// <summary>
	///     The application can be authorized in any guild.
	/// </summary>
	JoinAll = 1,

	/// <summary>
	///     The application can only be authorized in guilds without the INTERNAL_EMPLOYEE_ONLY guild feature.
	/// </summary>
	JoinExternalOnly = 2,

	/// <summary>
	/// 	The application can only be authorized in guilds with the INTERNAL_EMPLOYEE_ONLY guild feature.
	/// </summary>
	JoinInternalOnly = 3
}
