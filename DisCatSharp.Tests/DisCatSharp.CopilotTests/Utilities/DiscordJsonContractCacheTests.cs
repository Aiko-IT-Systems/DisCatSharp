using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;

using DisCatSharp.Entities;
using DisCatSharp.Net.Serialization;

using Microsoft.Extensions.Logging;

using Newtonsoft.Json;

using Xunit;

namespace DisCatSharp.CopilotTests.Utilities;

/// <summary>
///     Covers serializer and client isolation when deserializers share cached contracts.
/// </summary>
public class DiscordJsonContractCacheTests
{
	/// <summary>
	///     Ensures each deserializer retains the calling client's context and error reporting under concurrent use.
	/// </summary>
	/// <param name="shape">The shape of the JSON passed through the deserializer.</param>
	[Theory]
	[InlineData("object")]
	[InlineData("array")]
	[InlineData("dictionary")]
	public async Task Deserialize_ConcurrentClients_KeepErrorsAndContextIsolated(string shape)
	{
		var firstLog = new ErrorRecorder();
		var secondLog = new ErrorRecorder();
		using var firstFactory = LoggerFactory.Create(b => b.AddProvider(firstLog));
		using var secondFactory = LoggerFactory.Create(b => b.AddProvider(secondLog));
		await using var first = CreateClient(firstFactory);
		await using var second = CreateClient(secondFactory);

		DiscordChannel Deserialize(string json, DiscordClient client)
			=> shape switch
			{
				"object" => DiscordJson.DeserializeObject<DiscordChannel>(json, client),
				"array" => Assert.Single(DiscordJson.DeserializeIEnumerableObject<List<DiscordChannel>>($"[{json}]", client)),
				"dictionary" => DiscordJson.DeserializeDictionaryObject<string, DiscordChannel>($"{{\"channel\":{json}}}", client)["channel"],
				_ => throw new ArgumentOutOfRangeException(nameof(shape))
			};

		Task ParseConcurrently(DiscordClient client, string marker)
			=> Task.Run(() =>
			{
				for (var i = 0; i < 16; i++)
				{
					var channel = Deserialize($$"""{"id":"3000","type":0,"name":"{{marker}}","future_field":true}""", client);
					Assert.Equal(3000UL, channel.Id);
					Assert.Equal(marker, channel.Name);
					Assert.True(channel.AdditionalProperties.ContainsKey("future_field"));
					// Dictionary values are not attached by the dictionary deserializer.
					if (shape != "dictionary")
						Assert.Same(client, channel.Discord);

					Assert.Throws<JsonReaderException>(() => Deserialize($$"""{"{{marker}}":@}""", client));
				}
			});

		await Task.WhenAll(ParseConcurrently(first, "first_client"), ParseConcurrently(second, "second_client"));

		Assert.NotEmpty(firstLog.Paths);
		Assert.NotEmpty(secondLog.Paths);
		Assert.All(firstLog.Paths, path => Assert.EndsWith("first_client", path));
		Assert.All(secondLog.Paths, path => Assert.EndsWith("second_client", path));
	}

	/// <summary>
	///     Creates an offline client that emits parser diagnostics to the supplied logger.
	/// </summary>
	/// <param name="factory">The client's own logger factory.</param>
	/// <returns>An unconnected Discord client.</returns>
	private static DiscordClient CreateClient(ILoggerFactory factory)
		=> new(new DiscordConfiguration
		{
			MockEndpoints = new() { RestBaseUri = new("http://127.0.0.1") },
			EnableLibraryDeveloperMode = true,
			Logging = new() { LoggerFactory = factory }
		});

	/// <summary>
	///     Records only JSON reader errors, with a separate queue for each client.
	/// </summary>
	private sealed class ErrorRecorder : ILogger, ILoggerProvider
	{
		/// <summary>
		///     Gets the JSON paths reported by this client.
		/// </summary>
		public ConcurrentQueue<string> Paths { get; } = new();

		/// <inheritdoc />
		public ILogger CreateLogger(string categoryName) => this;

		/// <inheritdoc />
		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

		/// <inheritdoc />
		public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Error;

		/// <inheritdoc />
		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
		{
			if (exception is JsonReaderException { Path: { } path })
				this.Paths.Enqueue(path);
		}

		/// <inheritdoc />
		public void Dispose()
		{ }
	}
}
