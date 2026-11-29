using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.Entities;
using DisCatSharp.EventArgs;
using DisCatSharp.Voice;
using DisCatSharp.Voice.Payloads;

using Xunit;

namespace DisCatSharp.Copilot.Tests.Voice;

/// <summary>
///     Covers failed voice handshakes that must surface to the connecting caller.
/// </summary>
public sealed class VoiceHandshakeRegressionTests
{
	/// <summary>
	///     Ensures a failing OP 4 cannot inline a readiness continuation on the WebSocket dispatch stack.
	/// </summary>
	[Fact]
	public async Task SessionDescriptionFailure_DoesNotInlineReadinessContinuation()
	{
		await using var client = new DiscordClient(new DiscordConfiguration { Token = "1" });
		using var connection = new VoiceConnection(client, new DiscordGuild(), new DiscordChannel(), new VoiceConfiguration(),
			new VoiceServerUpdatePayload { Endpoint = "localhost" }, new VoiceStateUpdatePayload());

		var ready = connection.WaitForReadyAsync();
		var dispatchMethod = typeof(VoiceConnection).GetMethod("VoiceWS_SocketMessage", BindingFlags.Instance | BindingFlags.NonPublic)!;
		var receiverThreadId = Environment.CurrentManagedThreadId;
		var dispatching = false;
		var ranInline = ready.ContinueWith(_ => Environment.CurrentManagedThreadId == receiverThreadId && dispatching,
			CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
		Task dispatch;
		try
		{
			dispatching = true;
			dispatch = (Task)dispatchMethod.Invoke(connection,
				[null, new SocketTextMessageEventArgs("""{"op":4,"d":{"mode":"aead_aes256_gcm_rtpsize","secret_key":[0]}}""")])!;
		}
		finally
		{
			dispatching = false;
		}

		var failure = await Assert.ThrowsAnyAsync<ArgumentException>(() => dispatch);
		Assert.Same(failure, await Assert.ThrowsAnyAsync<ArgumentException>(() => ready));
		Assert.False(await ranInline);
	}
}
