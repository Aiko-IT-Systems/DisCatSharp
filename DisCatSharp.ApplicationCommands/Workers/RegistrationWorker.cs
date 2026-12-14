using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.ApplicationCommands.Checks;
using DisCatSharp.Common;
using DisCatSharp.Entities;
using DisCatSharp.Exceptions;

using Microsoft.Extensions.Logging;

namespace DisCatSharp.ApplicationCommands.Workers;

/// <summary>
///     Represents a <see cref="RegistrationWorker" />.
/// </summary>
internal class RegistrationWorker
{
	/// <summary>
	///     Registers the global commands.
	/// </summary>
	/// <param name="client">The discord client.</param>
	/// <param name="commands">The command list.</param>
	/// <param name="discord">The remote snapshot fetched by the registering client.</param>
	/// <param name="entryPointCommand">The entry point command.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <returns>A list of registered commands.</returns>
	internal static async Task<List<DiscordApplicationCommand>?> RegisterGlobalCommandsAsync(DiscordClient client, List<DiscordApplicationCommand> commands, IReadOnlyList<DiscordApplicationCommand> discord, DiscordApplicationCommand? entryPointCommand = null, CancellationToken cancellationToken = default)
	{
		// Include entry point in the command list for proper change detection
		var allCommands = entryPointCommand is not null
			? [.. commands, entryPointCommand]
			: commands;

		var (changedCommands, unchangedCommands) = BuildGlobalOverwriteList(client, allCommands, discord);
		var globalCommandsCreateList = BuildGlobalCreateList(allCommands, discord);
		var globalCommandsDeleteList = BuildGlobalDeleteList(allCommands, discord);

		List<DiscordApplicationCommand> resultCommands = [];

		if (globalCommandsCreateList!.NotEmptyAndNotNull() && unchangedCommands!.NotEmptyAndNotNull() && changedCommands!.NotEmptyAndNotNull())
		{
			client.Logger.Log(((client as DiscordClient)?.GetExtension<ApplicationCommandsExtension>()?.ApplicationCommandsLogLevel ?? LogLevel.Trace), "[AC GLOBAL] Creating, re-using and overwriting application commands");

			foreach (var cmd in globalCommandsCreateList)
			{
				var discordBackendCommand = await client.CreateGlobalApplicationCommandAsync(cmd, cancellationToken).ConfigureAwait(false);
				resultCommands.Add(discordBackendCommand);
			}

			foreach (var (key, command) in changedCommands)
			{
				var discordBackendCommand = await client.EditGlobalApplicationCommandAsync(key, action =>
				{
					action.Name = command.Name;
					action.NameLocalizations = command.NameLocalizations;
					action.Description = command.Description;
					action.DescriptionLocalizations = command.DescriptionLocalizations;
					action.Options = command.Options is not null && command.Options.Count is not 0
						? Optional.Some<List<DiscordApplicationCommandOption>?>(command.Options)
						: new Optional<List<DiscordApplicationCommandOption>?>(null);
					action.DefaultMemberPermissions = command.DefaultMemberPermissions;
					action.IsNsfw = command.IsNsfw;
					action.AllowedContexts = command.AllowedContexts;
					action.IntegrationTypes = command.IntegrationTypes;
					action.HandlerType = command.HandlerType;
				}, cancellationToken).ConfigureAwait(false);

				resultCommands.Add(discordBackendCommand);
			}

			resultCommands.AddRange(unchangedCommands);
		}
		else if (globalCommandsCreateList!.NotEmptyAndNotNull() && (unchangedCommands!.NotEmptyAndNotNull() || changedCommands!.NotEmptyAndNotNull()))
		{
			client.Logger.Log(((client as DiscordClient)?.GetExtension<ApplicationCommandsExtension>()?.ApplicationCommandsLogLevel ?? LogLevel.Trace), "[AC GLOBAL] Creating, re-using and overwriting application commands");

			foreach (var cmd in globalCommandsCreateList)
			{
				var discordBackendCommand = await client.CreateGlobalApplicationCommandAsync(cmd, cancellationToken).ConfigureAwait(false);
				resultCommands.Add(discordBackendCommand);
			}

			if (changedCommands!.NotEmptyAndNotNull())
				foreach (var (key, command) in changedCommands)
				{
					var discordBackendCommand = await client.EditGlobalApplicationCommandAsync(key, action =>
					{
						action.Name = command.Name;
						action.NameLocalizations = command.NameLocalizations;
						action.Description = command.Description;
						action.DescriptionLocalizations = command.DescriptionLocalizations;
						action.Options = command.Options is not null && command.Options.Count is not 0
							? Optional.Some<List<DiscordApplicationCommandOption>?>(command.Options)
							: new Optional<List<DiscordApplicationCommandOption>?>(null);
						action.DefaultMemberPermissions = command.DefaultMemberPermissions;
						action.IsNsfw = command.IsNsfw;
						action.AllowedContexts = command.AllowedContexts;
						action.IntegrationTypes = command.IntegrationTypes;
						action.HandlerType = command.HandlerType;
					}, cancellationToken).ConfigureAwait(false);

					resultCommands.Add(discordBackendCommand);
				}

			if (unchangedCommands!.NotEmptyAndNotNull())
				resultCommands.AddRange(unchangedCommands);
		}
		else if (globalCommandsCreateList!.EmptyOrNull() && unchangedCommands!.NotEmptyAndNotNull() && changedCommands!.NotEmptyAndNotNull())
		{
			client.Logger.Log(((client as DiscordClient)?.GetExtension<ApplicationCommandsExtension>()?.ApplicationCommandsLogLevel ?? LogLevel.Trace), "[AC GLOBAL] Editing & re-using application commands");

			foreach (var (key, command) in changedCommands)
			{
				var discordBackendCommand = await client.EditGlobalApplicationCommandAsync(key, action =>
				{
					action.Name = command.Name;
					action.NameLocalizations = command.NameLocalizations;
					action.Description = command.Description;
					action.DescriptionLocalizations = command.DescriptionLocalizations;
					action.Options = command.Options is not null && command.Options.Count is not 0
						? Optional.Some<List<DiscordApplicationCommandOption>?>(command.Options)
						: new Optional<List<DiscordApplicationCommandOption>?>(null);
					action.DefaultMemberPermissions = command.DefaultMemberPermissions;
					action.IsNsfw = command.IsNsfw;
					action.AllowedContexts = command.AllowedContexts;
					action.IntegrationTypes = command.IntegrationTypes;
					action.HandlerType = command.HandlerType;
				}, cancellationToken).ConfigureAwait(false);

				resultCommands.Add(discordBackendCommand);
			}

			resultCommands.AddRange(unchangedCommands);
		}
		else if (globalCommandsCreateList!.EmptyOrNull() && changedCommands!.NotEmptyAndNotNull() && unchangedCommands!.EmptyOrNull())
		{
			client.Logger.Log(((client as DiscordClient)?.GetExtension<ApplicationCommandsExtension>()?.ApplicationCommandsLogLevel ?? LogLevel.Trace), "[AC GLOBAL] Overwriting all application commands");

			List<DiscordApplicationCommand> overwriteList = [];
			foreach (var (key, cmd) in changedCommands)
			{
				cmd.Id = key;
				overwriteList.Add(cmd);
			}

			var discordBackendCommands = await client.BulkOverwriteGlobalApplicationCommandsAsync(overwriteList, cancellationToken).ConfigureAwait(false);
			resultCommands.AddRange(discordBackendCommands);
		}
		else if (globalCommandsCreateList!.NotEmptyAndNotNull() && changedCommands!.EmptyOrNull() && unchangedCommands!.EmptyOrNull())
		{
			client.Logger.Log(((client as DiscordClient)?.GetExtension<ApplicationCommandsExtension>()?.ApplicationCommandsLogLevel ?? LogLevel.Trace), "[AC GLOBAL] Creating all application commands");

			var cmds = await client.BulkOverwriteGlobalApplicationCommandsAsync(globalCommandsCreateList, cancellationToken).ConfigureAwait(false);
			resultCommands.AddRange(cmds);
		}
		else if (globalCommandsCreateList!.EmptyOrNull() && changedCommands!.EmptyOrNull() && unchangedCommands!.NotEmptyAndNotNull())
		{
			client.Logger.Log(((client as DiscordClient)?.GetExtension<ApplicationCommandsExtension>()?.ApplicationCommandsLogLevel ?? LogLevel.Trace), "[AC GLOBAL] Re-using all application commands");

			resultCommands.AddRange(unchangedCommands);
		}

		if (!globalCommandsDeleteList.NotEmptyAndNotNull())
			return resultCommands.NotEmpty() ? resultCommands : null;

		client.Logger.Log(((client as DiscordClient)?.GetExtension<ApplicationCommandsExtension>()?.ApplicationCommandsLogLevel ?? LogLevel.Trace), "[AC GLOBAL] Deleting missing application commands");

		foreach (var cmdId in globalCommandsDeleteList)
			try
			{
				await client.DeleteGlobalApplicationCommandAsync(cmdId, cancellationToken).ConfigureAwait(false);
			}
			catch (NotFoundException)
			{
				client.Logger.LogError("Could not delete global command {cmd}. Please clean up manually", cmdId);
			}

		return resultCommands.NotEmpty() ? resultCommands : null;
	}

