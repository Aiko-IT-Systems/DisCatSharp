DisCatSharp Release Notes

	- Added `DiscordInvite.TargetUserType` for Discord's `target_user_type` invite field.
	- Reused JSON type contracts across API responses instead of rebuilding them for each response.
	- Added opt-in loopback REST and Gateway endpoints for benchmarks and integration tests.
	- Added an experimental guild lookup for App Channel eligibility, including Discord's reason when an app is unsupported.
	- Corrected the documented values for embedded application surfaces.
	- Fixed Discord client disposal skipping registered extensions.
	- Added AVIF detection and opt-in CDN formats for avatars, banners, guild images, custom emoji, and other supported assets.
	- Exposed the application's bot user separately from its icon and Rich Presence invite cover, and corrected the CDN host for GIF stickers.
	- Added experimental Components V2 thumbnail sizing for section accessories. Discord API support is not yet confirmed.
	- Added experimental modal color picker support: optional defaults and nullable submitted RGB colors.
	- Kept messages and modals readable when Discord sends unrecognized section accessories, label children, or entries in sections and overflow menus.
	- Added Components V2 collapsibles for expandable groups of message components.
	- Fixed webhook sends and edits to include the Components V2 flag and automatically opt in with `with_components=true`.
	- Updated to Sentry SDK 7 while preserving per-client diagnostics
	- Added age-restriction metadata, nullable developer self-labels, and their editability flag to `DiscordApplication`.
	- Added optional project IDs to `DiscordRpcApplication`.
	- Added `DiscordMember.GamingLeaderboardData` for the member's last winning stat, value, week, and streak, as well as the stat and week they currently lead. The data is populated from Discord's member payloads and refreshed on guild member updates.
	- Added `DiscordMessage.Actor` for the user who triggered a message, such as the user who added a bot in a guild join message.
	- Scheduled REST and gateway request continuations asynchronously so callers cannot resume inline on their worker loops.
	- Fixed voice-state updates failing in some time zones when an uncached member has no join timestamp.
	- Added system channel flags for suppressing gaming leaderboard, guild space whiteboard, and guild space music notifications.
	- Added Components V2 overflow menus and menu action items, including validation, interaction payload parsing, and action-row and section-accessory support.
	- Added audio resources to received embeds and clarified when a referenced thread-starter message can be unavailable.
	- Unified Social SDK and lobby operations under `DiscordSocialSdkClient`.
	- Added bot-authenticated Social SDK provisional account, direct-message moderation, application identity, and game-stat profile operations. Provisional token responses are redacted from REST trace logs.
	- Enabled text-channel message helpers and cloning for application channels.
	- Removed .NET 9 support; library and test projects now target .NET 10 and .NET 11.
	- Clarified Discord's permissions for retrieving bans and voice states and for pruning guild members.
	- Added bot and OAuth lobby HTTP operations with typed lobby, member, message, and invite models.
	- Allowed forum post creation in media channels and included uploaded files in forum and media thread creation requests.
	- Added OAuth authorization-response issuer validation for callbacks using Discord's `iss` parameter.
	- Added attachment spoiler request state for uploads and edits, including a message-builder convenience method.
	- Added component media content-scan metadata, self-harm flags, component embed layouts, and resolved-channel app permissions.
	- Fixed global bulk command registration omitting primary entry point descriptions.
	- Added typed audit log support for channel and role position updates, including Discord's merged update count.
	- Updated recognized guild features from Discord's current documentation and published feature list, and corrected the AutoMod spam-link feature mapping.
	- Added application-powered channel creation for guilds where Discord enables the currently undocumented capability.
	- Added current-bot guild listing and a guild-list shard overload for OAuth clients, as required for applications using large-bot sharding. This shard is distinct from a gateway shard ID.
	- Corrected subscription status values to match Discord: `Inactive` is 1 and `Ending` is 2. Consumers relying on the previously reversed numeric values should update their handling and recompile.
	- Fixed misleading startup warnings for already-approved privileged intents. Review diagnostics now require limited-only access and an explicit Discord revocation deadline.
    - Fixed local permission calculations in threads to apply their parent channel's permission overwrites, returning no permissions when the parent is not cached.
    - Added guild and channel permission lookups for members and roles, with member/role helpers and optional implicit channel permissions.
    - Added an embedded NuGet package README across the main DisCatSharp, Attributes, and Analyzer package families.
    - Added `DiscordOAuth2ClientConfiguration` with a configurable shared RSA key-file path and atomic key publication so concurrent OAuth clients reliably load the same key without racing during creation.
    - Stopped exposing OAuth client secrets through public getters on `DiscordOAuth2Client` and `DiscordOAuth2ClientConfiguration`.
    - Fixed `RingBuffer<T>.CopyTo` to respect the `index` parameter and validate that enough free slots exist before copying, preventing silent data corruption.
    - Hardened gateway dispatch: all `GuildsInternal` indexer accesses now use `TryGetValue` guards to prevent `KeyNotFoundException` on late-arriving or missing guild payloads.
    - Synchronized session state during reconnect under `_sessionStateLock` to close a TOCTOU race where `OnHelloAsync` could read a partially-cleared session ID and produce a malformed RESUME payload.
    - Fixed heartbeat skipped-beat counter reset from a no-op `Interlocked.CompareExchange` to `Volatile.Write`, and cancels the old heartbeat loop before starting a new one to prevent task leaks across reconnects.
    - Null-guarded `GetSocketLock` to return `null` instead of throwing before the WebSocket is fully initialized.
    - Made `ReadyGuildIds` thread-safe via a dedicated lock and an atomic `SetReadyGuildIds()` mutator; dispatch now calls the mutator instead of writing directly to the backing set.
    - Narrowed broad `catch (Exception)` blocks to specific exception types (`JsonReaderException`, `ArgumentOutOfRangeException`) in all seven Discord exception wrapper types and `Utilities`.
    - Replaced `Stream.Read` with `Stream.ReadExactly` in `MediaTool` to prevent silent partial reads.
    - Eliminated a redundant `DateTimeOffset` → `DateTime` → `DateTimeOffset` round-trip in `Formatter`, preserving UTC offset fidelity.
    - Added a defensive copy on `AttachmentsInternal` in `DiscordMessage.Attachments` to prevent external callers from mutating cached message state.
    - Capped REST `retry_after` to 3 600 s to guard against adversarially large values from misbehaving proxies or rogue buckets.
    - Linearized concurrent bucket enumeration in `RestClient` with a `.ToList()` snapshot before iteration to prevent `InvalidOperationException` under concurrent request pressure.
    - Fixed `SocketLock.ContinueWith` calls to use `CancellationToken.None` and `TaskScheduler.Default`, preventing ambient sync-context capture and potential deadlocks in UI/ASP.NET contexts.
    - Added `DiscordConfiguration.Validate()`, called from `ConnectAsync` before any network I/O, which throws `InvalidOperationException` when `ShardId ≥ ShardCount`.
    - Clamped `LargeThreshold` to the Discord-specified bot range (50–250) in `DiscordConfiguration`; values outside the range are silently clamped on assignment.
    - Added non-negative validation for `ShardId` and positive validation for `ShardCount` in `DiscordConfiguration` property setters.
    - Replaced fire-and-forget `Task.Run` gateway dispatch with an ordered `Channel<T>` queue and single-consumer loop per shard, guaranteeing FIFO cache and state mutations.
    - Added `GatewayDispatchMode` enum (`ConcurrentHandlers` / `SequentialHandlers`) configurable via `GatewayAdvancedConfiguration.DispatchMode`; defaults to `ConcurrentHandlers` (fire-and-forget user handlers after sequential cache mutations).
    - Routed `PRESENCE_UPDATE` to a dedicated unbounded channel and consumer task, decoupled from the main dispatch queue. Prevents high-volume presence spam from starving other gateway events.
    - Skipped old-presence cloning, event args allocation, and dispatch when no `PresenceUpdated` handlers are registered.
    - Added presence coalescing: the presence consumer drains all immediately available payloads, deduplicates by user ID (latest wins), and processes only the coalesced batch — eliminating redundant cache writes during burst updates.
    - Added 11 internal extension events on `DiscordClient` for reliable, ordered delivery to library extensions before public events fire. Extensions (AppCommands, CommandsNext, Interactivity, Lavalink, Voice) now subscribe to these instead of public events.
    - Moved `Proxy` from `RestConfiguration` to root `DiscordConfiguration` since it applies to both REST and Gateway connections.
    - Moved `EnableLibraryDeveloperMode` from `TelemetryConfiguration` to root `DiscordConfiguration` since it gates behavior beyond telemetry.
    - Audited `NullValueHandling` across 51 serialized properties in 19 entity files: corrected 25 from `Include` to `Ignore` on fields Discord never reads as explicit `null`; preserved `Include` on 26 fields where `null` carries a distinct semantic (ungrouping channels, disconnecting from voice, clearing timeout/gradient/incident restrictions, null-as-boolean role tags, and unicode-vs-custom emoji disambiguation).
    - Fixed `DiscordMember.BanAsync` and `UnbanAsync` to route through `ApiClient` directly, consistent with all other member REST operations.
    - Renamed `deleteMessageDays` to `deleteMessageSeconds` on `DiscordMember.BanAsync` and all `DiscordGuild.BanMemberAsync` overloads; removed the legacy days-to-seconds compatibility shim — the API has always accepted seconds. **Note:** positional callers passing day values must be updated manually; named-argument callers are handled by `DCS1102`.
    - Padded log-level labels to eight characters in `DefaultLogger` for consistent column alignment across log lines.
    - Fixed `DiscordEventArgs` scoped service scope to be properly disposed after event dispatch, preventing scoped service leaks on high-volume bots.
    - Fixed `GUILD_MEMBER_UPDATE` dropping `premium_since` and `joined_at` when updating a cached member, and building an uncached member from the user instead of the transport payload — a member who started boosting while cached kept a stale `DiscordMember.PremiumSince` indefinitely.
    - Overhauled presence caching and added follow-up regression coverage around gateway cache behavior.
    - Added Discord parity updates for store, entitlement, SKU, guild powerup / applied boost, application, audit-log, automod, message-type, and OAuth scope surfaces.
    - Fixed interaction response posting, soundboard cache refresh/list behavior, duplicate application-command execution logging, and several gateway/store dispatch follow-ups.
    - Removed .NET 8 support and aligned the core package with the current target framework matrix.
    - Reworked built-in Sentry telemetry around a per-client diagnostics sink with breadcrumbs, structured tags, better grouping, scrubbed file payload attachments, release/PDB upload support, and package-root stack frame rewriting for code mappings.
    - Added package-level diagnostics participation for built-in extensions and hosting paths, including origin tagging for upstream Lavalink failures.
    - Added gateway telemetry for unknown opcodes, disconnect/session lifecycle, and suppressed dispatch exceptions, plus follow-up fixes for wrapped exception filtering, preserved route-specific grouping, and shard-specific sink metadata.
    - Adjusted Sentry environment tagging so local stable source builds report as `dev` while CI stable builds continue reporting as `production`.
    - Removed the separate `ReportMissingFields` telemetry switch so schema-drift diagnostics now follow `EnableSentry` directly.
    - Prevented the temporary sharded gateway-info client from reusing the parent telemetry sink and emitting spurious session-ended events.
    - Made `DiscordApplicationCommandLocalization.ValidLocales` a static `FrozenSet<string>` for O(1) lookup and zero per-instance allocation.
    - Added `IAsyncDisposable` support across `DiscordClient`, `DiscordShardedClient`, `DiscordOAuth2Client`, and `DiscordWebhookClient`; synchronous `Dispose()` remains for compatibility and delegates to the async path.
    - Added async-disposal migration guidance, including a dedicated documentation article and lifecycle regression coverage for mixed sync/async disposal patterns.
    - Added support for adding and removing user(s) to and from invites

