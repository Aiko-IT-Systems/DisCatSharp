using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.Telemetry;

using Newtonsoft.Json.Linq;

using Sentry.Extensibility;
using Sentry.Protocol.Envelopes;

using Xunit;

namespace DisCatSharp.CopilotTests.Telemetry;

/// <summary>
///     Verifies the behavior of the per-client diagnostics integration against the installed Sentry SDK.
/// </summary>
public sealed class SentrySdkMigrationTests
{
	/// <summary>
	///     Verifies breadcrumb and SDK privacy settings in serialized diagnostic events.
	/// </summary>
	/// <param name="attachBreadcrumbs">Whether this client opts in to library breadcrumbs.</param>
	/// <param name="disableScrubber">Whether this client uses the restricted privacy override.</param>
	[Theory]
	[InlineData(false, false)]
	[InlineData(false, true)]
	[InlineData(true, false)]
	[InlineData(true, true)]
	public async Task CaptureReport_PreservesBreadcrumbAndPrivacySettings(bool attachBreadcrumbs, bool disableScrubber)
	{
		var config = new DiscordConfiguration
		{
			Telemetry =
			{
				AttachRecentLogEntries = attachBreadcrumbs,
				EnableDiscordIdScrubber = true,
				DisableScrubber = disableScrubber,
				CustomSentryDsn = "https://local-test@example.invalid/1"
			}
		};
		var transport = new EventRecorder();
		var options = TelemetryBootstrap.BuildSentryOptions(config);
		options.Transport = transport;
		var sink = new SentryDiagnosticsSink(options, config);
		using var client = sink.Client;

		var breadcrumbMessage = $"Processed {new string('a', 70)}";
		sink.AddBreadcrumb("DisCatSharp", "gateway", breadcrumbMessage, data: new Dictionary<string, string>
		{
			["guild_id"] = "123456789012345678"
		});
		sink.CaptureReport(new()
		{
			Source = "DisCatSharp",
			Logger = "SentryMigrationTest",
			Message = "Migration test",
			Severity = DiagnosticSeverity.Warning
		});

		var evt = await transport.Event.WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Equal(options.Release, (string?)evt["release"]);
		Assert.Equal(options.Environment, (string?)evt["environment"]);
		Assert.Null(evt["user"]?["username"]);
		Assert.Equal(disableScrubber ? "{{auto}}" : null, (string?)evt["user"]?["ip_address"]);

		var breadcrumbs = evt["breadcrumbs"] as JArray;
		if (!attachBreadcrumbs)
		{
			Assert.Empty(breadcrumbs ?? []);
			return;
		}

		var breadcrumb = Assert.Single(Assert.IsType<JArray>(breadcrumbs));
		Assert.Equal("dcs.DisCatSharp.gateway", (string?)breadcrumb["category"]);
		Assert.Equal(disableScrubber ? breadcrumbMessage : "Processed {WEBHOOK_OR_INTERACTION_TOKEN}", (string?)breadcrumb["message"]);
		Assert.Equal(disableScrubber ? "123456789012345678" : "{DISCORD_ID}", (string?)breadcrumb["data"]?["guild_id"]);
	}

	/// <summary>
	///     Records serialized event envelopes in memory without sending them to Sentry.
	/// </summary>
	private sealed class EventRecorder : ITransport
	{
		/// <summary>
		///     Completes when the Sentry background worker serializes its first event.
		/// </summary>
		private readonly TaskCompletionSource<JObject> _event = new(TaskCreationOptions.RunContinuationsAsynchronously);

		/// <summary>
		///     Gets the first serialized event payload.
		/// </summary>
		internal Task<JObject> Event => this._event.Task;

		/// <inheritdoc />
		public Task SendEnvelopeAsync(Envelope envelope, CancellationToken cancellationToken = default)
		{
			var item = envelope.Items.FirstOrDefault(x => x.TryGetType() == "event");
			if (item is not null)
			{
				using var stream = new MemoryStream();
				item.Payload.Serialize(stream, logger: null);
				this._event.TrySetResult(JObject.Parse(Encoding.UTF8.GetString(stream.ToArray())));
			}

			return Task.CompletedTask;
		}
	}
}