	/// <summary>
	///     Registers the guild commands.
	/// </summary>
	/// <param name="client">The discord client.</param>
	/// <param name="guildId">The target guild id.</param>
	/// <param name="commands">The command list.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <returns>A list of registered commands.</returns>
	internal static async Task<List<DiscordApplicationCommand>?> RegisterGuildCommandsAsync(DiscordClient client, ulong guildId, List<DiscordApplicationCommand> commands, CancellationToken cancellationToken = default)
	{
		var (changedCommands, unchangedCommands) = BuildGuildOverwriteList(client, guildId, commands);
		var guildCommandsCreateList = BuildGuildCreateList(client, guildId, commands);
		var guildCommandsDeleteList = BuildGuildDeleteList(client, guildId, commands);

		List<DiscordApplicationCommand> resultCommands = [];

		if (guildCommandsCreateList!.NotEmptyAndNotNull() && unchangedCommands!.NotEmptyAndNotNull() && changedCommands!.NotEmptyAndNotNull())
		{
			client.Logger.Log(((client as DiscordClient)?.GetExtension<ApplicationCommandsExtension>()?.ApplicationCommandsLogLevel ?? LogLevel.Trace), "[AC GUILD] Creating, re-using and overwriting application commands. Guild ID: {guild}", guildId);

			foreach (var cmd in guildCommandsCreateList)
			{
				var discordBackendCommand = await client.CreateGuildApplicationCommandAsync(guildId, cmd, cancellationToken).ConfigureAwait(false);
				resultCommands.Add(discordBackendCommand);
			}

			foreach (var (key, command) in changedCommands)
			{
				var discordBackendCommand = await client.EditGuildApplicationCommandAsync(guildId, key, action =>
				{
					action.Name = command.Name;
					action.NameLocalizations = command.NameLocalizations;
					action.Description = command.Description;
					action.DescriptionLocalizations = command.DescriptionLocalizations;
					action.Options = command.Options is not null && command.Options.Count is not 0
						? Optional.Some<List<DiscordApplicationCommandOption>?>(command.Options)
						: new Optional<List<DiscordApplicationCommandOption>?>(null);
					action.DefaultMemberPermissions = command.DefaultMemberPermissions;
					action.IsNsfw = command.IsNsfw;
					action.AllowedContexts = command.AllowedContexts;
					action.IntegrationTypes = command.IntegrationTypes;
				}, cancellationToken).ConfigureAwait(false);

				resultCommands.Add(discordBackendCommand);
			}

			resultCommands.AddRange(unchangedCommands);
		}
		else if (guildCommandsCreateList!.NotEmptyAndNotNull() && (unchangedCommands!.NotEmptyAndNotNull() || changedCommands!.NotEmptyAndNotNull()))
		{
			client.Logger.Log(((client as DiscordClient)?.GetExtension<ApplicationCommandsExtension>()?.ApplicationCommandsLogLevel ?? LogLevel.Trace), "[AC GUILD] Creating, re-using and overwriting application commands. Guild ID: {guild}", guildId);

			foreach (var cmd in guildCommandsCreateList)
			{
				var discordBackendCommand = await client.CreateGuildApplicationCommandAsync(guildId, cmd, cancellationToken).ConfigureAwait(false);
				resultCommands.Add(discordBackendCommand);
			}

			if (changedCommands!.NotEmptyAndNotNull())
				foreach (var (key, command) in changedCommands)
				{
					var discordBackendCommand = await client.EditGuildApplicationCommandAsync(guildId, key, action =>
					{
						action.Name = command.Name;
						action.NameLocalizations = command.NameLocalizations;
						action.Description = command.Description;
						action.DescriptionLocalizations = command.DescriptionLocalizations;
						action.Options = command.Options is not null && command.Options.Count is not 0
							? Optional.Some<List<DiscordApplicationCommandOption>?>(command.Options)
							: new Optional<List<DiscordApplicationCommandOption>?>(null);
						action.DefaultMemberPermissions = command.DefaultMemberPermissions;
						action.IsNsfw = command.IsNsfw;
						action.AllowedContexts = command.AllowedContexts;
						action.IntegrationTypes = command.IntegrationTypes;
					}, cancellationToken).ConfigureAwait(false);

					resultCommands.Add(discordBackendCommand);
				}

			if (unchangedCommands!.NotEmptyAndNotNull())
				resultCommands.AddRange(unchangedCommands);
		}
		else if (guildCommandsCreateList!.EmptyOrNull() && unchangedCommands!.NotEmptyAndNotNull() && changedCommands!.NotEmptyAndNotNull())
		{
			client.Logger.Log(((client as DiscordClient)?.GetExtension<ApplicationCommandsExtension>()?.ApplicationCommandsLogLevel ?? LogLevel.Trace), "[AC GUILD] Editing & re-using application commands. Guild ID: {guild}", guildId);

			foreach (var (key, command) in changedCommands)
			{
				var discordBackendCommand = await client.EditGuildApplicationCommandAsync(guildId, key, action =>
				{
					action.Name = command.Name;
					action.NameLocalizations = command.NameLocalizations;
					action.Description = command.Description;
					action.DescriptionLocalizations = command.DescriptionLocalizations;
					action.Options = command.Options is not null && command.Options.Count is not 0
						? Optional.Some<List<DiscordApplicationCommandOption>?>(command.Options)
						: new Optional<List<DiscordApplicationCommandOption>?>(null);
					if (command.DefaultMemberPermissions.HasValue)
						action.DefaultMemberPermissions = command.DefaultMemberPermissions.Value;
					action.IsNsfw = command.IsNsfw;
					action.AllowedContexts = command.AllowedContexts;
					action.IntegrationTypes = command.IntegrationTypes;
				}, cancellationToken).ConfigureAwait(false);

				resultCommands.Add(discordBackendCommand);
			}

			resultCommands.AddRange(unchangedCommands);
		}
		else if (guildCommandsCreateList!.EmptyOrNull() && changedCommands!.NotEmptyAndNotNull() && unchangedCommands!.EmptyOrNull())
		{
			client.Logger.Log(((client as DiscordClient)?.GetExtension<ApplicationCommandsExtension>()?.ApplicationCommandsLogLevel ?? LogLevel.Trace), "[AC GUILD] Overwriting all application commands. Guild ID: {guild}", guildId);

			List<DiscordApplicationCommand> overwriteList = [];
			foreach (var (key, cmd) in changedCommands)
			{
				cmd.Id = key;
				overwriteList.Add(cmd);
			}

			var discordBackendCommands = await client.BulkOverwriteGuildApplicationCommandsAsync(guildId, overwriteList, cancellationToken).ConfigureAwait(false);
			resultCommands.AddRange(discordBackendCommands);
		}
		else if (guildCommandsCreateList!.NotEmptyAndNotNull() && changedCommands!.EmptyOrNull() && unchangedCommands!.EmptyOrNull())
		{
			client.Logger.Log(((client as DiscordClient)?.GetExtension<ApplicationCommandsExtension>()?.ApplicationCommandsLogLevel ?? LogLevel.Trace), "[AC GUILD] Creating all application commands. Guild ID: {guild}", guildId);

			var cmds = await client.BulkOverwriteGuildApplicationCommandsAsync(guildId, guildCommandsCreateList, cancellationToken).ConfigureAwait(false);
			resultCommands.AddRange(cmds);
		}
		else if (guildCommandsCreateList!.EmptyOrNull() && changedCommands!.EmptyOrNull() && unchangedCommands!.NotEmptyAndNotNull())
		{
			client.Logger.Log(((client as DiscordClient)?.GetExtension<ApplicationCommandsExtension>()?.ApplicationCommandsLogLevel ?? LogLevel.Trace), "[AC GUILD] Re-using all application commands Guild ID: {guild}", guildId);

			resultCommands.AddRange(unchangedCommands);
		}

		if (!guildCommandsDeleteList.NotEmptyAndNotNull())
			return resultCommands.NotEmpty() ? resultCommands : null;

		foreach (var cmdId in guildCommandsDeleteList)
		{
			client.Logger.Log(((client as DiscordClient)?.GetExtension<ApplicationCommandsExtension>()?.ApplicationCommandsLogLevel ?? LogLevel.Trace), "[AC GUILD] Deleting missing application commands. Guild ID: {guild}", guildId);
			try
			{
				await client.DeleteGuildApplicationCommandAsync(guildId, cmdId, cancellationToken).ConfigureAwait(false);
			}
			catch (NotFoundException)
			{
				client.Logger.LogError("Could not delete guild command {cmd} in guild {guild}. Please clean up manually", cmdId, guildId);
			}
		}

		return resultCommands.NotEmpty() ? resultCommands : null;
	}