DisCatSharp.Attributes Release Notes

    - No major API additions.
    - Package metadata and target framework alignment were updated alongside the wider .NET 8 removal work.

DisCatSharp.ApplicationCommands Release Notes

    - Scoped application command settings, services, and registration to the owning client or sharded client group. Repeated Gateway READY events share one startup registration pass.
    - Automatic global command publishing runs only on shard zero. Start shard zero before other shards when publishing new global commands; other shards bind commands to the IDs already on Discord.
    - Fixed entry-point command synchronization mutating its comparison snapshot, which could hide handler or description changes.
    - Added dedicated `SlashCommandChecksFailed` and `ContextMenuChecksFailed` events with new event args for modern checks-failed handling.
    - Updated command error flow to use dedicated checks-failed events instead of the older errored-event-only pattern.
    - Included follow-up fixes and regression coverage around application-command checks-failed behavior and execution logging.
    - Added diagnostics-sink reporting for application-command execution, registration, and autocomplete failure paths.
    - Fixed command equality change detection: defensive copies for both source and target, type-based matching for entry points and context menus, and explicit `Optional` clearing for unchanged option fields.
    - Fixed entry point (launch) command registration so it flows through normal create/overwrite/unchanged detection instead of being unconditionally re-created on every startup.
    - Strip built-in localizations from the entry point command when `EnableLocalization` is disabled.
    - Added `RegisterEntryPointCommand()` on `ApplicationCommandsExtension` so consumers can configure entry point properties (description, handler type, contexts, integration types) without hardcoding them.
    - Replaced three wasteful `new ServiceCollection().BuildServiceProvider()` allocations with a shared `EmptyServiceProvider.Instance` singleton.
    - Hardened `ChoiceProvider.Services` with a backing field and `InvalidOperationException` guard when accessed before initialization.
    - Fixed bare `catch` blocks to use filtered `catch (Exception ex)` for proper debugger break behavior.
    - Fixed unsafe `int`/`ulong` casts to use `Convert.ToInt32`/`Convert.ToUInt64` for safe numeric conversion.
    - Normalized `ToLower()` calls to `ToLowerInvariant()` for culture-independent command name handling (including `SlashCommandGroupAttribute`).
    - Improved choice value comparison with numeric normalization (`AreChoiceValuesEqual`) to avoid false change detection between `int`/`long`/`double` representations from JSON.
    - Rewrote `DeepEqualOptions` to collect all option mismatches with per-field diagnostic messages instead of returning on the first difference.
    - Added thread-safe snapshots for public collection properties (`GlobalCommands`, `GuildCommands`).
    - Isolated `resultCommands` from the input `updateList` to prevent mutation of caller-provided data.
    - Migrated to internal extension events for reliable, ordered event delivery from the dispatch pipeline.

