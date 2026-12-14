using System;
using System.Threading.Tasks;

using DisCatSharp.CommandsNext;
using DisCatSharp.Common.Utilities;
using DisCatSharp.Entities;

using Xunit;

namespace DisCatSharp.Copilot.Tests.CommandsNext;

/// <summary>Verifies automatic prefix dispatch belongs to the lifetime of the extension.</summary>
public sealed class CommandsNextLifecycleTests
{
	/// <summary>The owning client detaches the handler it registered during setup.</summary>
	[Fact]
	public async Task DisposingClientDetachesDefaultCommandHandler()
	{
		await using var client = new DiscordClient(new DiscordConfiguration { Token = "test-fixture" });
		var extension = client.UseCommandsNext(new() { EnableDefaultHelp = true });

		Assert.True(extension.RegisteredCommands.ContainsKey("help"));
		Assert.True(client.InternalMessageCreated.HasHandlers);

		await client.DisposeAsync();
		Assert.False(client.InternalMessageCreated.HasHandlers);
	}

	/// <summary>An event snapshot captured before disposal cannot start prefix resolution afterward.</summary>
	[Fact]
	public async Task CapturedMessageHandlerDoesNotResolvePrefixesAfterDisposal()
	{
		await using var client = new DiscordClient(new DiscordConfiguration { Token = "test-fixture" });
		var captured = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		client.InternalMessageCreated.Register(async (_, _) =>
		{
			captured.TrySetResult();
			await resume.Task;
		});
		var prefixCalls = 0;
		using var extension = client.UseCommandsNext(new()
		{
			EnableDefaultHelp = false,
			EnableMentionPrefix = false,
			EnableDms = true,
			PrefixResolver = _ => { prefixCalls++; return Task.FromResult(-1); }
		});

		var dispatch = client.InternalMessageCreated.InvokeAsync(client, new(null!)
		{
			Message = new DiscordMessage { Author = new DiscordUser(), Content = "!probe" }
		}, AsyncEventExceptionMode.ThrowAll);

		try
		{
			await captured.Task.WaitAsync(TimeSpan.FromSeconds(5));
			extension.Dispose();
		}
		finally
		{
			resume.TrySetResult();
		}

		await dispatch.WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Equal(0, prefixCalls);
	}
}
