using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

using DisCatSharp.Entities;

namespace DisCatSharp.ApplicationCommands;

/// <summary>Command registration and dispatch state shared by one set of locally owned shards.</summary>
/// <param name="localShardCount">Number of extension instances expected to finish startup.</param>
internal sealed class ApplicationCommandsState(int localShardCount = 1)
{
	/// <summary>Serializes access to catalog collections and cohort readiness.</summary>
	internal Lock Sync { get; } = new();

	/// <summary>Commands bound locally, grouped by the optional guild ID.</summary>
	internal List<KeyValuePair<ulong?, IReadOnlyList<DiscordApplicationCommand>>> RegisteredCommands { get; } = [];

	/// <summary>Global commands bound in this cohort.</summary>
	internal List<DiscordApplicationCommand> GlobalCommands { get; } = [];

	/// <summary>Guild commands bound in this cohort, keyed by guild ID.</summary>
	internal Dictionary<ulong, IReadOnlyList<DiscordApplicationCommand>> GuildCommands { get; } = [];

	/// <summary>Tracks interaction IDs already handled by this cohort.</summary>
	internal ConcurrentDictionary<ulong, byte> HandledInteractions { get; } = new();

	/// <summary>Locally bound top-level slash command handlers.</summary>
	internal List<CommandMethod> CommandMethods { get; } = [];

	/// <summary>Locally bound slash command groups.</summary>
	internal List<GroupCommand> GroupCommands { get; } = [];

	/// <summary>Locally bound slash command subgroups.</summary>
	internal List<SubGroupCommand> SubGroupCommands { get; } = [];

	/// <summary>Locally bound context menu handlers.</summary>
	internal List<ContextMenuCommand> ContextMenuCommands { get; } = [];

	/// <summary>Singleton module instances that belong to this cohort.</summary>
	internal List<object> SingletonModules { get; } = [];

	/// <summary>Guilds where registration found no application command scope.</summary>
	internal List<ulong> MissingScopeGuildIds { get; } = [];

	/// <summary>Whether command registration in this cohort failed.</summary>
	internal volatile bool RegistrationFailed;

	/// <summary>Number of local extension instances expected to complete registration.</summary>
	internal int LocalShardCount { get; set; } = localShardCount;

	/// <summary>Number of local extension instances that have completed registration.</summary>
	internal int FinishedShardCount { get; set; }

	/// <summary>Whether the cohort has already claimed its module-ready event.</summary>
	internal bool FinishFired { get; set; }
}