DisCatSharp.CommandsNext Release Notes

    - Attached the default message handler after command setup and detached it when the owning client is disposed.
    - No notable feature changes.
    - Package alignment was updated as part of the .NET 8 removal and current framework support refresh.
    - Added diagnostics-sink reporting for command execution failures.
    - Migrated to internal extension events for reliable, ordered event delivery from the dispatch pipeline.

DisCatSharp.Interactivity Release Notes

    - Fixed component and modal waits retaining cancellation callbacks or hanging when their client is disposed.
    - Scheduled wait, collection, and pagination continuations asynchronously when events arrive or cancellation fires.
    - Fixed `ComponentCollectRequest.Collected` never being initialized, which caused `NullReferenceException` on any component collect operation.
    - Replaced non-thread-safe `Dictionary` in `ComponentPaginator` with `ConcurrentDictionary` to prevent race condition corruption during concurrent pagination.
    - Added try-catch blocks around all fire-and-forget `Task.Run` calls in `Paginator` and `Poller` to prevent silent exception swallowing.
    - Fixed `CancellationTokenSource` leak in `GetCancellationToken` by registering a self-disposal callback on the token.
    - Fixed `InteractionPaginationRequest.GetPageAsync` so navigation buttons are properly disabled for single-page pagination and boundary conditions.
    - Removed broken followup-without-ACK path in `ComponentEventWaiter.Handle` that caused Discord API 400 errors on non-matching interactions.
    - Eliminated shared mutable `_builder` field in `ComponentPaginator`; each pagination response now uses a local builder to prevent concurrent corruption.
    - Aligned `PaginationButtons` default custom IDs with their declared constants so custom ID matching works correctly.
    - Removed spam followup messages in `ModalEventWaiter.Handle` for every non-matching interaction event.
    - Fixed dispose-race in `Paginator` and `Poller` where `_client` was set to null before pending `Task.Run` could complete, causing `NullReferenceException`.
    - Replaced reflection-based event lookup in `EventWaiter<T>` with explicit subscribe/unsubscribe delegates for the three known event types; reflection kept only as fallback for the dynamic `WaitForEventArgsAsync<T>` / `CollectEventArgsAsync<T>` public API.
    - Replaced reflection-based event lookup in `ReactionCollector` with direct `+=` / `-=` event subscription matching the pattern `Paginator` and `Poller` already use.
    - Added `lock()` guards around non-atomic read-modify-write operations on `ConcurrentHashSet` in `ReactionCollector` and `PollRequest` to prevent race conditions losing reactions or votes.
    - Fixed multiple enumeration of `IEnumerable<Page>` in `SendPaginatedMessageAsync` / `SendPaginatedResponseAsync` by coercing to `IList<Page>` upfront.
    - Added empty-pages guard (`ArgumentException`) in pagination methods instead of letting `pages.First()` throw an unhelpful exception.
    - Removed dead code `HandleInvalidInteraction` method and unused `_componentInteractionWaiter` / `_modalInteractionWaiter` fields along with their suppressions.
    - `IPaginator` now extends `IDisposable` so paginators held via the interface can be properly disposed.
    - `InteractivityExtension` now implements `IDisposable` with a `_disposed` guard that disposes all nine internal components (waiters, paginators, poller, collector).
    - Added double-dispose guards with `_disposed` flags to `ComponentPaginator`, `PaginationRequest`, `PollRequest`, `ReactionCollectRequest`, `Paginator`, and `Poller`.
    - Replaced unnecessary `await Task.Yield()` calls in `PaginationRequest` with `Task.FromResult` / `Task.CompletedTask`.
    - Renamed confusing `_behaviorBehavior` field to `_buttonBehavior`.
    - `InteractivityHelpers.Recalculate` now throws if all pages lack embeds and preserves content-only pages in the output.
    - Stored `CancellationTokenRegistration` in `ComponentMatchRequest` and `ModalMatchRequest` for proper lifecycle tracking.
    - Added diagnostics-sink reporting for waiter, paginator, poller, and collector exception paths.
    - Migrated to internal extension events for reliable, ordered event delivery from the dispatch pipeline.

