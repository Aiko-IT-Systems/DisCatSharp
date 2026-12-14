using System;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.Configuration;
using DisCatSharp.Net;
using DisCatSharp.Telemetry;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DisCatSharp.Hosting;

/// <summary>
///     Simple Implementation for <see cref="DiscordShardedClient" /> to work as a
///     <see cref="Microsoft.Extensions.Hosting.BackgroundService" />
/// </summary>
public abstract class DiscordShardedHostedService : BaseHostedService, IDiscordHostedShardService
{
	/// <summary>
	///     Initializes a new instance of the <see cref="DiscordShardedHostedService" /> class.
	/// </summary>
	/// <param name="config">The config.</param>
	/// <param name="logger">The logger.</param>
	/// <param name="serviceProvider">The service provider.</param>
	/// <param name="applicationLifetime">The application lifetime.</param>
	/// <param name="configBotSection">The config bot section.</param>
	protected DiscordShardedHostedService(
		IConfiguration config,
		ILogger<DiscordShardedHostedService> logger,
		IServiceProvider serviceProvider,
		IHostApplicationLifetime applicationLifetime,
		string configBotSection = DisCatSharp.Configuration.ConfigurationExtensions.DEFAULT_ROOT_LIB
	)
		: base(config, logger, serviceProvider, applicationLifetime, configBotSection)
	{ }

	public DiscordShardedClient ShardedClient { get; protected set; }

	/// <inheritdoc />
	internal override ILibraryDiagnosticsSink? HostDiagnosticsSink => this.ShardedClient?.DiagnosticsSink;

	protected override Task ConfigureAsync()
	{
		try
		{
			var config = this.Configuration.ExtractConfig<DiscordConfiguration>(this.ServiceProvider, "Discord", this.BotSection);
			this.ShardedClient = new(config);
		}
		catch (Exception ex)
		{
			this.Logger.LogError($"Was unable to build {nameof(DiscordShardedClient)} for {this.GetType().Name}");
			this.OnInitializationError(ex);
		}

		return Task.CompletedTask;
	}

	protected sealed override async Task ConnectAsync() => await this.ShardedClient.StartAsync();

	/// <summary>Prepares the local layout and attaches Ready handlers before opening any Gateway socket.</summary>
	/// <param name="stoppingToken">Cancels discovery or stops startup before connecting.</param>
	private protected override async Task StartClientAsync(CancellationToken stoppingToken)
	{
		if (this.ShardedClient.ShardClients.Count is 0)
			this.ShardedClient.InitializeShards(await this.GetGatewayInfoAsync(stoppingToken).ConfigureAwait(false));

		stoppingToken.ThrowIfCancellationRequested();
		await this.ConfigureExtensionsAsync().ConfigureAwait(false);
		stoppingToken.ThrowIfCancellationRequested();
		await this.ConnectAsync().ConfigureAwait(false);
	}

	/// <summary>Gets discovery information and the Identify budget from Discord.</summary>
	/// <param name="cancellationToken">Cancels the discovery request.</param>
	private protected virtual Task<GatewayInfo> GetGatewayInfoAsync(CancellationToken cancellationToken)
		=> this.ShardedClient.GetGatewayInfoAsync(cancellationToken);

	/// <summary>Attaches extensions to the already prepared local shards, before connection.</summary>
	protected override async Task ConfigureExtensionsAsync()
	{
		foreach (var client in this.ShardedClient.ShardClients.Values)
			await this.InitializeExtensions(client, failOnError: true).ConfigureAwait(false);
	}

	/// <summary>Stops and disposes shards even if preparation or startup did not complete successfully.</summary>
	/// <param name="stoppingToken">The hosted service lifetime token.</param>
	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		try
		{
			await base.ExecuteAsync(stoppingToken).ConfigureAwait(false);
		}
		finally
		{
			if (this.ShardedClient is not null)
				await this.ShardedClient.DisposeAsync().ConfigureAwait(false);
		}
	}
}