	/// <summary>
	///     Builds a list of guild command ids to be deleted on discords backend.
	/// </summary>
	/// <param name="client">The discord client.</param>
	/// <param name="guildId">The guild id these commands belong to.</param>
	/// <param name="updateList">The command list.</param>
	/// <returns>A list of command ids.</returns>
	private static List<ulong>? BuildGuildDeleteList(DiscordClient client, ulong guildId, List<DiscordApplicationCommand>? updateList = null)
	{
		if (client.GetExtension<ApplicationCommandsExtension>()!.GuildDiscordCommands.Count is 0
			|| !client.GetExtension<ApplicationCommandsExtension>()!.GuildDiscordCommands!.TryGetFirstValueByKey(guildId, out var discord)
		)
			return null;

		List<ulong> invalidCommandIds = [];

		if (discord is null)
			return null;

		if (updateList is null)
			invalidCommandIds.AddRange(discord.Select(cmd => cmd.Id));
		else
			invalidCommandIds.AddRange(from cmd in discord where updateList.All(ul => ul.Name != cmd.Name || ul.Type != cmd.Type) select cmd.Id);

		return invalidCommandIds;
	}

	/// <summary>
	///     Builds a list of guild commands to be created on discords backend.
	/// </summary>
	/// <param name="client">The discord client.</param>
	/// <param name="guildId">The guild id these commands belong to.</param>
	/// <param name="updateList">The command list.</param>
	/// <returns></returns>
	private static List<DiscordApplicationCommand>? BuildGuildCreateList(DiscordClient client, ulong guildId, List<DiscordApplicationCommand>? updateList = null)
	{
		if (updateList is null)
			return null;

		var success = client.GetExtension<ApplicationCommandsExtension>()!.GuildDiscordCommands.TryGetFirstValueByKey(guildId, out var discord);
		List<DiscordApplicationCommand> newCommands = [];

		if (!success || discord is null || discord.Count is 0)
			return updateList;

		newCommands.AddRange(updateList.Where(cmd => discord.All(d => d.Name != cmd.Name || d.Type != cmd.Type)));

		return newCommands;
	}