DisCatSharp.Common Release Notes

    - Fixed AsyncEvent silently dropping exceptions from handlers that finish before a configured timeout.
    - Fixed the generic AsyncExecutor hanging even when its task had already finished.
    - Fixed typed memory buffer read offsets and stream copies. Both buffers now copy only the bytes read from the current stream position and never write unused capacity.
    - Added the `AsyncEvent<TSender, TArgs>.HasHandlers` property to check whether any handlers are registered.
    - Async manual reset events now signal immediately and schedule pending waiters asynchronously.
    - Shared framework/package alignment was updated with the rest of the solution.

DisCatSharp.Lavalink Release Notes

    - Isolated built-in guild queues per Discord client while retaining tracks across Lavalink reconnects and player recreation on the same client.
    - Scheduled voice setup and queue continuations asynchronously. The next queued track starts after the previous track's post-play hook and repeat bookkeeping finish.
    - Fixed a regression affecting player updates when switching the bot's voice channel while using Lavalink.
    - Included follow-up Lavalink session/internal cleanup and removed obsolete archived Lavalink v1 sources from the maintained tree.
    - Added diagnostics-sink reporting for Lavalink REST, websocket, and connection failures with upstream-origin tagging to distinguish Lavalink server issues from library faults.
    - Migrated to internal extension events for reliable, ordered event delivery from the dispatch pipeline.

