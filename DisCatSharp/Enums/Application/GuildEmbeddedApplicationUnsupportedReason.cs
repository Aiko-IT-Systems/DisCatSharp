namespace DisCatSharp.Enums;

/// <summary>
///     Specifies why a guild application cannot run on an embedded surface.
/// </summary>
public enum GuildEmbeddedApplicationUnsupportedReason
{
	/// <summary>
	///     The application's bot is not in the guild.
	/// </summary>
	RequiresBot = 1,

	/// <summary>
	///     The application does not have the requested surface enabled.
	/// </summary>
	SurfaceNotSupported = 2
}