	/// <summary>
	///     Builds a list of guild commands to be overwritten on discords backend.
	/// </summary>
	/// <param name="client">The discord client.</param>
	/// <param name="guildId">The guild id these commands belong to.</param>
	/// <param name="updateList">The command list.</param>
	/// <returns>A dictionary of command id and command.</returns>
	private static (
		Dictionary<ulong, DiscordApplicationCommand>? changedCommands,
		List<DiscordApplicationCommand>? unchangedCommands
		) BuildGuildOverwriteList(DiscordClient client, ulong guildId, List<DiscordApplicationCommand>? updateList = null)
	{
		if (client.GetExtension<ApplicationCommandsExtension>()!.GuildDiscordCommands.Count is 0
			|| client.GetExtension<ApplicationCommandsExtension>()!.GuildDiscordCommands.All(l => l.Key != guildId) || updateList is null
			|| !client.GetExtension<ApplicationCommandsExtension>()!.GuildDiscordCommands!.TryGetFirstValueByKey(guildId, out var discord)
		)
			return (null, null);

		Dictionary<ulong, DiscordApplicationCommand> updateCommands = [];
		List<DiscordApplicationCommand> unchangedCommands = [];

		if (discord is null)
			return (null, null);

		foreach (var cmd in updateList)
			if (discord.FirstOrDefault(d => d.Name == cmd.Name && d.Type == cmd.Type) is { } command)
				if (command.IsEqualTo(cmd, client, true))
				{
					if (client.GetExtension<ApplicationCommandsExtension>()?.DebugEnabled is true)
						client.Logger.LogDebug("[AC] Command {cmdName} unchanged", cmd.Name);
					cmd.Id = command.Id;
					cmd.ApplicationId = command.ApplicationId;
					cmd.Version = command.Version;
					unchangedCommands.Add(cmd);
				}
				else
				{
					if (client.GetExtension<ApplicationCommandsExtension>()?.DebugEnabled is true)
						client.Logger.LogDebug("[AC] Command {cmdName} changed", cmd.Name);
					updateCommands.Add(command.Id, cmd);
				}

		return (updateCommands, unchangedCommands);
	}