DisCatSharp.Voice Release Notes

    - Added a 30-second voice join deadline and cancellation, cleaned up failed joins, and prevented overlapping joins from overwriting one another.
    - Fixed voice connections and reconnects when Discord includes a path in the voice server endpoint, without changing URLs for existing host-only endpoints. (#959)
    - Prevented duplicate voice READY payloads from triggering a second protocol selection in the same session.
    - Scheduled voice setup and playback completion waiters asynchronously to keep their continuations off the gateway and audio loops.
    - Fixed voice handshake failures deadlocking on WebSocket cleanup.
    - Fixed the sole-member DAVE reset to discard the old ratchets and wait for the replacement group to establish.
    - Shipped Windows x64 Release libsodium and rebuilt Linux x64 Opus with the Ubuntu 24.04 glibc baseline. The native workflow now checks architecture and loads each library before bundling.
    - Updated the managed voice bindings to libdave 1.3.0 and tracked the native MLS roster across joins, leaves, and voice resume. Update DisCatSharp.Voice and DisCatSharp.Voice.Natives together.
    - Made UDP discovery cancellable and validate replies before selecting the voice protocol. The default UDP transport accepts datagrams from the configured voice endpoint.
    - Fixed inbound RTP parsing for marker bits, contributing sources, header extensions, and padding. RTCP and non-Opus RTP are ignored.
	- Added voice gateway backend-version requests, server Media Sink Wants notifications, and raw client-reported Clips flags for future media support. Client flags are untrusted and are not recording consent.
	- Added managed Voice Gateway Media Sink Wants (OP 15) policies for receiving all, none, only selected users, or all except selected users. Added typed raw SSRC wants for advanced media clients; both modes survive voice reconnects.
    - Fixed the complete DAVE transition lifecycle: OP21, OP29, and OP30 now prepare receiver transforms and preserve their authoritative transition IDs; nonzero transitions send OP23 before OP22, while transition ID `0` executes immediately without OP23.
    - Corrected OP22 to consume one staged transition and switch only the local sender, without sending OP23 or resetting a successfully prepared MLS group; unknown and duplicate transition IDs are harmless.
    - Corrected DAVE recovery and wire payloads: OP24 now carries only `epoch` and `protocol_version`, failed commits or Welcomes send client-to-server OP31 with the original transition ID, and recovery sends a fresh OP26 while retaining the currently executing media transforms.
    - Preserved media across prepared upgrades, epoch changes, downgrades, and recovery by reusing per-user decryptors with ten-second ratchet/passthrough overlap and by separating DAVE control state from actual sender activity and media readiness.
    - Updated the voice documentation with the corrected prepare → ready → execute sequence, transition and recovery diagrams, media-readiness guidance, and a complete connection/playback example.
    - Fixed voice/lavalink integration regressions around channel switching.
    - Voice native packaging/build settings were refreshed with the wider framework alignment changes.
    - Added diagnostics-sink reporting across voice sender, receiver, keepalive, disconnect, and native-loading failure paths.
    - Migrated to internal extension events for reliable, ordered event delivery from the dispatch pipeline.

DisCatSharp.Experimental Release Notes

    - Stabilized autocomplete interaction value handling.
    - Added documentation/supporting work around newer experimental search-related behavior.

DisCatSharp.Configuration Release Notes

    - No standalone package-specific API additions.
    - Configuration-related framework alignment was refreshed with the rest of the solution.

DisCatSharp.Hosting Release Notes

    - Attached configured extensions before connecting hosted shards so startup events cannot race extension registration.
    - Added diagnostics-sink reporting for hosted-service startup and extension-initialization failures.
    - Hosting package alignment was updated as part of the current framework support refresh.

DisCatSharp.Hosting.DependencyInjection Release Notes

    - No notable feature changes.
    - Dependency injection/hosting package alignment was updated as part of the current framework support refresh.

DisCatSharp.Hosting.AspNetCore Release Notes

    - Added ASP.NET Core dependency-injection registration for the Social SDK client and webhook-message moderation helpers.
    - Stopped exposing OAuth client secrets through public getters on ASP.NET Core OAuth ingress options.

DisCatSharp.Analyzer Release Notes

    - Reworked the analyzer/tooling stack into a NuGet-first workflow with real xUnit/Roslyn regression coverage.
    - Added `DCS2101` as a application-command migration analyzer/code fix with rewrite, split, and manual migration modes..
    - Added `DCS2101` to an error because leaving legacy checks-failed logic on errored events can break consumers.
    - Improved `DCS0201` so the override fixer can update `DiscordConfiguration` across project documents.
    - Updated analyzer packaging so `DisCatSharp.Attributes.dll` is bundled with the analyzer package for Roslyn runtime loading.
    - Added analyzer authoring documentation, diagnostic family guidance, release tracking files, and release workflow support for publishing `DisCatSharp.Analyzer`.
    - Added `DCS1102`, a ban-parameter migration analyzer/code fix: detects `deleteMessageDays:` named arguments on `BanAsync`/`BanMemberAsync` and renames them to `deleteMessageSeconds:`, multiplying integer literals by 86400 automatically.
    - Updated `DCS1201` config property migration to support root-level property targets (empty `NestedPath`) for `Proxy` and `EnableLibraryDeveloperMode`.
    - Added `DCS1301`/`DCS1302` async-disposal migration diagnostics and code fixes for moving from `using`/`.Dispose()` to `await using`/`.DisposeAsync()` on DisCatSharp client types.