	/// <summary>
	///     Builds a list of global command ids to be deleted on discords backend.
	/// </summary>
	/// <param name="updateList">The desired command list.</param>
	/// <param name="discord">The current remote command list.</param>
	/// <returns>A list of command ids.</returns>
	private static List<ulong> BuildGlobalDeleteList(List<DiscordApplicationCommand> updateList, IReadOnlyList<DiscordApplicationCommand> discord)
		=> [.. from cmd in discord where updateList.All(ul => ul.Name != cmd.Name || ul.Type != cmd.Type) select cmd.Id];

	/// <summary>
	///     Builds a list of global commands to be created on discords backend.
	/// </summary>
	/// <param name="updateList">The desired command list.</param>
	/// <param name="discord">The current remote command list.</param>
	/// <returns>A list of commands.</returns>
	private static List<DiscordApplicationCommand> BuildGlobalCreateList(List<DiscordApplicationCommand> updateList, IReadOnlyList<DiscordApplicationCommand> discord)
		=> [.. updateList.Where(cmd => discord.All(d => d.Name != cmd.Name || d.Type != cmd.Type))];

	/// <summary>
	///     Builds a list of global commands to be overwritten on discords backend.
	/// </summary>
	/// <param name="client">The discord client.</param>
	/// <param name="updateList">The desired command list.</param>
	/// <param name="discord">The current remote command list.</param>
	/// <returns>A dictionary of command ids and commands.</returns>
	private static (
		Dictionary<ulong, DiscordApplicationCommand>? changedCommands,
		List<DiscordApplicationCommand>? unchangedCommands
		) BuildGlobalOverwriteList(DiscordClient client, List<DiscordApplicationCommand> updateList, IReadOnlyList<DiscordApplicationCommand> discord)
	{
		if (discord.Count is 0)
			return (null, null);

		Dictionary<ulong, DiscordApplicationCommand> changedCommands = [];
		List<DiscordApplicationCommand> unchangedCommands = [];
		foreach (var cmd in updateList)
			if (discord.FirstOrDefault(d => d.Name == cmd.Name && d.Type == cmd.Type) is { } command)
				if (command.IsEqualTo(cmd, client, false))
				{
					if (client.GetExtension<ApplicationCommandsExtension>()?.DebugEnabled is true)
						client.Logger.LogDebug("[AC] Command {cmdName} unchanged", cmd.Name);
					cmd.Id = command.Id;
					cmd.ApplicationId = command.ApplicationId;
					cmd.Version = command.Version;
					unchangedCommands.Add(cmd);
				}
				else
				{
					if (client.GetExtension<ApplicationCommandsExtension>()?.DebugEnabled is true)
						client.Logger.LogDebug("[AC] Command {cmdName} changed", cmd.Name);
					changedCommands.Add(command.Id, cmd);
				}

		return (changedCommands, unchangedCommands);
	}
}
