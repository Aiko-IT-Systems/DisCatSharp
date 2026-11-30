using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.Common;
using DisCatSharp.Entities;
using DisCatSharp.Enums;
using DisCatSharp.EventArgs;
using DisCatSharp.Net.Abstractions;
using DisCatSharp.Net.AuditLogs;
using DisCatSharp.Net.Serialization;

using Microsoft.Extensions.Logging;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DisCatSharp;

/// <summary>
///     Represents the dispatch handler.
/// </summary>
public sealed partial class DiscordClient
{
	#region Dispatch Handler

	/// <summary>
	///     Handles the dispatch payloads.
	/// </summary>
	/// <param name="payload">The payload.</param>
	internal async Task HandleDispatchAsync(GatewayPayload payload)
	{
		if (payload.Data is not JObject dat)
		{
			this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Invalid payload body (this message is probably safe to ignore); opcode: {op} event: {event}; payload: {payload}", payload.OpCode, payload.EventName, payload.Data);
			return;
		}

		if (this.DiagnosticsSink.IsEnabled)
			this.DiagnosticsSink.AddBreadcrumb("DisCatSharp", "dispatch", $"Dispatch: {payload.EventName}", Telemetry.DiagnosticSeverity.Debug, new Dictionary<string, string>
			{
				["event_name"] = payload.EventName ?? "unknown"
			});

		if ((this.Configuration?.EnableLibraryDeveloperMode ?? false) || (this.Configuration?.Diagnostics.EnablePayloadReceivedEvent ?? false))
			await this._payloadReceived.InvokeAsync(this, new(this.ServiceProvider)
			{
				EventName = payload.EventName,
				PayloadObject = dat
			}).ConfigureAwait(false);

		#region Default objects

		var payloadString = dat.ToString();
		DiscordChannel chn;
		ulong gid;
		ulong cid;
		ulong uid;
		DiscordStageInstance stg = default;
		DiscordIntegration itg = default;
		DiscordThreadChannel trd = default;
		DiscordThreadChannelMember trdm = default;
		DiscordScheduledEvent gse = default;
		DiscordScheduledEventException gsee = default;
		TransportUser usr = default;
		TransportMember mbr = default;
		TransportUser refUsr = default;
		TransportMember refMbr = default;
		DiscordApplicationCommand ac = default;
		DiscordEntitlement ent = default;
		DiscordSubscription sub = default;
		JToken rawMbr = default;
		DiscordGuildJoinRequest joinRequest = default;
		JoinRequestStatusType joinRequestStatusType = default;
		var rawRefMsg = dat["referenced_message"]; // TODO: Can we remove this?

		#endregion

		switch (payload.EventName.ToLowerInvariant())
		{
			#region Gateway Status

			case "ready":
				var glds = (JArray)dat["guilds"]!;
				await this.OnReadyEventAsync(dat!.ToObject<ReadyPayload>()!, glds).ConfigureAwait(false);
				break;

			case "resumed":
				await this.OnResumedAsync().ConfigureAwait(false);
				break;

			#endregion

			#region Channel

			case "channel_create":
				chn = DiscordJson.DeserializeObject<DiscordChannel>(payloadString, this);
				await this.OnChannelCreateEventAsync(chn).ConfigureAwait(false);
				break;

			case "channel_update":
				chn = DiscordJson.DeserializeObject<DiscordChannel>(payloadString, this);
				await this.OnChannelUpdateEventAsync(chn).ConfigureAwait(false);
				break;

			case "channel_delete":
				chn = DiscordJson.DeserializeObject<DiscordChannel>(payloadString, this);
				await this.OnChannelDeleteEventAsync(chn.IsPrivate ? chn as DiscordDmChannel : chn).ConfigureAwait(false);
				break;

			case "channel_pins_update":
				cid = (ulong)dat["channel_id"]!;
				var ts = (string)dat["last_pin_timestamp"]!;
				await this.OnChannelPinsUpdateAsync((ulong?)dat["guild_id"], cid, ts != null ? DateTimeOffset.Parse(ts, CultureInfo.InvariantCulture) : default(DateTimeOffset?)).ConfigureAwait(false);
				break;

			case "voice_channel_status_update":
				cid = (ulong)dat["id"]!;
				var voiceChannelStatus = (string?)dat["status"]!;
				await this.OnVoiceChannelStatusUpdateAsync((ulong)dat["guild_id"], cid, voiceChannelStatus).ConfigureAwait(false);
				break;

			case "voice_channel_start_time_update":
				cid = (ulong)dat["id"]!;
				gid = (ulong)dat["guild_id"]!;
				var voiceStartTime = (string?)dat["start_time"]!;
				await this.OnVoiceChannelStartTimeUpdateAsync(gid, cid, voiceStartTime != null ? DateTimeOffset.Parse(voiceStartTime, CultureInfo.InvariantCulture) : null).ConfigureAwait(false);
				break;

			case "channel_topic_update":
				// It's fired incorrectly.
				break;

			#endregion

			#region Guild

			case "guild_create":
				await this.OnGuildCreateEventAsync(dat.ToDiscordObject<DiscordGuild>(), (JArray)dat["members"]!, dat["presences"]!.ToDiscordObject<IEnumerable<DiscordPresence>>(), dat["soundboard_sounds"] is not null).ConfigureAwait(false);
				break;

			case "guild_update":
				await this.OnGuildUpdateEventAsync(dat.ToDiscordObject<DiscordGuild>(), (JArray)dat["members"]!, dat["soundboard_sounds"] is not null).ConfigureAwait(false);
				break;

			case "guild_delete":
				await this.OnGuildDeleteEventAsync(DiscordJson.DeserializeObject<DiscordGuild>(payloadString, this)).ConfigureAwait(false);
				break;

			case "guild_audit_log_entry_create":
				gid = (ulong)dat["guild_id"]!;
				dat.Remove("guild_id");
				if (!this.GuildsInternal.TryGetValue(gid, out var gaGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildAuditLogEntryCreateEventAsync(gaGuild, dat).ConfigureAwait(false);
				break;

			case "guild_sync":
				gid = (ulong)dat["id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var gsGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildSyncEventAsync(gsGuild, (bool)dat["large"]!, (JArray)dat["members"]!, dat["presences"]!.ToDiscordObject<IEnumerable<DiscordPresence>>()).ConfigureAwait(false);
				break;

			case "guild_emojis_update":
				gid = (ulong)dat["guild_id"]!;
				var ems = dat["emojis"]!.ToObject<IEnumerable<DiscordEmoji>>()!;
				if (!this.GuildsInternal.TryGetValue(gid, out var geGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildEmojisUpdateEventAsync(geGuild, ems).ConfigureAwait(false);
				break;

			case "guild_stickers_update":
				gid = (ulong)dat["guild_id"]!;
				var strs = dat["stickers"]!.ToDiscordObject<IEnumerable<DiscordSticker>>();
				await this.OnStickersUpdatedAsync(strs, gid).ConfigureAwait(false);
				break;

			case "guild_integrations_update":
				gid = (ulong)dat["guild_id"]!;

				// discord fires this event inconsistently if the current user leaves a guild.
				if (!this.GuildsInternal.TryGetValue(gid, out var value))
					return;

				await this.OnGuildIntegrationsUpdateEventAsync(value).ConfigureAwait(false);
				break;

			case "guild_applied_boosts_update":
				gid = (ulong)dat["guild_id"]!;
				uid = (ulong)dat["user_id"]!;
				var pauseEndsAt = dat["pause_ends_at"]?.ToObject<DateTimeOffset?>();
				var endsAt = dat["ends_at"]?.ToObject<DateTimeOffset?>();
				var ended = dat["ended"].ToObject<bool>();
				if (!this.GuildsInternal.TryGetValue(gid, out var gabGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildAppliedBoostsUpdateEventAsync((ulong)dat["id"], gabGuild, uid, pauseEndsAt, endsAt, ended).ConfigureAwait(false);
				break;

			case "guild_applied_boosts_create":
				gid = (ulong)dat["guild_id"]!;
				uid = (ulong)dat["user_id"]!;
				var createdPauseEndsAt = dat["pause_ends_at"]?.ToObject<DateTimeOffset?>();
				var createdEndsAt = dat["ends_at"]?.ToObject<DateTimeOffset?>();
				var createdEnded = dat["ended"]?.ToObject<bool>() ?? false;
				await this.OnGuildAppliedBoostsCreateEventAsync((ulong)dat["id"], gid, uid, createdPauseEndsAt, createdEndsAt, createdEnded).ConfigureAwait(false);
				break;

			case "guild_applied_boosts_delete":
				gid = (ulong)dat["guild_id"]!;
				uid = (ulong)dat["user_id"]!;
				var deletedPauseEndsAt = dat["pause_ends_at"]?.ToObject<DateTimeOffset?>();
				var deletedEndsAt = dat["ends_at"]?.ToObject<DateTimeOffset?>();
				var deletedEnded = dat["ended"]?.ToObject<bool>() ?? false;
				await this.OnGuildAppliedBoostsDeleteEventAsync((ulong)dat["id"], gid, uid, deletedPauseEndsAt, deletedEndsAt, deletedEnded).ConfigureAwait(false);
				break;

			case "guild_powerup_entitlements_create":
				gid = (ulong)dat["guild_id"]!;
				await this.OnGuildPowerupEntitlementsCreateEventAsync(DiscordJson.DeserializeIEnumerableObject<List<DiscordEntitlement>>(dat["entitlements"]!.ToString(), this), gid).ConfigureAwait(false);
				break;

			case "guild_powerup_entitlements_delete":
				gid = (ulong)dat["guild_id"]!;
				await this.OnGuildPowerupEntitlementsDeleteEventAsync(DiscordJson.DeserializeIEnumerableObject<List<DiscordEntitlement>>(dat["entitlements"]!.ToString(), this), gid).ConfigureAwait(false);
				break;

			#endregion

			#region Guild Automod

			case "auto_moderation_rule_create":
				await this.OnAutomodRuleCreated(dat.ToDiscordObject<AutomodRule>()).ConfigureAwait(false);
				break;
			case "auto_moderation_rule_update":
				await this.OnAutomodRuleUpdated(dat.ToDiscordObject<AutomodRule>()).ConfigureAwait(false);
				break;
			case "auto_moderation_rule_delete":
				await this.OnAutomodRuleDeleted(dat.ToDiscordObject<AutomodRule>()).ConfigureAwait(false);
				break;
			case "auto_moderation_action_execution":
				gid = (ulong)dat["guild_id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var amGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnAutomodActionExecuted(amGuild, dat).ConfigureAwait(false);
				break;

			#endregion

			#region Guild Ban

			case "guild_ban_add":
				usr = DiscordJson.DeserializeObject<TransportUser>(dat["user"]!.ToString(), this);
				gid = (ulong)dat["guild_id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var gbaGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildBanAddEventAsync(usr, gbaGuild).ConfigureAwait(false);
				break;

			case "guild_ban_remove":
				usr = DiscordJson.DeserializeObject<TransportUser>(dat["user"]!.ToString(), this);
				gid = (ulong)dat["guild_id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var gbrGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildBanRemoveEventAsync(usr, gbrGuild).ConfigureAwait(false);
				break;

			#endregion

			#region Guild Event

			case "guild_scheduled_event_create":
				gse = DiscordJson.DeserializeObject<DiscordScheduledEvent>(payloadString, this);
				gid = (ulong)dat["guild_id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var gsecGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildScheduledEventCreateEventAsync(gse, gsecGuild).ConfigureAwait(false);
				break;

			case "guild_scheduled_event_update":
				gse = DiscordJson.DeserializeObject<DiscordScheduledEvent>(payloadString, this);
				gid = (ulong)dat["guild_id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var gseuGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildScheduledEventUpdateEventAsync(gse, gseuGuild).ConfigureAwait(false);
				break;

			case "guild_scheduled_event_delete":
				gse = DiscordJson.DeserializeObject<DiscordScheduledEvent>(payloadString, this);
				gid = (ulong)dat["guild_id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var gsedGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildScheduledEventDeleteEventAsync(gse, gsedGuild).ConfigureAwait(false);
				break;

			case "guild_scheduled_event_user_add":
				gid = (ulong)dat["guild_id"]!;
				uid = (ulong)dat["user_id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var gsuaGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildScheduledEventUserAddedEventAsync((ulong)dat["guild_scheduled_event_id"]!, uid, (ulong?)dat["guild_scheduled_event_exception_id"], gsuaGuild).ConfigureAwait(false);
				break;

			case "guild_scheduled_event_user_remove":
				gid = (ulong)dat["guild_id"]!;
				uid = (ulong)dat["user_id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var gsurGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildScheduledEventUserRemovedEventAsync((ulong)dat["guild_scheduled_event_id"]!, uid, (ulong?)dat["guild_scheduled_event_exception_id"], gsurGuild).ConfigureAwait(false);
				break;

			case "guild_scheduled_event_exception_create":
				gsee = DiscordJson.DeserializeObject<DiscordScheduledEventException>(payloadString, this);
				gid = (ulong)dat["guild_id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var gseecGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildScheduledEventExceptionCreateEventAsync(gsee, gseecGuild).ConfigureAwait(false);
				break;

			case "guild_scheduled_event_exception_update":
				gsee = DiscordJson.DeserializeObject<DiscordScheduledEventException>(payloadString, this);
				gid = (ulong)dat["guild_id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var gseeuGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildScheduledEventExceptionUpdateEventAsync(gsee, gseeuGuild).ConfigureAwait(false);
				break;

			case "guild_scheduled_event_exception_delete":
				gsee = DiscordJson.DeserializeObject<DiscordScheduledEventException>(payloadString, this);
				gid = (ulong)dat["guild_id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var gsedeGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildScheduledEventExceptionDeleteEventAsync(gsee, gsedeGuild).ConfigureAwait(false);
				break;

			#endregion

			#region Guild Integration

			case "integration_create":
				gid = (ulong)dat["guild_id"]!;
				itg = DiscordJson.DeserializeObject<DiscordIntegration>(payloadString, this);

				// discord fires this event inconsistently if the current user leaves a guild.
				if (!this.GuildsInternal.TryGetValue(gid, out var icGuildVal))
					return;

				await this.OnGuildIntegrationCreateEventAsync(icGuildVal, itg).ConfigureAwait(false);
				break;

			case "integration_update":
				gid = (ulong)dat["guild_id"]!;
				itg = DiscordJson.DeserializeObject<DiscordIntegration>(payloadString, this);

				// discord fires this event inconsistently if the current user leaves a guild.
				if (!this.GuildsInternal.TryGetValue(gid, out var iuGuildVal))
					return;

				await this.OnGuildIntegrationUpdateEventAsync(iuGuildVal, itg).ConfigureAwait(false);
				break;

			case "integration_delete":
				gid = (ulong)dat["guild_id"]!;

				// discord fires this event inconsistently if the current user leaves a guild.
				if (!this.GuildsInternal.TryGetValue(gid, out var idGuildVal))
					return;

				await this.OnGuildIntegrationDeleteEventAsync(idGuildVal, (ulong)dat["id"], (ulong?)dat["application_id"]).ConfigureAwait(false);
				break;

			#endregion

			#region Guild Member

			case "guild_member_add":
				gid = (ulong)dat["guild_id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var gmaGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildMemberAddEventAsync(DiscordJson.DeserializeObject<TransportMember>(payloadString, this), gmaGuild).ConfigureAwait(false);
				break;

			case "guild_member_remove":
				gid = (ulong)dat["guild_id"]!;
				usr = DiscordJson.DeserializeObject<TransportUser>(dat["user"]!.ToString(), this);

				if (!this.GuildsInternal.TryGetValue(gid, out var gmrGuildVal))
				{
					// discord fires this event inconsistently if the current user leaves a guild.
					if (usr.Id != this.CurrentUser.Id)
						this.Logger.LogError(LoggerEvents.WebSocketReceive, "Could not find {0} in guild cache", gid);
					return;
				}

				await this.OnGuildMemberRemoveEventAsync(usr, gmrGuildVal).ConfigureAwait(false);
				break;

			case "guild_member_update":
				gid = (ulong)dat["guild_id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var gmuGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildMemberUpdateEventAsync(DiscordJson.DeserializeObject<TransportMember>(payloadString, this), gmuGuild, dat["roles"]!.ToObject<IEnumerable<ulong>>()!, (string)dat["nick"]!, (bool?)dat["pending"]).ConfigureAwait(false);
				break;

			case "guild_members_chunk":
				await this.OnGuildMembersChunkEventAsync(dat).ConfigureAwait(false);
				break;

			#endregion

			#region Guild Role

			case "guild_role_create":
				gid = (ulong)dat["guild_id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var grcGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildRoleCreateEventAsync(DiscordJson.DeserializeObject<DiscordRole>(dat["role"]!.ToString(), this), grcGuild).ConfigureAwait(false);
				break;

			case "guild_role_update":
				gid = (ulong)dat["guild_id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var gruGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildRoleUpdateEventAsync(DiscordJson.DeserializeObject<DiscordRole>(dat["role"]!.ToString(), this), gruGuild).ConfigureAwait(false);
				break;

			case "guild_role_delete":
				gid = (ulong)dat["guild_id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var grdGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnGuildRoleDeleteEventAsync((ulong)dat["role_id"]!, grdGuild).ConfigureAwait(false);
				break;

			#endregion

			#region Soundboard Sounds

			case "guild_soundboard_sound_create":
				gid = (ulong)dat["guild_id"]!;
				await this.OnGuildSoundboardSoundCreateEventAsync(DiscordJson.DeserializeObject<DiscordSoundboardSound>(dat.ToString(), this), gid).ConfigureAwait(false);
				break;

			case "guild_soundboard_sound_update":
				gid = (ulong)dat["guild_id"]!;
				await this.OnGuildSoundboardSoundUpdateEventAsync(DiscordJson.DeserializeObject<DiscordSoundboardSound>(dat.ToString(), this), gid).ConfigureAwait(false);
				break;

			case "guild_soundboard_sound_delete":
				gid = (ulong)dat["guild_id"]!;
				await this.OnGuildSoundboardSoundDeleteEventAsync(Convert.ToUInt64(dat["sound_id"]!.ToString()), gid).ConfigureAwait(false);
				break;

			case "guild_soundboard_sounds_update":
				gid = (ulong)dat["guild_id"]!;
				await this.OnGuildSoundboardSoundsUpdateEventAsync(DiscordJson.DeserializeIEnumerableObject<List<DiscordSoundboardSound>>(dat["soundboard_sounds"]!.ToString(), this), gid).ConfigureAwait(false);
				break;

			case "soundboard_sounds":
				gid = (ulong)dat["guild_id"]!;
				var sounds = DiscordJson.DeserializeIEnumerableObject<List<DiscordSoundboardSound>>(dat["soundboard_sounds"].ToString(), this);
				await this.OnSoundboardSoundsEventAsync(sounds, gid).ConfigureAwait(false);
				break;

			#endregion

			case "channel_info":
				gid = (ulong)dat["guild_id"]!;
				var channelInfos = DiscordJson.DeserializeIEnumerableObject<List<DiscordChannelInfo>>(dat["channels"]!.ToString(), this);
				await this.OnChannelInfoEventAsync(channelInfos, gid).ConfigureAwait(false);
				break;

			#region Guild Member Applications

			// TODO: This is so fucked..
			case "guild_join_request_create":
				gid = (ulong)dat["guild_id"]!;
				joinRequestStatusType = dat["status"]?.ToDiscordObject<JoinRequestStatusType>() ?? JoinRequestStatusType.Unknown;
				joinRequest = dat["request"].ToDiscordObject<DiscordGuildJoinRequest>();
				await this.OnGuildJoinRequestCreateAsync(this.Guilds[gid], joinRequestStatusType, joinRequest).ConfigureAwait(false);
				break;
			case "guild_join_request_update":
				gid = (ulong)dat["guild_id"]!;
				joinRequestStatusType = dat["status"]?.ToDiscordObject<JoinRequestStatusType>() ?? JoinRequestStatusType.Unknown;
				joinRequest = dat["request"].ToDiscordObject<DiscordGuildJoinRequest>();
				if (joinRequestStatusType == JoinRequestStatusType.Submitted)
					await this.OnGuildJoinRequestCreateAsync(this.Guilds[gid], joinRequestStatusType, joinRequest).ConfigureAwait(false);
				else
					await this.OnGuildJoinRequestUpdateAsync(this.Guilds[gid], joinRequestStatusType, joinRequest).ConfigureAwait(false);
				break;
			case "guild_join_request_delete":
				gid = (ulong)dat["guild_id"]!;
				uid = (ulong)dat["user_id"]!;
				var requestId = (ulong)dat["id"]!;
				await this.OnGuildJoinRequestDeleteAsync(requestId, uid, this.Guilds[gid]).ConfigureAwait(false);
				break;

			#endregion

			#region Invite

			case "invite_create":
				gid = (ulong)dat["guild_id"]!;
				cid = (ulong)dat["channel_id"]!;
				await this.OnInviteCreateEventAsync(cid, gid, DiscordJson.DeserializeObject<DiscordInvite>(payloadString, this)).ConfigureAwait(false);
				break;

			case "invite_delete":
				gid = (ulong)dat["guild_id"]!;
				cid = (ulong)dat["channel_id"]!;
				await this.OnInviteDeleteEventAsync(cid, gid, dat).ConfigureAwait(false);
				break;

			#endregion

			#region Message

			case "message_ack":
				cid = (ulong)dat["channel_id"]!;
				var mid = (ulong)dat["message_id"]!;
				await this.OnMessageAckEventAsync(this.InternalGetCachedChannel(cid) ?? this.InternalGetCachedThread(cid), mid).ConfigureAwait(false);
				break;

			case "message_create":
				rawMbr = dat["member"]!;

				if (rawMbr != null!)
					mbr = DiscordJson.DeserializeObject<TransportMember>(rawMbr.ToString(), this);

				if (rawRefMsg is { HasValues: true })
				{
					if (rawRefMsg.SelectToken("author") != null)
						refUsr = DiscordJson.DeserializeObject<TransportUser>(rawRefMsg.SelectToken("author")!.ToString(), this);

					if (rawRefMsg.SelectToken("member") != null)
						refMbr = DiscordJson.DeserializeObject<TransportMember>(rawRefMsg.SelectToken("member")!.ToString(), this);
				}

				await this.OnMessageCreateEventAsync(dat.ToDiscordObject<DiscordMessage>(), dat["author"]!.ToObject<TransportUser>(), mbr!, refUsr!, refMbr!).ConfigureAwait(false);
				break;

			case "message_update":
				rawMbr = dat["member"]!;

				if (rawMbr != null!)
					mbr = DiscordJson.DeserializeObject<TransportMember>(rawMbr.ToString(), this);

				if (rawRefMsg is { HasValues: true })
				{
					if (rawRefMsg.SelectToken("author") != null)
						refUsr = DiscordJson.DeserializeObject<TransportUser>(rawRefMsg.SelectToken("author")!.ToString(), this);

					if (rawRefMsg.SelectToken("member") != null)
						refMbr = DiscordJson.DeserializeObject<TransportMember>(rawRefMsg.SelectToken("member")!.ToString(), this);
				}

				await this.OnMessageUpdateEventAsync(DiscordJson.DeserializeObject<DiscordMessage>(payloadString, this), dat, dat["author"] != null ? DiscordJson.DeserializeObject<TransportUser>(dat["author"]!.ToString(), this) : null!, mbr!, refUsr!, refMbr!).ConfigureAwait(false);
				break;

			// delete event does *not* include message object
			case "message_delete":
				await this.OnMessageDeleteEventAsync((ulong)dat["id"]!, (ulong)dat["channel_id"]!, (ulong?)dat["guild_id"]).ConfigureAwait(false);
				break;

			case "message_delete_bulk":
				await this.OnMessageBulkDeleteEventAsync(dat["ids"]!.ToObject<ulong[]>()!, (ulong)dat["channel_id"]!, (ulong?)dat["guild_id"]).ConfigureAwait(false);
				break;
			case "message_poll_vote_add":
				await this.OnMessagePollVoteAddEventAsync(dat).ConfigureAwait(false);
				break;
			case "message_poll_vote_remove":
				await this.OnMessagePollVoteRemoveEventAsync(dat).ConfigureAwait(false);
				break;

			#endregion

			#region Message Reaction

			case "message_reaction_add":
				rawMbr = dat["member"]!;

				if (rawMbr != null)
					mbr = DiscordJson.DeserializeObject<TransportMember>(rawMbr.ToString(), this);
				// TODO: Add burst stuff
				await this.OnMessageReactionAddAsync((ulong)dat["user_id"]!, (ulong)dat["message_id"]!, (ulong)dat["channel_id"]!, (ulong?)dat["guild_id"], mbr, DiscordJson.DeserializeObject<DiscordEmoji>(dat["emoji"]!.ToString(), this), (bool)dat["burst"]!).ConfigureAwait(false);
				break;

			case "message_reaction_remove":
				await this.OnMessageReactionRemoveAsync((ulong)dat["user_id"]!, (ulong)dat["message_id"]!, (ulong)dat["channel_id"]!, (ulong?)dat["guild_id"], DiscordJson.DeserializeObject<DiscordEmoji>(dat["emoji"]!.ToString(), this), (bool)dat["burst"]!).ConfigureAwait(false);
				break;

			case "message_reaction_remove_all":
				await this.OnMessageReactionRemoveAllAsync((ulong)dat["message_id"]!, (ulong)dat["channel_id"]!, (ulong?)dat["guild_id"]).ConfigureAwait(false);
				break;

			case "message_reaction_remove_emoji":
				await this.OnMessageReactionRemoveEmojiAsync((ulong)dat["message_id"]!, (ulong)dat["channel_id"]!, (ulong)dat["guild_id"]!, DiscordJson.DeserializeObject<DiscordEmoji>(dat["emoji"]!.ToString(), this)).ConfigureAwait(false);
				break;

			#endregion

			#region Stage Instance

			case "stage_instance_create":
				stg = DiscordJson.DeserializeObject<DiscordStageInstance>(payloadString, this);
				await this.OnStageInstanceCreateEventAsync(stg).ConfigureAwait(false);
				break;

			case "stage_instance_update":
				stg = DiscordJson.DeserializeObject<DiscordStageInstance>(payloadString, this);
				await this.OnStageInstanceUpdateEventAsync(stg).ConfigureAwait(false);
				break;

			case "stage_instance_delete":
				stg = DiscordJson.DeserializeObject<DiscordStageInstance>(payloadString, this);
				await this.OnStageInstanceDeleteEventAsync(stg).ConfigureAwait(false);
				break;

			#endregion

			#region Thread

			case "thread_create":
				trd = DiscordJson.DeserializeObject<DiscordThreadChannel>(payloadString, this);
				await this.OnThreadCreateEventAsync(trd).ConfigureAwait(false);
				break;

			case "thread_update":
				trd = DiscordJson.DeserializeObject<DiscordThreadChannel>(payloadString, this);
				await this.OnThreadUpdateEventAsync(trd).ConfigureAwait(false);
				break;

			case "thread_delete":
				trd = DiscordJson.DeserializeObject<DiscordThreadChannel>(payloadString, this);
				await this.OnThreadDeleteEventAsync(trd).ConfigureAwait(false);
				break;

			case "thread_list_sync":
				gid = (ulong)dat["guild_id"]!;
				var trds = DiscordJson.DeserializeIEnumerableObject<IReadOnlyList<DiscordThreadChannel>>(dat["threads"]!.ToString(), this);
				var trms = DiscordJson.DeserializeIEnumerableObject<IReadOnlyList<DiscordThreadChannelMember>>(dat["members"]!.ToString(), this);
				if (!this.GuildsInternal.TryGetValue(gid, out var tlsGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnThreadListSyncEventAsync(tlsGuild, dat["channel_ids"]!.ToObject<IReadOnlyList<ulong?>>()!, trds, trms).ConfigureAwait(false);
				break;

			case "thread_member_update":
				trdm = DiscordJson.DeserializeObject<DiscordThreadChannelMember>(payloadString, this);
				await this.OnThreadMemberUpdateEventAsync(trdm).ConfigureAwait(false);
				break;

			case "thread_members_update":
				gid = (ulong)dat["guild_id"]!;

				if (!this.GuildsInternal.TryGetValue(gid, out var tmuGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnThreadMembersUpdateEventAsync(tmuGuild, (ulong)dat["id"]!, (JArray)dat["added_members"]!, (JArray)dat["removed_member_ids"]!, (int)dat["member_count"]!).ConfigureAwait(false);
				break;

			#endregion

			#region Activities

			case "embedded_activity_update":
				gid = (ulong)dat["guild_id"]!;
				cid = (ulong)dat["channel_id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var eauGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnEmbeddedActivityUpdateAsync((JObject)dat["embedded_activity"]!, eauGuild, cid, (JArray)dat["users"]!, (ulong)dat["embedded_activity"]["application_id"]!).ConfigureAwait(false);
				break;

			#endregion

			#region User/Presence Update

			case "presence_update":
				// NOTE: Under normal operation, PRESENCE_UPDATE payloads are routed to the
				// dedicated presence channel and handled by PresenceConsumerLoopAsync.
				// This case exists only as a fallback for direct HandleDispatchAsync calls.
				await this.OnPresenceUpdateEventAsync(dat, (JObject)dat["user"]!).ConfigureAwait(false);
				break;

			case "user_settings_update":
				usr = DiscordJson.DeserializeObject<TransportUser>(payloadString, this);
				await this.OnUserSettingsUpdateEventAsync(usr).ConfigureAwait(false);
				break;

			case "user_update":
				usr = DiscordJson.DeserializeObject<TransportUser>(payloadString, this);
				await this.OnUserUpdateEventAsync(usr).ConfigureAwait(false);
				break;

			#endregion

			#region Voice

			case "voice_state_update":
				await this.OnVoiceStateUpdateEventAsync(dat).ConfigureAwait(false);
				break;

			case "voice_server_update":
				gid = (ulong)dat["guild_id"]!;
				if (!this.GuildsInternal.TryGetValue(gid, out var vsuGuild))
				{
					this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received event for unknown guild {GuildId}, skipping.", gid);
					return;
				}
				await this.OnVoiceServerUpdateEventAsync((string)dat["endpoint"]!, (string)dat["token"]!, vsuGuild).ConfigureAwait(false);
				break;

			case "voice_channel_effect_send":
				gid = (ulong)dat["guild_id"]!;
				cid = (ulong)dat["channel_id"]!;
				uid = (ulong)dat["user_id"]!;
				await this.OnVoiceChannelEffectSendEventAsync(gid, cid, uid, dat);
				break;

			case "stream_create":
			case "stream_server_update":
			case "stream_update":
			case "stream_delete":
				await this.InternalStreamGatewayEvent.InvokeAsync(this, new(payload.EventName.ToLowerInvariant(), dat)).ConfigureAwait(false);
				break;

			#endregion

			#region Interaction/Integration/Application

			case "interaction_create":
				rawMbr = dat["member"]!;

				if (rawMbr != null)
				{
					mbr = DiscordJson.DeserializeObject<TransportMember>(rawMbr.ToString(), this);
					usr = mbr.User;
				}
				else
					usr = DiscordJson.DeserializeObject<TransportUser>(dat["user"]!.ToString(), this);

				cid = (ulong)dat["channel_id"]!;
				// Console.WriteLine(dat.ToString()); // Get raw interaction payload.
				await this.OnInteractionCreateAsync((ulong?)dat["guild_id"], cid, usr, mbr, DiscordJson.DeserializeObject<DiscordInteraction>(payloadString, this), payloadString).ConfigureAwait(false);
				break;

			case "application_command_create":
				ac = DiscordJson.DeserializeObject<DiscordApplicationCommand>(payloadString, this);
				await this.OnApplicationCommandCreateAsync(ac, (ulong?)dat["guild_id"]).ConfigureAwait(false);
				break;

			case "application_command_update":
				ac = DiscordJson.DeserializeObject<DiscordApplicationCommand>(payloadString, this);
				await this.OnApplicationCommandUpdateAsync(ac, (ulong?)dat["guild_id"]).ConfigureAwait(false);
				break;

			case "application_command_delete":
				ac = DiscordJson.DeserializeObject<DiscordApplicationCommand>(payloadString, this);
				await this.OnApplicationCommandDeleteAsync(ac, (ulong?)dat["guild_id"]).ConfigureAwait(false);
				break;

			case "guild_application_command_counts_update":
				var counts = dat["application_command_counts"];
				await this.OnGuildApplicationCommandCountsUpdateAsync((int)counts["1"], (int)counts["2"], (int)counts["3"], (ulong)dat["guild_id"]).ConfigureAwait(false);
				break;

			case "guild_application_command_index_update":
				// TODO: Implement.
				break;

			case "application_command_permissions_update":
				var aid = (ulong)dat["application_id"]!;
				if (aid != this.CurrentApplication.Id)
					return;

				var pms = DiscordJson.DeserializeIEnumerableObject<IEnumerable<DiscordApplicationCommandPermission>>(dat["permissions"]!.ToString(), this);
				gid = (ulong)dat["guild_id"]!;
				await this.OnApplicationCommandPermissionsUpdateAsync(pms, (ulong)dat["id"]!, gid, aid).ConfigureAwait(false);
				break;

			#endregion

			#region Misc

			case "gift_code_update": //Not supposed to be dispatched to bots
				break;

			case "typing_start":
				cid = (ulong)dat["channel_id"];
				rawMbr = dat["member"];

				if (rawMbr != null)
					mbr = DiscordJson.DeserializeObject<TransportMember>(rawMbr.ToString(), this);

				await this.OnTypingStartEventAsync((ulong)dat["user_id"], cid, this.InternalGetCachedChannel(cid) ?? this.InternalGetCachedThread(cid), (ulong?)dat["guild_id"], Utilities.GetDateTimeOffset((long)dat["timestamp"]), mbr).ConfigureAwait(false);
				break;

			case "webhooks_update":
				gid = (ulong)dat["guild_id"];
				cid = (ulong)dat["channel_id"];
				await this.OnWebhooksUpdateAsync(cid, gid).ConfigureAwait(false);
				break;

			case "entitlement_create":
				ent = DiscordJson.DeserializeObject<DiscordEntitlement>(payloadString, this);
				await this.OnEntitlementCreateAsync(ent).ConfigureAwait(false);
				break;
			case "entitlement_update":
				ent = DiscordJson.DeserializeObject<DiscordEntitlement>(payloadString, this);
				await this.OnEntitlementUpdateAsync(ent).ConfigureAwait(false);
				break;
			case "entitlement_delete":
				ent = DiscordJson.DeserializeObject<DiscordEntitlement>(payloadString, this);
				await this.OnEntitlementDeleteAsync(ent).ConfigureAwait(false);
				break;
			case "subscription_create":
				sub = DiscordJson.DeserializeObject<DiscordSubscription>(payloadString, this);
				await this.OnSubscriptionCreateAsync(sub).ConfigureAwait(false);
				break;
			case "subscription_update":
				sub = DiscordJson.DeserializeObject<DiscordSubscription>(payloadString, this);
				await this.OnSubscriptionUpdateAsync(sub).ConfigureAwait(false);
				break;

			default:
				await this.OnUnknownEventAsync(payload).ConfigureAwait(false);
				this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Unknown event: {name}\npayload: {payload}", payload.EventName, dat.ToString(Formatting.Indented));
				break;

			#endregion
		}
	}

	#endregion

	#region Private Fields

	/// <summary>
	///     /Gets the resume gateway url.
	/// </summary>
	private string? _resumeGatewayUrl;

	/// <summary>
	///     Gets the session id.
	/// </summary>
	private string? _sessionId;

	/// <summary>
	///     Gets whether the guild download has been completed.
	/// </summary>
	private bool _guildDownloadCompleted = false;

	/// <summary>
	///     Gets the guild download completed lock.
	/// </summary>
	private readonly Lock _guildDownloadCompletedLock = new();

	#endregion

	#region Events

	#region Gateway

	/// <summary>
	///     Handles the ready event.
	/// </summary>
	/// <param name="ready">The ready payload.</param>
	/// <param name="rawGuilds">The raw guilds.</param>
	internal async Task OnReadyEventAsync(ReadyPayload ready, JArray rawGuilds)
	{
		var rusr = ready.CurrentUser;
		this.CurrentUser.Username = rusr.Username;
		this.CurrentUser.Discriminator = rusr.Discriminator;
		this.CurrentUser.AvatarHash = rusr.AvatarHash;
		this.CurrentUser.MfaEnabled = rusr.MfaEnabled;
		this.CurrentUser.Verified = rusr.Verified;
		this.CurrentUser.IsBot = rusr.IsBot;
		this.CurrentUser.IsSystem = rusr.IsSystem;
		this.CurrentUser.Flags = rusr.Flags;
		this.CurrentUser.GlobalName = rusr.GlobalName;
		this.CurrentUser.Discord = this;

		this.GatewayVersion = ready.GatewayVersion;
		this._sessionId = ready.SessionId;
		this._resumeGatewayUrl = ready.ResumeGatewayUrl;
		var rawGuildIndex = rawGuilds.Any() ? rawGuilds.ToDictionary(xt => (ulong)xt["id"]!, xt => (JObject)xt) : null;
		var currentUserPresences = this.GetAllPresences(this.CurrentUser.Id);

		if (rawGuildIndex is not null && rawGuildIndex.Count is not 0)
			this.SetReadyGuildIds(rawGuildIndex.Select(x => x.Key));

		this.ClearPresenceStore();
		foreach (var (guildId, presence) in currentUserPresences)
		{
			this.CachePresence(guildId is 0 ? null : this.InternalGetCachedGuild(guildId), presence);
		}

		this.GuildsInternal.Clear();
		if (ready.Guilds.Count is not 0 && rawGuildIndex is not null)
			foreach (var guild in ready.Guilds)
			{
				guild.Discord = this;

				guild.ChannelsInternal ??= new();

				foreach (var xc in guild.Channels.Values)
				{
					xc.GuildId = guild.Id;
					xc.Initialize(this);
				}

				guild.RolesInternal ??= new();

				foreach (var xr in guild.Roles.Values)
				{
					xr.Discord = this;
					xr.GuildId = guild.Id;
				}

				var rawGuild = rawGuildIndex[guild.Id];
				var rawMembers = (JArray)rawGuild["members"];

				if (guild.MembersInternal != null)
					guild.MembersInternal.Clear();
				else
					guild.MembersInternal = new();

				if (rawMembers != null)
					foreach (var xj in rawMembers)
					{
						var xtm = xj.ToObject<TransportMember>();

						var usr = new DiscordUser(xtm.User)
						{
							Discord = this
						};
						usr = this.UserCache.AddOrUpdate(xtm.User.Id, usr, (id, old) =>
						{
							old.Username = usr.Username;
							old.Discriminator = usr.Discriminator;
							old.AvatarHash = usr.AvatarHash;
							old.BannerHash = usr.BannerHash;
							old.BannerColorInternal = usr.BannerColorInternal;
							old.AvatarDecorationData = usr.AvatarDecorationData;
							old.Collectibles = usr.Collectibles;
							old.IsSystem = usr.IsSystem;
							old.IsBot = usr.IsBot;
							old.ThemeColorsInternal = usr.ThemeColorsInternal;
							old.VadColorsInternal = usr.VadColorsInternal;
							old.Pronouns = usr.Pronouns;
							old.Locale = usr.Locale;
							old.GlobalName = usr.GlobalName;
							old.PrimaryGuild = usr.PrimaryGuild;
							old.DisplayNameStyles = usr.DisplayNameStyles;
							return old;
						});

						guild.MembersInternal[xtm.User.Id] = new(xtm)
						{
							Discord = this,
							GuildId = guild.Id
						};
					}

				guild.EmojisInternal ??= new();

				foreach (var xe in guild.Emojis.Values)
					xe.Discord = this;

				guild.StickersInternal ??= new();

				foreach (var xs in guild.Stickers.Values)
					xs.Discord = this;

				guild.VoiceStatesInternal ??= new();

				foreach (var xvs in guild.VoiceStates.Values)
					xvs.Discord = this;

				guild.ThreadsInternal ??= new();

				foreach (var xt in guild.ThreadsInternal.Values)
					xt.Discord = this;

				guild.StageInstancesInternal ??= new();

				foreach (var xsi in guild.StageInstancesInternal.Values)
					xsi.Discord = this;

				guild.ScheduledEventsInternal ??= new();

				foreach (var xse in guild.ScheduledEventsInternal.Values)
					xse.Discord = this;

				guild.GuildReadyThrown = false;

				this.GuildsInternal[guild.Id] = guild;
			}
		else
		{
			this._guildDownloadCompletedLock.Enter();
			Volatile.Write(ref this._guildDownloadCompleted, true);
			this._guildDownloadCompletedLock.Exit();

			await this.RaiseEventAsync(this.GuildDownloadCompletedEv, new(this.Guilds, true, this.ServiceProvider)).ConfigureAwait(false);
			this.Logger.LogInformation(LoggerEvents.Startup, "Application has no guilds. Firing GuildDownloadCompleted event for internal tools");
		}

		await this.InternalReadyEv.InvokeAsync(this, new(this.ServiceProvider)).ConfigureAwait(false);
		await this.RaiseEventAsync(this.ReadyEv, new(this.ServiceProvider)).ConfigureAwait(false);

		if (this.DiagnosticsSink.IsEnabled)
			this.DiagnosticsSink.StartSession();
	}

	/// <summary>
	///     Handles the resumed event.
	/// </summary>
	internal Task OnResumedAsync()
	{
		this.Logger.LogInformation(LoggerEvents.SessionUpdate, "Session resumed");
		return this.RaiseEventAsync(this._resumed, new(this.ServiceProvider));
	}

	#endregion

	#region Channel

	/// <summary>
	///     Handles the channel create event.
	/// </summary>
	/// <param name="channel">The channel.</param>
	internal async Task OnChannelCreateEventAsync(DiscordChannel channel)
	{
		channel.Initialize(this);

		if (!channel.GuildId.HasValue)
		{
			this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received channel_create without a guild_id for channel {ChannelId}, skipping.", channel.Id);
			return;
		}

		var guild = this.GetCachedOrTransientGuild(channel.GuildId.Value);
		if (this.GuildsInternal.TryGetValue(channel.GuildId.Value, out var cachedGuild))
			cachedGuild.ChannelsInternal[channel.Id] = channel;
		else
		{
			this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received channel_create for unknown guild {GuildId}; raising event with transient guild.", channel.GuildId.Value);
		}

		/*if (this.Configuration.Cache.AutoRefreshChannelCache)
            {
                await this.RefreshChannelsAsync(channel.Guild.Id);
            }*/

		await this.RaiseEventAsync(this._channelCreated, new(this.ServiceProvider)
		{
			Channel = channel,
			Guild = guild
		}).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the channel update event.
	/// </summary>
	/// <param name="channel">The channel.</param>
	internal async Task OnChannelUpdateEventAsync(DiscordChannel channel)
	{
		if (channel == null)
			return;

		channel.Discord = this;

		if (!channel.GuildId.HasValue)
		{
			this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received channel_update without a guild_id for channel {ChannelId}, skipping.", channel.Id);
			return;
		}

		var cachedGuild = this.InternalGetCachedGuild(channel.GuildId.Value);
		var eventGuild = cachedGuild ?? this.CreateTransientGuild(channel.GuildId.Value);

		var channelNew = this.InternalGetCachedChannel(channel.Id);
		DiscordChannel channelOld = null;

		if (channelNew != null)
		{
			channelOld = new()
			{
				Bitrate = channelNew.Bitrate,
				Discord = this,
				GuildId = channelNew.GuildId,
				Id = channelNew.Id,
				LastMessageId = channelNew.LastMessageId,
				Name = channelNew.Name,
				ApplicationId = channelNew.ApplicationId,
				PermissionOverwritesInternal = [.. channelNew.PermissionOverwritesInternal],
				Position = channelNew.Position,
				Topic = channelNew.Topic,
				Type = channelNew.Type,
				UserLimit = channelNew.UserLimit,
				ParentId = channelNew.ParentId,
				IsNsfw = channelNew.IsNsfw,
				PerUserRateLimit = channelNew.PerUserRateLimit,
				RtcRegionId = channelNew.RtcRegionId,
				QualityMode = channelNew.QualityMode,
				DefaultAutoArchiveDuration = channelNew.DefaultAutoArchiveDuration
			};

			channelNew.Bitrate = channel.Bitrate;
			channelNew.Name = channel.Name;
			if (channel.HasApplicationId)
				channelNew.ApplicationId = channel.ApplicationId;
			channelNew.Position = channel.Position;
			channelNew.Topic = channel.Topic;
			channelNew.UserLimit = channel.UserLimit;
			channelNew.ParentId = channel.ParentId;
			channelNew.IsNsfw = channel.IsNsfw;
			channelNew.PerUserRateLimit = channel.PerUserRateLimit;
			channelNew.Type = channel.Type;
			channelNew.RtcRegionId = channel.RtcRegionId;
			channelNew.QualityMode = channel.QualityMode;
			channelNew.DefaultAutoArchiveDuration = channel.DefaultAutoArchiveDuration;

			channelNew.PermissionOverwritesInternal.Clear();

			channel.Initialize(this);

			channelNew.PermissionOverwritesInternal.AddRange(channel.PermissionOverwritesInternal);

			if (channel.Type == ChannelType.Forum)
			{
				channelOld.PostCreateUserRateLimit = channelNew.PostCreateUserRateLimit;
				channelOld.InternalAvailableTags = channelNew.InternalAvailableTags;
				channelOld.Template = channelNew.Template;
				channelOld.DefaultReactionEmoji = channelNew.DefaultReactionEmoji;
				channelOld.DefaultSortOrder = channelNew.DefaultSortOrder;

				channelNew.PostCreateUserRateLimit = channel.PostCreateUserRateLimit;
				channelNew.Template = channel.Template;
				channelNew.DefaultReactionEmoji = channel.DefaultReactionEmoji;
				channelNew.DefaultSortOrder = channel.DefaultSortOrder;

				if (channelNew.InternalAvailableTags != null && channelNew.InternalAvailableTags.Count != 0)
					channelNew.InternalAvailableTags.Clear();

				if (channel.InternalAvailableTags != null && channel.InternalAvailableTags.Count != 0)
					channelNew.InternalAvailableTags.AddRange(channel.InternalAvailableTags);
			}
			else
			{
				channelOld.PostCreateUserRateLimit = null;
				channelOld.InternalAvailableTags = null;
				channelOld.Template = null;
				channelOld.DefaultReactionEmoji = null;
				channelOld.DefaultSortOrder = null;

				channelNew.PostCreateUserRateLimit = null;
				channelNew.InternalAvailableTags = null;
				channelNew.Template = null;
				channelNew.DefaultReactionEmoji = null;
				channelNew.DefaultSortOrder = null;
			}

			channelOld.Initialize(this);
			channelNew.Initialize(this);

			if (this.Configuration.Cache.AutoRefreshChannelCache && cachedGuild is not null)
				await this.RefreshChannelsAsync(channel.GuildId.Value).ConfigureAwait(false);
		}
		else if (cachedGuild is not null)
		{
			cachedGuild.ChannelsInternal[channel.Id] = channel;

			if (this.Configuration.Cache.AutoRefreshChannelCache)
				await this.RefreshChannelsAsync(channel.GuildId.Value).ConfigureAwait(false);
		}
		else
		{
			channelNew = channel;
			this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received channel_update for unknown guild {GuildId}; raising event with transient guild.", channel.GuildId.Value);
		}

		await this.RaiseEventAsync(this._channelUpdated, new(this.ServiceProvider)
		{
			ChannelAfter = channelNew ?? channel,
			Guild = eventGuild,
			ChannelBefore = channelOld
		}).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the channel delete event.
	/// </summary>
	/// <param name="channel">The channel.</param>
	internal async Task OnChannelDeleteEventAsync(DiscordChannel channel)
	{
		if (channel == null)
			return;

		channel.Discord = this;

		//if (channel.IsPrivate)
		if (channel.Type == ChannelType.Group || channel.Type == ChannelType.Private)
		{
			var dmChannel = channel as DiscordDmChannel;

			await this.RaiseEventAsync(this._dmChannelDeleted, new(this.ServiceProvider)
			{
				Channel = dmChannel
			}).ConfigureAwait(false);
		}
		else
		{
			if (!channel.GuildId.HasValue)
			{
				this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received channel_delete without a guild_id for channel {ChannelId}, skipping.", channel.Id);
				return;
			}

			var cachedGuild = this.InternalGetCachedGuild(channel.GuildId.Value);
			var eventGuild = cachedGuild ?? this.CreateTransientGuild(channel.GuildId.Value);

			if (cachedGuild?.ChannelsInternal.TryRemove(channel.Id, out var cachedChannel) is true)
				channel = cachedChannel;

			if (this.Configuration.Cache.AutoRefreshChannelCache && cachedGuild is not null)
				await this.RefreshChannelsAsync(channel.GuildId.Value).ConfigureAwait(false);

			if (cachedGuild is null)
				this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received channel_delete for unknown guild {GuildId}; raising event with transient guild.", channel.GuildId.Value);

			await this.RaiseEventAsync(this._channelDeleted, new(this.ServiceProvider)
			{
				Channel = channel,
				Guild = eventGuild
			}).ConfigureAwait(false);
		}
	}

	/// <summary>
	///     Refreshes the channels.
	/// </summary>
	/// <param name="guildId">The guild id.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	internal async Task RefreshChannelsAsync(ulong guildId, CancellationToken cancellationToken = default)
	{
		var guild = this.InternalGetCachedGuild(guildId);
		var channels = await this.ApiClient.GetGuildChannelsAsync(guildId, cancellationToken: cancellationToken).ConfigureAwait(false);
		guild.ChannelsInternal.Clear();
		foreach (var channel in channels.ToList())
		{
			channel.Initialize(this);
			guild.ChannelsInternal[channel.Id] = channel;
		}
	}

	/// <summary>
	///     Handles the channel pins update event.
	/// </summary>
	/// <param name="guildId">The optional guild id.</param>
	/// <param name="channelId">The channel id.</param>
	/// <param name="lastPinTimestamp">The optional last pin timestamp.</param>
	internal async Task OnChannelPinsUpdateAsync(ulong? guildId, ulong channelId, DateTimeOffset? lastPinTimestamp)
	{
		var guild = this.InternalGetCachedGuild(guildId);
		var channel = this.InternalGetCachedChannel(channelId) ?? this.InternalGetCachedThread(channelId);

		var ea = new ChannelPinsUpdateEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			Channel = channel,
			LastPinTimestamp = lastPinTimestamp
		};
		await this.RaiseEventAsync(this._channelPinsUpdated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the voice channel status update event.
	/// </summary>
	/// <param name="guildId">The guild id.</param>
	/// <param name="channelId">The channel id.</param>
	/// <param name="status">The optional status.</param>
	internal async Task OnVoiceChannelStatusUpdateAsync(ulong guildId, ulong channelId, string? status)
	{
		var guild = this.InternalGetCachedGuild(guildId);
		var channel = this.InternalGetCachedChannel(channelId);
		if (channel is not null)
			channel.Status = status;

		var ea = new VoiceChannelStatusUpdateEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			Channel = channel,
			Status = status
		};
		await this.RaiseEventAsync(this._voiceChannelStatusUpdated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the voice channel start time update event.
	/// </summary>
	/// <param name="guildId">The guild id.</param>
	/// <param name="channelId">The channel id.</param>
	/// <param name="voiceStartTime">The value.</param>
	internal async Task OnVoiceChannelStartTimeUpdateAsync(ulong guildId, ulong channelId, DateTimeOffset? voiceStartTime)
	{
		var guild = this.InternalGetCachedGuild(guildId);
		var channel = this.InternalGetCachedChannel(channelId);
		if (channel is not null)
			channel.VoiceStartTime = voiceStartTime;

		var ea = new VoiceChannelStartTimeUpdateEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			Channel = channel,
			VoiceStartTime = voiceStartTime
		};
		await this.RaiseEventAsync(this._voiceChannelStartTimeUpdated, ea).ConfigureAwait(false);
	}

	#endregion

	#region Guild

	/// <summary>
	///     Handles the guild create event.
	/// </summary>
	/// <param name="guild">The guild.</param>
	/// <param name="rawMembers">The raw members.</param>
	/// <param name="presences">The presences.</param>
	/// <param name="hasSoundboardSounds">Whether the incoming payload explicitly included soundboard sounds.</param>
	internal async Task OnGuildCreateEventAsync(DiscordGuild guild, JArray rawMembers, IEnumerable<DiscordPresence>? presences, bool hasSoundboardSounds = false)
	{
		var exists = this.GuildsInternal.TryGetValue(guild.Id, out var foundGuild);

		guild.Discord = this;
		var eventGuild = guild;
		if (exists)
			guild = foundGuild;

		if (presences != null)
			foreach (var xp in presences)
				this.CachePresence(guild, this.PreparePresence(xp, guild));

		guild.ChannelsInternal ??= new();
		guild.ThreadsInternal ??= new();
		guild.RolesInternal ??= new();
		guild.ThreadsInternal ??= new();
		guild.StickersInternal ??= new();
		guild.EmojisInternal ??= new();
		guild.VoiceStatesInternal ??= new();
		guild.MembersInternal ??= new();
		guild.ScheduledEventsInternal ??= new();
		guild.SoundboardSoundsInternal ??= new();

		this.UpdateCachedGuild(eventGuild, rawMembers, hasSoundboardSounds, replaceChannels: true);

		guild.JoinedAt = eventGuild.JoinedAt;
		guild.IsLarge = eventGuild.IsLarge;
		guild.MemberCount = Math.Max(eventGuild.MemberCount.Value, guild.MembersInternal.Count);
		guild.IsUnavailable = eventGuild.IsUnavailable;
		guild.PremiumSubscriptionCount = eventGuild.PremiumSubscriptionCount;
		guild.PremiumTier = eventGuild.PremiumTier;
		guild.BannerHash = eventGuild.BannerHash;
		guild.VanityUrlCode = eventGuild.VanityUrlCode;
		guild.Description = eventGuild.Description;
		guild.IsNsfw = eventGuild.IsNsfw;

		foreach (var kvp in eventGuild.VoiceStatesInternal) guild.VoiceStatesInternal[kvp.Key] = kvp.Value;
		foreach (var kvp in eventGuild.ChannelsInternal) guild.ChannelsInternal[kvp.Key] = kvp.Value;
		foreach (var kvp in eventGuild.RolesInternal) guild.RolesInternal[kvp.Key] = kvp.Value;
		foreach (var kvp in eventGuild.EmojisInternal) guild.EmojisInternal[kvp.Key] = kvp.Value;
		foreach (var kvp in eventGuild.ThreadsInternal) guild.ThreadsInternal[kvp.Key] = kvp.Value;
		foreach (var kvp in eventGuild.StickersInternal) guild.StickersInternal[kvp.Key] = kvp.Value;
		foreach (var kvp in eventGuild.StageInstancesInternal) guild.StageInstancesInternal[kvp.Key] = kvp.Value;
		foreach (var kvp in eventGuild.ScheduledEventsInternal) guild.ScheduledEventsInternal[kvp.Key] = kvp.Value;
		foreach (var kvp in eventGuild.SoundboardSoundsInternal) guild.SoundboardSoundsInternal[kvp.Key] = kvp.Value;

		foreach (var xc in guild.ChannelsInternal.Values)
		{
			xc.GuildId = guild.Id;
			xc.Initialize(this);
		}

		foreach (var xt in guild.ThreadsInternal.Values)
		{
			xt.GuildId = guild.Id;
			xt.Discord = this;
		}

		foreach (var xe in guild.EmojisInternal.Values)
			xe.Discord = this;
		foreach (var xs in guild.StickersInternal.Values)
			xs.Discord = this;
		foreach (var xvs in guild.VoiceStatesInternal.Values)
			xvs.Discord = this;
		foreach (var xsi in guild.StageInstancesInternal.Values)
		{
			xsi.Discord = this;
			xsi.GuildId = guild.Id;
		}

		foreach (var xr in guild.RolesInternal.Values)
		{
			xr.Discord = this;
			xr.GuildId = guild.Id;
		}

		foreach (var xse in guild.ScheduledEventsInternal.Values)
		{
			xse.Discord = this;
			xse.GuildId = guild.Id;
			if (xse.Creator is not null)
				xse.Creator.Discord = this;
		}

		foreach (var xse in guild.SoundboardSoundsInternal.Values)
		{
			xse.Discord = this;
			xse.GuildId = guild.Id;
			if (xse.TransportUser is not null)
				xse.User = new(xse.TransportUser)
				{
					Discord = this
				};
		}

		guild.GuildReadyThrown = true;

		if (foundGuild is null)
			this.GuildsInternal.TryAdd(guild.Id, guild);
		else
			this.GuildsInternal.TryUpdate(guild.Id, guild, foundGuild);

		this._guildDownloadCompletedLock.Enter();
		var old = Volatile.Read(ref this._guildDownloadCompleted);
		var dcompl = this.GuildsInternal.Values.All(xg => xg.GuildReadyThrown);
		Volatile.Write(ref this._guildDownloadCompleted, dcompl);
		this._guildDownloadCompletedLock.Exit();

		if (exists)
			await this.RaiseEventAsync(this._guildAvailable, new(this.ServiceProvider)
			{
				Guild = guild
			}).ConfigureAwait(false);
		else
			await this.RaiseEventAsync(this._guildCreated, new(this.ServiceProvider)
			{
				Guild = guild
			}).ConfigureAwait(false);

		if (dcompl && !old)
			await this.RaiseEventAsync(this.GuildDownloadCompletedEv, new(this.Guilds, false, this.ServiceProvider)).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild update event.
	/// </summary>
	/// <param name="guild">The guild.</param>
	/// <param name="rawMembers">The raw members.</param>
	/// <param name="hasSoundboardSounds">Whether the incoming payload explicitly included soundboard sounds.</param>
	internal async Task OnGuildUpdateEventAsync(DiscordGuild guild, JArray rawMembers, bool hasSoundboardSounds = false)
	{
		DiscordGuild oldGuild;

		if (!this.GuildsInternal.TryGetValue(guild.Id, out var value))
		{
			this.GuildsInternal[guild.Id] = guild;
			oldGuild = null;
		}
		else
		{
			var gld = value;

			oldGuild = new()
			{
				Discord = gld.Discord,
				Name = gld.Name,
				AfkChannelId = gld.AfkChannelId,
				AfkTimeout = gld.AfkTimeout,
				ApplicationId = gld.ApplicationId,
				DefaultMessageNotifications = gld.DefaultMessageNotifications,
				ExplicitContentFilter = gld.ExplicitContentFilter,
				RawFeatures = gld.RawFeatures,
				IconHash = gld.IconHash,
				Id = gld.Id,
				IsLarge = gld.IsLarge,
				IsSynced = gld.IsSynced,
				IsUnavailable = gld.IsUnavailable,
				JoinedAt = gld.JoinedAt,
				MemberCount = gld.MemberCount,
				MaxMembers = gld.MaxMembers,
				MaxPresences = gld.MaxPresences,
				ApproximateMemberCount = gld.ApproximateMemberCount,
				ApproximatePresenceCount = gld.ApproximatePresenceCount,
				MaxVideoChannelUsers = gld.MaxVideoChannelUsers,
				DiscoverySplashHash = gld.DiscoverySplashHash,
				PreferredLocale = gld.PreferredLocale,
				MfaLevel = gld.MfaLevel,
				OwnerId = gld.OwnerId,
				SplashHash = gld.SplashHash,
				SystemChannelId = gld.SystemChannelId,
				SystemChannelFlags = gld.SystemChannelFlags,
				Description = gld.Description,
				WidgetEnabled = gld.WidgetEnabled,
				WidgetChannelId = gld.WidgetChannelId,
				VerificationLevel = gld.VerificationLevel,
				RulesChannelId = gld.RulesChannelId,
				PublicUpdatesChannelId = gld.PublicUpdatesChannelId,
				VoiceRegionId = gld.VoiceRegionId,
				IsNsfw = gld.IsNsfw,
				PremiumProgressBarEnabled = gld.PremiumProgressBarEnabled,
				PremiumSubscriptionCount = gld.PremiumSubscriptionCount,
				PremiumTier = gld.PremiumTier,
				GuildReadyThrown = gld.GuildReadyThrown,
				ChannelsInternal = new(),
				ThreadsInternal = new(),
				EmojisInternal = new(),
				StickersInternal = new(),
				MembersInternal = new(),
				RolesInternal = new(),
				StageInstancesInternal = new(),
				VoiceStatesInternal = new(),
				ScheduledEventsInternal = new(),
				SoundboardSoundsInternal = new()
			};

			foreach (var kvp in gld.ChannelsInternal) oldGuild.ChannelsInternal[kvp.Key] = kvp.Value;
			foreach (var kvp in gld.ThreadsInternal) oldGuild.ThreadsInternal[kvp.Key] = kvp.Value;
			foreach (var kvp in gld.EmojisInternal) oldGuild.EmojisInternal[kvp.Key] = kvp.Value;
			foreach (var kvp in gld.StickersInternal) oldGuild.StickersInternal[kvp.Key] = kvp.Value;
			foreach (var kvp in gld.RolesInternal) oldGuild.RolesInternal[kvp.Key] = kvp.Value;
			foreach (var kvp in gld.VoiceStatesInternal) oldGuild.VoiceStatesInternal[kvp.Key] = kvp.Value;
			foreach (var kvp in gld.MembersInternal) oldGuild.MembersInternal[kvp.Key] = kvp.Value;
			foreach (var kvp in gld.StageInstancesInternal) oldGuild.StageInstancesInternal[kvp.Key] = kvp.Value;
			foreach (var kvp in gld.ScheduledEventsInternal) oldGuild.ScheduledEventsInternal[kvp.Key] = kvp.Value;
			foreach (var kvp in gld.SoundboardSoundsInternal) oldGuild.SoundboardSoundsInternal[kvp.Key] = kvp.Value;
		}

		guild.Discord = this;
		guild.IsUnavailable = false;
		var eventGuild = guild;
		guild = this.GuildsInternal[eventGuild.Id];

		guild.ChannelsInternal ??= new();
		guild.ThreadsInternal ??= new();
		guild.RolesInternal ??= new();
		guild.EmojisInternal ??= new();
		guild.StickersInternal ??= new();
		guild.VoiceStatesInternal ??= new();
		guild.StageInstancesInternal ??= new();
		guild.MembersInternal ??= new();
		guild.ScheduledEventsInternal ??= new();

		this.UpdateCachedGuild(eventGuild, rawMembers, hasSoundboardSounds);

		foreach (var xc in guild.ChannelsInternal.Values)
		{
			xc.GuildId = guild.Id;
			xc.Initialize(this);
		}

		foreach (var xc in guild.ThreadsInternal.Values)
		{
			xc.GuildId = guild.Id;
			xc.Discord = this;
		}

		foreach (var xe in guild.EmojisInternal.Values)
			xe.Discord = this;
		foreach (var xs in guild.StickersInternal.Values)
			xs.Discord = this;
		foreach (var xvs in guild.VoiceStatesInternal.Values)
			xvs.Discord = this;
		foreach (var xr in guild.RolesInternal.Values)
		{
			xr.Discord = this;
			xr.GuildId = guild.Id;
		}

		foreach (var xsi in guild.StageInstancesInternal.Values)
		{
			xsi.Discord = this;
			xsi.GuildId = guild.Id;
		}

		foreach (var xse in guild.ScheduledEventsInternal.Values)
		{
			xse.Discord = this;
			xse.GuildId = guild.Id;
			if (xse.Creator != null)
				xse.Creator.Discord = this;
		}

		foreach (var xse in guild.SoundboardSoundsInternal.Values)
		{
			xse.Discord = this;
			xse.GuildId = guild.Id;
			if (xse.TransportUser != null)
				xse.User = new(xse.TransportUser)
				{
					Discord = this
				};
		}

		await this.RaiseEventAsync(this._guildUpdated, new(this.ServiceProvider)
		{
			GuildBefore = oldGuild,
			GuildAfter = guild
		}).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild delete event.
	/// </summary>
	/// <param name="guild">The guild.</param>
	internal async Task OnGuildDeleteEventAsync(DiscordGuild guild)
	{
		if (guild.IsUnavailable)
		{
			if (!this.GuildsInternal.TryGetValue(guild.Id, out var gld))
				return;

			gld.IsUnavailable = true;

			await this.RaiseEventAsync(this._guildUnavailable, new(this.ServiceProvider)
			{
				Guild = guild,
				Unavailable = true
			}).ConfigureAwait(false);
		}
		else
		{
			if (!this.GuildsInternal.TryRemove(guild.Id, out var gld))
				return;

			await this.RaiseEventAsync(this._guildDeleted, new(this.ServiceProvider)
			{
				Guild = gld
			}).ConfigureAwait(false);

			this.RemovePresences(gld);
		}
	}

	/// <summary>
	///     Handles the guild audit log entry create event.
	/// </summary>
	/// <param name="guild">The guild where the audit log entry was created.</param>
	/// <param name="auditLogCreateEntry">The auditlog event.</param>
	internal async Task OnGuildAuditLogEntryCreateEventAsync(DiscordGuild guild, JObject auditLogCreateEntry)
	{
		try
		{
			var rawAuditLogEntry = auditLogCreateEntry.ToDiscordObject<RawAuditLogEntry>();
			var parsedEntry = AuditLogEntryParserRegistry.Instance.ParseEntry(guild, new(guild, null), rawAuditLogEntry);

			if (parsedEntry is not null)
				await this.RaiseEventAsync(this._guildAuditLogEntryCreated, new(this.ServiceProvider)
				{
					Guild = guild,
					AuditLogEntry = parsedEntry
				}).ConfigureAwait(false);
		}
		catch (Exception)
		{ }
	}

	/// <summary>
	///     Handles the guild sync event.
	/// </summary>
	/// <param name="guild">The guild.</param>
	/// <param name="isLarge">Whether the guild is a large guild.</param>
	/// <param name="rawMembers">The raw members.</param>
	/// <param name="presences">The presences.</param>
	internal async Task OnGuildSyncEventAsync(DiscordGuild guild, bool isLarge, JArray rawMembers, IEnumerable<DiscordPresence> presences)
	{
		foreach (var xp in presences)
			this.CachePresence(guild, this.PreparePresence(xp, guild));

		guild.IsSynced = true;
		guild.IsLarge = isLarge;

		this.UpdateCachedGuild(guild, rawMembers);

		await this.RaiseEventAsync(this._guildAvailable, new(this.ServiceProvider)
		{
			Guild = guild
		}).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild emojis update event.
	/// </summary>
	/// <param name="guild">The guild.</param>
	/// <param name="newEmojis">The new emojis.</param>
	internal async Task OnGuildEmojisUpdateEventAsync(DiscordGuild guild, IEnumerable<DiscordEmoji> newEmojis)
	{
		var oldEmojis = new ConcurrentDictionary<ulong, DiscordEmoji>(guild.EmojisInternal);
		guild.EmojisInternal.Clear();

		foreach (var emoji in newEmojis)
		{
			emoji.Discord = this;
			guild.EmojisInternal[emoji.Id] = emoji;
		}

		var ea = new GuildEmojisUpdateEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			EmojisAfter = guild.Emojis,
			EmojisBefore = new ReadOnlyConcurrentDictionary<ulong, DiscordEmoji>(oldEmojis)
		};
		await this.RaiseEventAsync(this._guildEmojisUpdated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the stickers updated.
	/// </summary>
	/// <param name="newStickers">The new stickers.</param>
	/// <param name="guildId">The guild id.</param>
	internal async Task OnStickersUpdatedAsync(IEnumerable<DiscordSticker> newStickers, ulong guildId)
	{
		var guild = this.InternalGetCachedGuild(guildId);
		if (guild is null)
		{
			this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received guild_stickers_update for unknown guild {GuildId}, skipping.", guildId);
			return;
		}

		var oldStickers = new ConcurrentDictionary<ulong, DiscordSticker>(guild.StickersInternal);
		guild.StickersInternal.Clear();

		foreach (var nst in newStickers)
		{
			if (nst.User is not null)
			{
				nst.User.Discord = this;
				this.UserCache.AddOrUpdate(nst.User.Id, nst.User, (old, @new) => @new);
			}

			nst.Discord = this;

			guild.StickersInternal[nst.Id] = nst;
		}

		var sea = new GuildStickersUpdateEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			StickersBefore = oldStickers,
			StickersAfter = guild.Stickers
		};

		await this.RaiseEventAsync(this._guildStickersUpdated, sea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the created rule.
	/// </summary>
	/// <param name="newRule">The new added rule.</param>
	internal async Task OnAutomodRuleCreated(AutomodRule newRule)
	{
		var sea = new AutomodRuleCreateEventArgs(this.ServiceProvider)
		{
			Rule = newRule
		};

		await this.RaiseEventAsync(this._automodRuleCreated, sea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the updated rule.
	/// </summary>
	/// <param name="updatedRule">The updated rule.</param>
	internal async Task OnAutomodRuleUpdated(AutomodRule updatedRule)
	{
		var sea = new AutomodRuleUpdateEventArgs(this.ServiceProvider)
		{
			Rule = updatedRule
		};

		await this.RaiseEventAsync(this._automodRuleUpdated, sea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the deleted rule.
	/// </summary>
	/// <param name="deletedRule">The deleted rule.</param>
	internal async Task OnAutomodRuleDeleted(AutomodRule deletedRule)
	{
		var sea = new AutomodRuleDeleteEventArgs(this.ServiceProvider)
		{
			Rule = deletedRule
		};

		await this.RaiseEventAsync(this._automodRuleDeleted, sea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the rule action execution.
	/// </summary>
	/// <param name="guild">The guild.</param>
	/// <param name="rawPayload">The raw payload.</param>
	internal async Task OnAutomodActionExecuted(DiscordGuild guild, JObject rawPayload)
	{
		var executedAction = rawPayload["action"].ToObject<AutomodAction>();
		var ruleId = (ulong)rawPayload["rule_id"];
		var triggerType = rawPayload["rule_trigger_type"].ToObject<AutomodTriggerType>();
		var userId = (ulong)rawPayload["user_id"];
		var channelId = rawPayload.TryGetValue("channel_id", out var value) ? (ulong?)value : null;
		var messageId = rawPayload.TryGetValue("message_id", out var value1) ? (ulong?)value1 : null;
		var alertMessageId = rawPayload.TryGetValue("alert_system_message_id", out var value2) ? (ulong?)value2 : null;
		var content = rawPayload.TryGetValue("content", out var value3) ? (string?)value3 : null;
		var matchedKeyword = rawPayload.TryGetValue("matched_keyword", out var value4) ? (string?)value4 : null;
		var matchedContent = rawPayload.TryGetValue("matched_content", out var value5) ? (string?)value5 : null;

		var ea = new AutomodActionExecutedEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			Action = executedAction,
			RuleId = ruleId,
			TriggerType = triggerType,
			UserId = userId,
			ChannelId = channelId,
			MessageId = messageId,
			AlertMessageId = alertMessageId,
			MessageContent = content,
			MatchedKeyword = matchedKeyword,
			MatchedContent = matchedContent
		};

		await this.RaiseEventAsync(this._automodActionExecuted, ea).ConfigureAwait(false);
	}

	#endregion

	#region Guild Ban

	/// <summary>
	///     Handles the guild ban add event.
	/// </summary>
	/// <param name="user">The transport user.</param>
	/// <param name="guild">The guild.</param>
	internal async Task OnGuildBanAddEventAsync(TransportUser user, DiscordGuild guild)
	{
		var usr = new DiscordUser(user)
		{
			Discord = this
		};
		usr = this.UserCache.AddOrUpdate(user.Id, usr, (id, old) =>
		{
			old.Username = usr.Username;
			old.Discriminator = usr.Discriminator;
			old.AvatarHash = usr.AvatarHash;
			old.GlobalName = usr.GlobalName;
			return old;
		});

		if (!guild.Members.TryGetValue(user.Id, out var mbr))
			mbr = new(usr)
			{
				Discord = this,
				GuildId = guild.Id
			};
		var ea = new GuildBanAddEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			Member = mbr
		};
		await this.RaiseEventAsync(this._guildBanAdded, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild ban remove event.
	/// </summary>
	/// <param name="user">The transport user.</param>
	/// <param name="guild">The guild.</param>
	internal async Task OnGuildBanRemoveEventAsync(TransportUser user, DiscordGuild guild)
	{
		var usr = new DiscordUser(user)
		{
			Discord = this
		};
		usr = this.UserCache.AddOrUpdate(user.Id, usr, (id, old) =>
		{
			old.Username = usr.Username;
			old.Discriminator = usr.Discriminator;
			old.AvatarHash = usr.AvatarHash;
			old.GlobalName = usr.GlobalName;
			return old;
		});

		if (!guild.Members.TryGetValue(user.Id, out var mbr))
			mbr = new(usr)
			{
				Discord = this,
				GuildId = guild.Id
			};
		var ea = new GuildBanRemoveEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			Member = mbr
		};
		await this.RaiseEventAsync(this._guildBanRemoved, ea).ConfigureAwait(false);
	}

	#endregion

	#region Guild Scheduled Event

	/// <summary>
	///     Handles the scheduled event create event.
	/// </summary>
	/// <param name="scheduledEvent">The created event.</param>
	/// <param name="guild">The guild.</param>
	internal async Task OnGuildScheduledEventCreateEventAsync(DiscordScheduledEvent scheduledEvent, DiscordGuild guild)
	{
		scheduledEvent.Discord = this;
		foreach (var exception in scheduledEvent.Exceptions)
		{
			exception.Discord = this;
			exception.GuildId ??= guild.Id;
		}

		guild.ScheduledEventsInternal.AddOrUpdate(scheduledEvent.Id, scheduledEvent, (old, newScheduledEvent) => newScheduledEvent);

		if (scheduledEvent.Creator != null)
		{
			scheduledEvent.Creator.Discord = this;
			this.UserCache.AddOrUpdate(scheduledEvent.Creator.Id, scheduledEvent.Creator, (id, old) =>
			{
				old.Username = scheduledEvent.Creator.Username;
				old.Discriminator = scheduledEvent.Creator.Discriminator;
				old.AvatarHash = scheduledEvent.Creator.AvatarHash;
				old.Flags = scheduledEvent.Creator.Flags;
				old.GlobalName = scheduledEvent.Creator.GlobalName;
				return old;
			});
		}

		await this.RaiseEventAsync(this._guildScheduledEventCreated, new(this.ServiceProvider)
		{
			ScheduledEvent = scheduledEvent,
			Guild = scheduledEvent.Guild
		}).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the scheduled event update event.
	/// </summary>
	/// <param name="scheduledEvent">The updated event.</param>
	/// <param name="guild">The guild.</param>
	internal async Task OnGuildScheduledEventUpdateEventAsync(DiscordScheduledEvent scheduledEvent, DiscordGuild guild)
	{
		if (guild == null)
			return;

		DiscordScheduledEvent oldEvent;
		if (!guild.ScheduledEventsInternal.TryGetValue(scheduledEvent.Id, out var value))
			oldEvent = null;
		else
		{
			var ev = value;
			oldEvent = new()
			{
				Id = ev.Id,
				ChannelId = ev.ChannelId,
				EntityId = ev.EntityId,
				EntityMetadata = ev.EntityMetadata,
				CreatorId = ev.CreatorId,
				Creator = ev.Creator,
				Discord = this,
				Description = ev.Description,
				EntityType = ev.EntityType,
				ScheduledStartTimeRaw = ev.ScheduledStartTimeRaw,
				ScheduledEndTimeRaw = ev.ScheduledEndTimeRaw,
				GuildId = ev.GuildId,
				Status = ev.Status,
				Name = ev.Name,
				UserCount = ev.UserCount,
				CoverImageHash = ev.CoverImageHash,
				Exceptions = [.. ev.Exceptions]
			};
		}

		if (scheduledEvent.Creator != null)
		{
			scheduledEvent.Creator.Discord = this;
			this.UserCache.AddOrUpdate(scheduledEvent.Creator.Id, scheduledEvent.Creator, (id, old) =>
			{
				old.Username = scheduledEvent.Creator.Username;
				old.Discriminator = scheduledEvent.Creator.Discriminator;
				old.AvatarHash = scheduledEvent.Creator.AvatarHash;
				old.Flags = scheduledEvent.Creator.Flags;
				old.GlobalName = scheduledEvent.Creator.GlobalName;
				return old;
			});
		}

		foreach (var exception in scheduledEvent.Exceptions)
		{
			exception.Discord = this;
			exception.GuildId ??= guild.Id;
		}

		if (scheduledEvent.Status == ScheduledEventStatus.Completed)
		{
			guild.ScheduledEventsInternal.TryRemove(scheduledEvent.Id, out var deletedEvent);
			await this.RaiseEventAsync(this._guildScheduledEventDeleted, new(this.ServiceProvider)
			{
				ScheduledEvent = scheduledEvent,
				Guild = guild,
				Reason = ScheduledEventStatus.Completed
			}).ConfigureAwait(false);
		}
		else if (scheduledEvent.Status == ScheduledEventStatus.Canceled)
		{
			guild.ScheduledEventsInternal.TryRemove(scheduledEvent.Id, out var deletedEvent);
			scheduledEvent.Status = ScheduledEventStatus.Canceled;
			await this.RaiseEventAsync(this._guildScheduledEventDeleted, new(this.ServiceProvider)
			{
				ScheduledEvent = scheduledEvent,
				Guild = guild,
				Reason = ScheduledEventStatus.Canceled
			}).ConfigureAwait(false);
		}
		else
		{
			this.UpdateScheduledEvent(scheduledEvent, guild);
			await this.RaiseEventAsync(this._guildScheduledEventUpdated, new(this.ServiceProvider)
			{
				ScheduledEventBefore = oldEvent,
				ScheduledEventAfter = scheduledEvent,
				Guild = guild
			}).ConfigureAwait(false);
		}
	}

	/// <summary>
	///     Handles the scheduled event delete event.
	/// </summary>
	/// <param name="scheduledEvent">The deleted event.</param>
	/// <param name="guild">The guild.</param>
	internal async Task OnGuildScheduledEventDeleteEventAsync(DiscordScheduledEvent scheduledEvent, DiscordGuild guild)
	{
		scheduledEvent.Discord = this;
		foreach (var exception in scheduledEvent.Exceptions)
		{
			exception.Discord = this;
			exception.GuildId ??= guild.Id;
		}

		if (scheduledEvent.Status == ScheduledEventStatus.Scheduled)
			scheduledEvent.Status = ScheduledEventStatus.Canceled;

		if (scheduledEvent.Creator != null)
		{
			scheduledEvent.Creator.Discord = this;
			this.UserCache.AddOrUpdate(scheduledEvent.Creator.Id, scheduledEvent.Creator, (id, old) =>
			{
				old.Username = scheduledEvent.Creator.Username;
				old.Discriminator = scheduledEvent.Creator.Discriminator;
				old.AvatarHash = scheduledEvent.Creator.AvatarHash;
				old.Flags = scheduledEvent.Creator.Flags;
				old.GlobalName = scheduledEvent.Creator.GlobalName;
				return old;
			});
		}

		await this.RaiseEventAsync(this._guildScheduledEventDeleted, new(this.ServiceProvider)
		{
			ScheduledEvent = scheduledEvent,
			Guild = scheduledEvent.Guild,
			Reason = scheduledEvent.Status
		}).ConfigureAwait(false);
		guild.ScheduledEventsInternal.TryRemove(scheduledEvent.Id, out var deletedEvent);
	}

	/// <summary>
	///     Handles the scheduled event user add event.
	///     <param name="guildScheduledEventId">The event.</param>
	///     <param name="userId">The added user id.</param>
	///     <param name="exceptionId">The scheduled event exception id, if applicable.</param>
	///     <param name="guild">The guild.</param>
	/// </summary>
	internal async Task OnGuildScheduledEventUserAddedEventAsync(ulong guildScheduledEventId, ulong userId, ulong? exceptionId, DiscordGuild guild)
	{
		var scheduledEvent = this.InternalGetCachedScheduledEvent(guildScheduledEventId) ?? this.UpdateScheduledEvent(new()
		{
			Id = guildScheduledEventId,
			GuildId = guild.Id,
			Discord = this,
			UserCount = 0
		}, guild);

		scheduledEvent.UserCount++;
		scheduledEvent.Discord = this;
		guild.Discord = this;

		var user = this.GetUserAsync(userId, true).Result;
		user.Discord = this;
		var member = guild.Members.TryGetValue(userId, out var mem) ? mem : guild.GetMemberAsync(userId).Result;
		member.Discord = this;

		await this.RaiseEventAsync(this._guildScheduledEventUserAdded, new(this.ServiceProvider)
		{
			ScheduledEvent = scheduledEvent,
			Guild = guild,
			User = user,
			Member = member,
			ExceptionId = exceptionId
		}).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the scheduled event user remove event.
	///     <param name="guildScheduledEventId">The event.</param>
	///     <param name="userId">The removed user id.</param>
	///     <param name="exceptionId">The scheduled event exception id, if applicable.</param>
	///     <param name="guild">The guild.</param>
	/// </summary>
	internal async Task OnGuildScheduledEventUserRemovedEventAsync(ulong guildScheduledEventId, ulong userId, ulong? exceptionId, DiscordGuild guild)
	{
		var scheduledEvent = this.InternalGetCachedScheduledEvent(guildScheduledEventId) ?? this.UpdateScheduledEvent(new()
		{
			Id = guildScheduledEventId,
			GuildId = guild.Id,
			Discord = this,
			UserCount = 0
		}, guild);

		scheduledEvent.UserCount = scheduledEvent.UserCount == 0 ? 0 : scheduledEvent.UserCount - 1;
		scheduledEvent.Discord = this;
		guild.Discord = this;

		var user = this.GetUserAsync(userId, true).Result;
		user.Discord = this;
		var member = guild.Members.TryGetValue(userId, out var mem) ? mem : guild.GetMemberAsync(userId).Result;
		member.Discord = this;

		await this.RaiseEventAsync(this._guildScheduledEventUserRemoved, new(this.ServiceProvider)
		{
			ScheduledEvent = scheduledEvent,
			Guild = guild,
			User = user,
			Member = member,
			ExceptionId = exceptionId
		}).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the scheduled event exception create event.
	/// </summary>
	internal async Task OnGuildScheduledEventExceptionCreateEventAsync(DiscordScheduledEventException exception, DiscordGuild guild)
	{
		exception.Discord = this;
		exception.GuildId ??= guild.Id;
		this.UpsertScheduledEventException(exception, guild);

		await this.RaiseEventAsync(this._guildScheduledEventExceptionCreated, new(this.ServiceProvider)
		{
			Exception = exception,
			Guild = guild
		}).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the scheduled event exception update event.
	/// </summary>
	internal async Task OnGuildScheduledEventExceptionUpdateEventAsync(DiscordScheduledEventException exception, DiscordGuild guild)
	{
		exception.Discord = this;
		exception.GuildId ??= guild.Id;
		var oldException = this.UpsertScheduledEventException(exception, guild);

		await this.RaiseEventAsync(this._guildScheduledEventExceptionUpdated, new(this.ServiceProvider)
		{
			ExceptionBefore = oldException,
			ExceptionAfter = exception,
			Guild = guild
		}).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the scheduled event exception delete event.
	/// </summary>
	internal async Task OnGuildScheduledEventExceptionDeleteEventAsync(DiscordScheduledEventException exception, DiscordGuild guild)
	{
		exception.Discord = this;
		exception.GuildId ??= guild.Id;
		this.RemoveScheduledEventException(exception, guild);

		await this.RaiseEventAsync(this._guildScheduledEventExceptionDeleted, new(this.ServiceProvider)
		{
			Exception = exception,
			Guild = guild
		}).ConfigureAwait(false);
	}

	#endregion

	#region Guild Integration

	/// <summary>
	///     Handles the guild integration create event.
	/// </summary>
	/// <param name="guild">The guild.</param>
	/// <param name="integration">The integration.</param>
	internal async Task OnGuildIntegrationCreateEventAsync(DiscordGuild guild, DiscordIntegration integration)
	{
		integration.Discord = this;

		await this.RaiseEventAsync(this._guildIntegrationCreated, new(this.ServiceProvider)
		{
			Integration = integration,
			Guild = guild
		}).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild integration update event.
	/// </summary>
	/// <param name="guild">The guild.</param>
	/// <param name="integration">The integration.</param>
	internal async Task OnGuildIntegrationUpdateEventAsync(DiscordGuild guild, DiscordIntegration integration)
	{
		integration.Discord = this;

		await this.RaiseEventAsync(this._guildIntegrationUpdated, new(this.ServiceProvider)
		{
			Integration = integration,
			Guild = guild
		}).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild integrations update event.
	/// </summary>
	/// <param name="guild">The guild.</param>
	internal async Task OnGuildIntegrationsUpdateEventAsync(DiscordGuild guild)
	{
		var ea = new GuildIntegrationsUpdateEventArgs(this.ServiceProvider)
		{
			Guild = guild
		};
		await this.RaiseEventAsync(this._guildIntegrationsUpdated, ea).ConfigureAwait(false);
	}

	internal async Task OnGuildAppliedBoostsUpdateEventAsync(ulong boostId, DiscordGuild guild, ulong userId, DateTimeOffset? pauseEndsAt, DateTimeOffset? endsAt, bool ended)
	{
		var ea = new GuildAppliedBoostsUpdateEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			BoostId = boostId,
			User = this.UserCache.GetValueOrDefault(userId) ?? new DiscordUser
			{
				Id = userId,
				Discord = this
			},
			PauseEndsAt = pauseEndsAt,
			EndsAt = endsAt,
			Ended = ended
		};
		await this.RaiseEventAsync(this._guildAppliedBoostsUpdated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild applied boosts create event.
	/// </summary>
	/// <param name="boostId">The boost id.</param>
	/// <param name="guildId">The guild id.</param>
	/// <param name="userId">The user id.</param>
	/// <param name="pauseEndsAt">The optional pause end time.</param>
	/// <param name="endsAt">The optional boost end time.</param>
	/// <param name="ended">Whether the boost already ended.</param>
	internal async Task OnGuildAppliedBoostsCreateEventAsync(ulong boostId, ulong guildId, ulong userId, DateTimeOffset? pauseEndsAt, DateTimeOffset? endsAt, bool ended)
	{
		var guild = this.Guilds.TryGetValue(guildId, out var cachedGuild)
			? cachedGuild
			: new()
			{
				Id = guildId,
				Discord = this
			};

		var ea = new GuildAppliedBoostsCreateEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			BoostId = boostId,
			User = this.UserCache.GetValueOrDefault(userId) ?? new DiscordUser
			{
				Id = userId,
				Discord = this
			},
			PauseEndsAt = pauseEndsAt,
			EndsAt = endsAt,
			Ended = ended
		};
		await this.RaiseEventAsync(this._guildAppliedBoostsCreated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild applied boosts delete event.
	/// </summary>
	/// <param name="boostId">The boost id.</param>
	/// <param name="guildId">The guild id.</param>
	/// <param name="userId">The user id.</param>
	/// <param name="pauseEndsAt">The optional pause end time.</param>
	/// <param name="endsAt">The optional boost end time.</param>
	/// <param name="ended">Whether the boost already ended.</param>
	internal async Task OnGuildAppliedBoostsDeleteEventAsync(ulong boostId, ulong guildId, ulong userId, DateTimeOffset? pauseEndsAt, DateTimeOffset? endsAt, bool ended)
	{
		var guild = this.Guilds.TryGetValue(guildId, out var cachedGuild)
			? cachedGuild
			: new()
			{
				Id = guildId,
				Discord = this
			};

		var ea = new GuildAppliedBoostsDeleteEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			BoostId = boostId,
			User = this.UserCache.GetValueOrDefault(userId) ?? new DiscordUser
			{
				Id = userId,
				Discord = this
			},
			PauseEndsAt = pauseEndsAt,
			EndsAt = endsAt,
			Ended = ended
		};
		await this.RaiseEventAsync(this._guildAppliedBoostsDeleted, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild powerup entitlements create event.
	/// </summary>
	/// <param name="entitlements">The created entitlements.</param>
	/// <param name="guildId">The guild id.</param>
	internal async Task OnGuildPowerupEntitlementsCreateEventAsync(List<DiscordEntitlement> entitlements, ulong guildId)
	{
		var guild = this.Guilds.TryGetValue(guildId, out var cachedGuild)
			? cachedGuild
			: new()
			{
				Id = guildId,
				Discord = this
			};

		foreach (var entitlement in entitlements)
		{
			entitlement.Discord = this;
			entitlement.GuildId ??= guildId;
			if (entitlement.Sku is not null)
				entitlement.Sku.Discord = this;
		}

		var ea = new GuildPowerupEntitlementsCreateEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			Entitlements = entitlements
		};
		await this.RaiseEventAsync(this._guildPowerupEntitlementsCreated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild powerup entitlements delete event.
	/// </summary>
	/// <param name="entitlements">The deleted entitlements.</param>
	/// <param name="guildId">The guild id.</param>
	internal async Task OnGuildPowerupEntitlementsDeleteEventAsync(List<DiscordEntitlement> entitlements, ulong guildId)
	{
		var guild = this.Guilds.TryGetValue(guildId, out var cachedGuild)
			? cachedGuild
			: new()
			{
				Id = guildId,
				Discord = this
			};

		foreach (var entitlement in entitlements)
		{
			entitlement.Discord = this;
			entitlement.GuildId ??= guildId;
			if (entitlement.Sku is not null)
				entitlement.Sku.Discord = this;
		}

		var ea = new GuildPowerupEntitlementsDeleteEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			Entitlements = entitlements
		};
		await this.RaiseEventAsync(this._guildPowerupEntitlementsDeleted, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild integration delete event.
	/// </summary>
	/// <param name="guild">The guild.</param>
	/// <param name="integrationId">The integration id.</param>
	/// <param name="applicationId">The optional application id.</param>
	internal async Task OnGuildIntegrationDeleteEventAsync(DiscordGuild guild, ulong integrationId, ulong? applicationId)
		=> await this.RaiseEventAsync(this._guildIntegrationDeleted, new(this.ServiceProvider)
		{
			Guild = guild,
			IntegrationId = integrationId,
			ApplicationId = applicationId
		}).ConfigureAwait(false);

	#endregion

	#region Guild Member

	/// <summary>
	///     Handles the guild member add event.
	/// </summary>
	/// <param name="member">The transport member.</param>
	/// <param name="guild">The guild.</param>
	internal async Task OnGuildMemberAddEventAsync(TransportMember member, DiscordGuild guild)
	{
		var usr = new DiscordUser(member.User)
		{
			Discord = this
		};
		usr = this.UserCache.AddOrUpdate(member.User.Id, usr, (id, old) =>
		{
			old.Username = usr.Username;
			old.Discriminator = usr.Discriminator;
			old.AvatarHash = usr.AvatarHash;
			old.BannerHash = usr.BannerHash;
			old.BannerColorInternal = usr.BannerColorInternal;
			old.AvatarDecorationData = usr.AvatarDecorationData;
			old.Collectibles = usr.Collectibles;
			old.IsSystem = usr.IsSystem;
			old.IsBot = usr.IsBot;
			old.ThemeColorsInternal = usr.ThemeColorsInternal;
			old.VadColorsInternal = usr.VadColorsInternal;
			old.Pronouns = usr.Pronouns;
			old.Locale = usr.Locale;
			old.GlobalName = usr.GlobalName;
			old.PrimaryGuild = usr.PrimaryGuild;
			old.DisplayNameStyles = usr.DisplayNameStyles;
			return old;
		});

		var mbr = new DiscordMember(member)
		{
			Discord = this,
			GuildId = guild.Id
		};

		guild.MembersInternal[mbr.Id] = mbr;
		guild.MemberCount++;

		var ea = new GuildMemberAddEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			Member = mbr
		};
		await this.RaiseEventAsync(this._guildMemberAdded, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild member remove event.
	/// </summary>
	/// <param name="user">The transport user.</param>
	/// <param name="guild">The guild.</param>
	internal async Task OnGuildMemberRemoveEventAsync(TransportUser user, DiscordGuild guild)
	{
		var usr = new DiscordUser(user);

		if (!guild.MembersInternal.TryRemove(user.Id, out var mbr))
			mbr = new(usr)
			{
				Discord = this,
				GuildId = guild.Id
			};
		guild.MemberCount--;

		_ = this.UserCache.AddOrUpdate(user.Id, usr, (old, @new) => @new);

		var ea = new GuildMemberRemoveEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			Member = mbr
		};
		await this.RaiseEventAsync(this._guildMemberRemoved, ea).ConfigureAwait(false);

		this.RemovePresence(guild.Id, user.Id);
	}

	/// <summary>
	///     Handles the guild member update event.
	/// </summary>
	/// <param name="member">The transport member.</param>
	/// <param name="guild">The guild.</param>
	/// <param name="roles">The roles.</param>
	/// <param name="nick">The nick.</param>
	/// <param name="pending">Whether the member is pending.</param>
	internal async Task OnGuildMemberUpdateEventAsync(TransportMember member, DiscordGuild guild, IEnumerable<ulong> roles, string nick, bool? pending)
	{
		var usr = new DiscordUser(member.User)
		{
			Discord = this
		};
		usr = this.UserCache.AddOrUpdate(usr.Id, usr, (id, old) =>
		{
			old.Username = usr.Username;
			old.Discriminator = usr.Discriminator;
			old.AvatarHash = usr.AvatarHash;
			old.BannerHash = usr.BannerHash;
			old.BannerColorInternal = usr.BannerColorInternal;
			old.AvatarDecorationData = usr.AvatarDecorationData;
			old.Collectibles = usr.Collectibles;
			old.IsSystem = usr.IsSystem;
			old.IsBot = usr.IsBot;
			old.ThemeColorsInternal = usr.ThemeColorsInternal;
			old.VadColorsInternal = usr.VadColorsInternal;
			old.Pronouns = usr.Pronouns;
			old.Locale = usr.Locale;
			old.GlobalName = usr.GlobalName;
			old.PrimaryGuild = usr.PrimaryGuild;
			old.DisplayNameStyles = usr.DisplayNameStyles;
			return old;
		});

		if (!guild.Members.TryGetValue(member.User.Id, out var mbr))
			mbr = new(member)
			{
				Discord = this,
				GuildId = guild.Id
			};
		var old = mbr;

		// TODO: fixme
		var gAvOld = old.GuildAvatarHash;
		var gBaOld = old.GuildBannerHash;
		var gAvDeDaOld = old.GuildAvatarDecorationData;
		var gCollectiblesOld = old.GuildCollectibles;
		var avOld = old.AvatarHash;
		var nickOld = mbr.Nickname;
		var pendingOld = mbr.IsPending;
		var rolesOld = new ReadOnlyCollection<DiscordRole>([.. mbr.Roles]);
		var cduOld = mbr.CommunicationDisabledUntil;
		var udauOld = mbr.UnusualDmActivityUntil;
		mbr.MemberFlags = member.MemberFlags;
		mbr.AvatarHashInternal = member.AvatarHash;
		mbr.GuildAvatarHash = member.GuildAvatarHash;
		mbr.GuildBannerHash = member.GuildBannerHash;
		mbr.GuildAvatarDecorationData = member.GuildAvatarDecorationData;
		mbr.GuildCollectibles = member.GuildCollectibles;
		mbr.Nickname = nick;
		mbr.GuildPronouns = member.GuildPronouns;
		mbr.IsPending = pending;
		mbr.CommunicationDisabledUntil = member.CommunicationDisabledUntil;
		mbr.UnusualDmActivityUntil = member.UnusualDmActivityUntil;
		mbr.PremiumSince = member.PremiumSince;
		if (member.JoinedAt != default)
			mbr.JoinedAt = member.JoinedAt;
		mbr.RoleIdsInternal.Clear();
		mbr.RoleIdsInternal.AddRange(roles);
		guild.MembersInternal.AddOrUpdate(member.User.Id, mbr, (id, oldMbr) => oldMbr);

		var timeoutUntil = member.CommunicationDisabledUntil;
		/*this.Logger.LogTrace($"Timeout:\nBefore - {cduOld}\nAfter - {timeoutUntil}");
		if ((timeoutUntil.HasValue && cduOld.HasValue) || (timeoutUntil == null && cduOld.HasValue) || (timeoutUntil.HasValue && cduOld == null))
		{
			// We are going to add a scheduled timer to assure that we get a auditlog entry.

			var id = $"tt-{mbr.Id}-{guild.Id}-{DateTime.Now.ToLongTimeString()}";

			this._tempTimers.Add(
				id,
				new(
					new TimeoutHandler(
						mbr,
						guild,
						cduOld,
						timeoutUntil
					),
					new Timer(
						this.TimeoutTimer,
						id,
						2000,
						Timeout.Infinite
					)
				)
			);

			this.Logger.LogTrace("Scheduling timeout event.");

			return;
		}*/

		//this.Logger.LogTrace("No timeout detected. Continuing on normal operation.");

		var eargs = new GuildMemberUpdateEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			Member = mbr,
			NicknameAfter = mbr.Nickname,
			RolesAfter = new ReadOnlyCollection<DiscordRole>([.. mbr.Roles]),
			PendingAfter = mbr.IsPending,
			TimeoutAfter = mbr.CommunicationDisabledUntil,
			AvatarHashAfter = mbr.AvatarHash,
			GuildAvatarHashAfter = mbr.GuildAvatarHash,
			GuildBannerHashAfter = mbr.GuildBannerHash,
			GuildAvatarDecorationDataAfter = mbr.GuildAvatarDecorationData,
			GuildCollectiblesAfter = mbr.GuildCollectibles,
			UnusualDmActivityAfter = mbr.UnusualDmActivityUntil,
			NicknameBefore = nickOld,
			RolesBefore = rolesOld,
			PendingBefore = pendingOld,
			TimeoutBefore = cduOld,
			AvatarHashBefore = avOld,
			GuildAvatarHashBefore = gAvOld,
			UnusualDmActivityBefore = udauOld,
			GuildBannerHashBefore = gBaOld,
			GuildAvatarDecorationDataBefore = gAvDeDaOld,
			GuildCollectiblesBefore = gCollectiblesOld
		};

		await this.RaiseEventAsync(this._guildMemberUpdated, eargs).ConfigureAwait(false);

		var timeoutBefore = (eargs.TimeoutBefore ?? DateTimeOffset.UtcNow) > DateTimeOffset.UtcNow ? eargs.TimeoutBefore : null; // safe guard in case timeout isnt null despite being in the past
		var timeoutAfter = (eargs.TimeoutAfter ?? DateTimeOffset.MinValue) > DateTimeOffset.UtcNow ? eargs.TimeoutAfter : null; // i remember that being an issue, idk if its fixed

		if (timeoutBefore is null && timeoutAfter is not null)
			await this.RaiseEventAsync(this._guildMemberTimeoutAdded, new(this.ServiceProvider)
			{
				Guild = guild,
				Target = mbr,
				Timeout = timeoutAfter.Value
			});

		if (timeoutBefore is not null && timeoutAfter is not null)
			await this.RaiseEventAsync(this._guildMemberTimeoutChanged, new(this.ServiceProvider)
			{
				Guild = guild,
				Target = mbr,
				TimeoutBefore = timeoutBefore.Value,
				TimeoutAfter = timeoutAfter.Value
			});

		if (timeoutBefore is not null && timeoutAfter is null)
			await this.RaiseEventAsync(this._guildMemberTimeoutRemoved, new(this.ServiceProvider)
			{
				Guild = guild,
				Target = mbr,
				TimeoutBefore = timeoutBefore.Value
			});
	}

	/// <summary>
	///     Handles the guild members chunk event.
	/// </summary>
	/// <param name="dat">The raw chunk data.</param>
	internal async Task OnGuildMembersChunkEventAsync(JObject dat)
	{
		var guild = this.Guilds[(ulong)dat["guild_id"]!];
		var chunkIndex = (int)dat["chunk_index"]!;
		var chunkCount = (int)dat["chunk_count"]!;
		var nonce = (string)dat["nonce"]!;

		var mbrs = new HashSet<DiscordMember>();
		var pres = new HashSet<DiscordPresence>();

		var members = dat["members"]!.ToObject<TransportMember[]>()!;

		foreach (var member in members)
		{
			var mbr = new DiscordMember(member)
			{
				Discord = this,
				GuildId = guild.Id
			};

			if (!this.UserCache.ContainsKey(mbr.Id))
				this.UserCache[mbr.Id] = new(member.User)
				{
					Discord = this
				};

			guild.MembersInternal[mbr.Id] = mbr;

			mbrs.Add(mbr);
		}

		guild.MemberCount = guild.MembersInternal.Count;

		var ea = new GuildMembersChunkEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			Members = new ReadOnlySet<DiscordMember>(mbrs),
			ChunkIndex = chunkIndex,
			ChunkCount = chunkCount,
			Nonce = nonce
		};

		if (dat["presences"] is not null)
		{
			var presences = dat["presences"]?.ToObject<List<DiscordPresence>?>();
			if (presences is not null)
				foreach (var presence in presences)
					pres.Add(this.CachePresence(guild, this.PreparePresence(presence, guild)));

			ea.Presences = new ReadOnlySet<DiscordPresence>(pres);
		}

		if (dat["not_found"] is not null)
		{
			var nf = dat["not_found"]!.ToObject<ISet<ulong>>()!;
			ea.NotFound = new ReadOnlySet<ulong>(nf);
		}

		await this.RaiseEventAsync(this._guildMembersChunked, ea).ConfigureAwait(false);
	}

	#endregion

	#region Guild Role

	/// <summary>
	///     Handles the guild role create event.
	/// </summary>
	/// <param name="role">The role.</param>
	/// <param name="guild">The guild.</param>
	internal async Task OnGuildRoleCreateEventAsync(DiscordRole role, DiscordGuild guild)
	{
		role.Discord = this;
		role.GuildId = guild.Id;

		guild.RolesInternal[role.Id] = role;

		var ea = new GuildRoleCreateEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			Role = role
		};
		await this.RaiseEventAsync(this._guildRoleCreated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild role update event.
	/// </summary>
	/// <param name="role">The role.</param>
	/// <param name="guild">The guild.</param>
	internal async Task OnGuildRoleUpdateEventAsync(DiscordRole role, DiscordGuild guild)
	{
		var newRole = guild.GetRole(role.Id);
		var oldRole = this.CreateRoleSnapshot(newRole ?? role, guild);

		if (newRole is null)
		{
			this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received guild_role_update for uncached role {RoleId} in guild {GuildId}; refreshing cache from payload.", role.Id, guild.Id);
			role.Discord = this;
			role.GuildId = guild.Id;
			role.GuildInternal = guild;
			guild.RolesInternal[role.Id] = role;
			newRole = role;
		}
		else
		{
			newRole.GuildId = guild.Id;
			newRole.ColorInternal = role.ColorInternal;
			newRole.Discord = this;
			newRole.GuildInternal = guild;
			newRole.IsHoisted = role.IsHoisted;
			newRole.IsManaged = role.IsManaged;
			newRole.IsMentionable = role.IsMentionable;
			newRole.Name = role.Name;
			newRole.Version = role.Version;
			newRole.Description = role.Description;
			newRole.Permissions = role.Permissions;
			newRole.Position = role.Position;
			newRole.IconHash = role.IconHash;
			newRole.Tags = role.Tags;
			newRole.UnicodeEmojiString = role.UnicodeEmojiString;
			newRole.Flags = role.Flags;
			newRole.Colors = role.Colors;
		}

		var ea = new GuildRoleUpdateEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			RoleAfter = newRole,
			RoleBefore = oldRole
		};
		await this.RaiseEventAsync(this._guildRoleUpdated, ea).ConfigureAwait(false);
	}

	private DiscordRole CreateRoleSnapshot(DiscordRole source, DiscordGuild guild)
		=> new()
		{
			Id = source.Id,
			Discord = this,
			GuildId = guild.Id,
			GuildInternal = guild,
			Name = source.Name,
			Version = source.Version,
			Description = source.Description,
			ColorInternal = source.ColorInternal,
			IsHoisted = source.IsHoisted,
			Position = source.Position,
			Permissions = source.Permissions,
			IsManaged = source.IsManaged,
			IsMentionable = source.IsMentionable,
			Tags = source.Tags,
			IconHash = source.IconHash,
			UnicodeEmojiString = source.UnicodeEmojiString,
			Flags = source.Flags,
			Colors = source.Colors
		};

	private DiscordGuild GetCachedOrTransientGuild(ulong guildId)
		=> this.InternalGetCachedGuild(guildId) ?? this.CreateTransientGuild(guildId);

	private DiscordGuild CreateTransientGuild(ulong guildId)
		=> new()
		{
			Id = guildId,
			Discord = this
		};

	/// <summary>
	///     Handles the guild role delete event.
	/// </summary>
	/// <param name="roleId">The role id.</param>
	/// <param name="guild">The guild.</param>
	internal async Task OnGuildRoleDeleteEventAsync(ulong roleId, DiscordGuild guild)
	{
		if (!guild.RolesInternal.TryRemove(roleId, out var role))
			this.Logger.LogWarning($"Attempted to delete a nonexistent role ({roleId}) from guild ({guild}).");

		var ea = new GuildRoleDeleteEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			Role = role
		};
		await this.RaiseEventAsync(this._guildRoleDeleted, ea).ConfigureAwait(false);
	}

	#endregion

	#region Guild Soundboard Sounds

	/// <summary>
	///     Handles the guild soundboard sound create event.
	/// </summary>
	/// <param name="guildId">The guild id.</param>
	/// <param name="sound">The sound.</param>
	internal async Task OnGuildSoundboardSoundCreateEventAsync(DiscordSoundboardSound sound, ulong guildId)
	{
		var guild = this.Guilds[guildId];
		sound.Discord = this;
		sound.GuildId ??= guildId;
		guild.SoundboardSoundsInternal.TryAdd(sound.Id, sound);
		var args = new GuildSoundboardSoundCreateEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			SoundboardSound = sound
		};
		await this.RaiseEventAsync(this._guildSoundboardSoundCreated, args).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild soundboard sound update event.
	/// </summary>
	/// <param name="guildId">The guild id.</param>
	/// <param name="sound">The sound.</param>
	internal async Task OnGuildSoundboardSoundUpdateEventAsync(DiscordSoundboardSound sound, ulong guildId)
	{
		var guild = this.Guilds[guildId];
		sound.Discord = this;
		sound.GuildId ??= guildId;
		guild.SoundboardSoundsInternal.TryRemove(sound.Id, out _);
		guild.SoundboardSoundsInternal.TryAdd(sound.Id, sound);
		var args = new GuildSoundboardSoundUpdateEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			SoundboardSound = sound
		};
		await this.RaiseEventAsync(this._guildSoundboardSoundUpdated, args).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild soundboard sound delete event.
	/// </summary>
	/// <param name="guildId">The guild id.</param>
	/// <param name="soundId">The sound id.</param>
	/// <returns></returns>
	internal async Task OnGuildSoundboardSoundDeleteEventAsync(ulong soundId, ulong guildId)
	{
		var guild = this.Guilds[guildId];
		guild.SoundboardSoundsInternal.TryRemove(soundId, out var sound);
		var args = new GuildSoundboardSoundDeleteEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			SoundboardSoundId = soundId,
			SoundboardSound = sound
		};
		await this.RaiseEventAsync(this._guildSoundboardSoundDeleted, args).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild soundboard sounds update event.
	/// </summary>
	/// <param name="guildId">The guild id.</param>
	/// <param name="sounds">The sounds.</param>
	internal async Task OnGuildSoundboardSoundsUpdateEventAsync(List<DiscordSoundboardSound> sounds, ulong guildId)
	{
		var guild = this.Guilds[guildId];
		guild.SoundboardSoundsInternal.Clear();
		foreach (var sound in sounds)
		{
			sound.Discord = this;
			sound.GuildId ??= guildId;
			guild.SoundboardSoundsInternal[sound.Id] = sound;
		}

		var args = new GuildSoundboardSoundsUpdateEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			SoundboardSounds = sounds
		};
		await this.RaiseEventAsync(this._guildSoundboardSoundsUpdated, args).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the soundboard sounds event.
	/// </summary>
	/// <param name="sounds">The sounds.</param>
	/// <param name="guildId">The guild id.</param>
	internal async Task OnSoundboardSoundsEventAsync(List<DiscordSoundboardSound> sounds, ulong guildId)
	{
		var exists = this.GuildsInternal.TryGetValue(guildId, out var cachedGuild);
		var guild = cachedGuild ?? new() { Id = guildId, Discord = this };

		if (exists && cachedGuild is not null)
		{
			cachedGuild.SoundboardSoundsInternal.Clear();
			foreach (var sound in sounds)
			{
				sound.Discord = this;
				sound.GuildId ??= guildId;
				cachedGuild.SoundboardSoundsInternal.TryAdd(sound.Id, sound);
			}
		}

		if (this._soundboardSounds is not null)
			await this.RaiseEventAsync(this._soundboardSounds, new(this.ServiceProvider)
			{
				GuildId = guildId,
				Guild = guild,
				Sounds = sounds
			}).ConfigureAwait(false);
	}

	#endregion

	/// <summary>
	///     Handles the channel info event.
	/// </summary>
	/// <param name="channelInfos">The channel infos.</param>
	/// <param name="guildId">The guild id.</param>
	internal async Task OnChannelInfoEventAsync(List<DiscordChannelInfo> channelInfos, ulong guildId)
	{
		var exists = this.GuildsInternal.TryGetValue(guildId, out var cachedGuild);
		var guild = cachedGuild ?? new() { Id = guildId, Discord = this };

		if (exists && cachedGuild is not null)
		{
			foreach (var channelInfo in channelInfos)
			{
				channelInfo.Discord = this;
				if (cachedGuild.ChannelsInternal.TryGetValue(channelInfo.Id, out var cachedChannel))
				{
					cachedChannel.Status = channelInfo.Status;
					cachedChannel.VoiceStartTime = channelInfo.VoiceStartTime;
				}
			}
		}

		if (this._channelInfo is not null)
			await this.RaiseEventAsync(this._channelInfo, new(this.ServiceProvider)
			{
				GuildId = guildId,
				Guild = guild,
				Channels = channelInfos
			}).ConfigureAwait(false);
	}

	#region Invite

	/// <summary>
	///     Handles the invite create event.
	/// </summary>
	/// <param name="channelId">The channel id.</param>
	/// <param name="guildId">The guild id.</param>
	/// <param name="invite">The invite.</param>
	internal async Task OnInviteCreateEventAsync(ulong channelId, ulong guildId, DiscordInvite invite)
	{
		var guild = this.InternalGetCachedGuild(guildId);
		var channel = this.InternalGetCachedChannel(channelId);

		invite.Discord = this;

		if (invite.Inviter is not null)
		{
			invite.Inviter.Discord = this;
			this.UserCache.AddOrUpdate(invite.Inviter.Id, invite.Inviter, (old, @new) => @new);
		}

		invite.Channel?.Discord = this;
		invite.Guild?.Discord = this;
		invite.TargetUser?.Discord = this;
		invite.TargetApplication?.Discord = this;
		invite.GuildScheduledEvent?.Discord = this;
		invite.Profile?.Discord = this;
		if (invite.RolesInternal is not null)
		{
			foreach (var role in invite.RolesInternal)
				role.Discord = this;
		}

		guild?.Invites[invite.Code] = invite;

		var ea = new InviteCreateEventArgs(this.ServiceProvider)
		{
			Channel = channel,
			Guild = guild,
			Invite = invite
		};
		await this.RaiseEventAsync(this._inviteCreated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the invite delete event.
	/// </summary>
	/// <param name="channelId">The channel id.</param>
	/// <param name="guildId">The guild id.</param>
	/// <param name="dat">The raw invite.</param>
	internal async Task OnInviteDeleteEventAsync(ulong channelId, ulong guildId, JToken dat)
	{
		var guild = this.InternalGetCachedGuild(guildId) ?? new DiscordGuild
		{
			Id = guildId,
			Discord = this
		};
		var channel = this.InternalGetCachedChannel(channelId);

		if (!guild.Invites.TryRemove(dat["code"]!.ToString(), out var invite))
		{
			invite = dat.ToObject<DiscordInvite>();
			invite!.Discord = this;
			invite.Channel?.Discord = this;
			invite.Guild?.Discord = this;
			invite.TargetUser?.Discord = this;
			invite.TargetApplication?.Discord = this;
			invite.GuildScheduledEvent?.Discord = this;
			invite.Profile?.Discord = this;
			if (invite.RolesInternal is not null)
			{
				foreach (var role in invite.RolesInternal)
					role.Discord = this;
			}
		}

		invite.IsRevoked = true;

		var ea = new InviteDeleteEventArgs(this.ServiceProvider)
		{
			Channel = channel,
			Guild = guild,
			Invite = invite
		};
		await this.RaiseEventAsync(this._inviteDeleted, ea).ConfigureAwait(false);
	}

	#endregion

	#region Guild Member Application

	/// <summary>
	///     Handles the guild join request create event.
	/// </summary>
	/// <param name="guild">The guild.</param>
	/// <param name="statusType">The join request status.</param>
	/// <param name="request">The join request.</param>
	internal async Task OnGuildJoinRequestCreateAsync(DiscordGuild guild, JoinRequestStatusType statusType, DiscordGuildJoinRequest request)
	{
		request.Discord = this;
		var ea = new GuildJoinRequestCreateEventArgs(this.ServiceProvider)
		{
			Request = request,
			User = request.User,
			Status = statusType,
			Guild = guild
		};
		await this.RaiseEventAsync(this._guildJoinRequestCreated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild join request update event.
	/// </summary>
	/// <param name="guild">The guild.</param>
	/// <param name="statusType">The join request status.</param>
	/// <param name="request">The join request.</param>
	internal async Task OnGuildJoinRequestUpdateAsync(DiscordGuild guild, JoinRequestStatusType statusType, DiscordGuildJoinRequest request)
	{
		request.Discord = this;
		var ea = new GuildJoinRequestUpdateEventArgs(this.ServiceProvider)
		{
			Request = request,
			User = request.User,
			Status = statusType,
			Guild = guild
		};
		await this.RaiseEventAsync(this._guildJoinRequestUpdated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild join request delete event.
	/// </summary>
	/// <param name="requestId">The request id.</param>
	/// <param name="userId">The user id.</param>
	/// <param name="guild">The guild.</param>
	internal async Task OnGuildJoinRequestDeleteAsync(ulong requestId, ulong userId, DiscordGuild guild)
	{
		var user = this.GetCachedOrEmptyUserInternal(userId);
		var ea = new GuildJoinRequestDeleteEventArgs(this.ServiceProvider)
		{
			User = user,
			Guild = guild,
			RequestId = requestId
		};
		await this.RaiseEventAsync(this._guildJoinRequestDeleted, ea).ConfigureAwait(false);
	}

	#endregion

	#region Message

	/// <summary>
	///     Handles the message acknowledge event.
	/// </summary>
	/// <param name="chn">The channel.</param>
	/// <param name="messageId">The message id.</param>
	internal async Task OnMessageAckEventAsync(DiscordChannel chn, ulong messageId)
	{
		if (this.MessageCache == null || !this.MessageCache.TryGet(xm => xm.Id == messageId && xm.ChannelId == chn.Id, out var msg))
			msg = new()
			{
				Id = messageId,
				ChannelId = chn.Id,
				Discord = this
			};

		await this.RaiseEventAsync(this._messageAcknowledged, new(this.ServiceProvider)
		{
			Message = msg
		}).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the message create event.
	/// </summary>
	/// <param name="message">The message.</param>
	/// <param name="author">The transport user (author).</param>
	/// <param name="member">The transport member.</param>
	/// <param name="referenceAuthor">The reference transport user (author).</param>
	/// <param name="referenceMember">The reference transport member.</param>
	internal async Task OnMessageCreateEventAsync(DiscordMessage message, TransportUser author, TransportMember member, TransportUser referenceAuthor, TransportMember referenceMember)
	{
		message.Discord = this;
		this.PopulateMessageReactionsAndCache(message, author, member);
		message.PopulateMentions();

		if (message.Channel is null && message.ChannelId == 0)
			this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Channel which the last message belongs to is not in cache - cache state might be invalid!");

		if (message.ReferencedMessage is not null)
		{
			message.ReferencedMessage.Discord = this;
			this.PopulateMessageReactionsAndCache(message.ReferencedMessage, referenceAuthor, referenceMember);
			message.ReferencedMessage.PopulateMentions();
		}

		message.MessageSnapshots?.ForEach(x =>
		{
			x.Message.Discord = this;
			if (x.Message.MentionedUsersInternal.Count is not 0)
				x.Message.MentionedUsersInternal.ForEach(u => u.Discord = this);
			if (x.Message.AttachmentsInternal.Count is not 0)
				x.Message.AttachmentsInternal.ForEach(a => a.Discord = this);
			if (x.Message.EmbedsInternal.Count is not 0)
				x.Message.EmbedsInternal.ForEach(a => a.Discord = this);
			if (message.Reference is { GuildId: not null })
				x.Message.GuildId = message.Reference.GuildId;
			if (x.Message.MentionedChannelsInternal.Count is not 0)
				x.Message.MentionedChannelsInternal.ForEach(u => u.Discord = this);
			if (x.Message.MentionedRolesInternal.Count is not 0)
				x.Message.MentionedRolesInternal.ForEach(u => u.Discord = this);
			x.Message.PopulateMentions();
		});

		foreach (var sticker in message.Stickers)
			sticker.Discord = this;

		var ea = new MessageCreateEventArgs(this.ServiceProvider)
		{
			Message = message,
			MentionedUsers = message.MentionedUsersInternal.Count is not 0 ? new ReadOnlyCollection<DiscordUser>(message.MentionedUsersInternal) : [],
			MentionedRoles = message.MentionedRolesInternal.Count is not 0 ? new ReadOnlyCollection<DiscordRole>(message.MentionedRolesInternal) : [],
			MentionedChannels = message.MentionedChannelsInternal.Count is not 0 ? new ReadOnlyCollection<DiscordChannel>(message.MentionedChannelsInternal) : []
		};
		await this.InternalMessageCreated.InvokeAsync(this, ea).ConfigureAwait(false);
		await this.RaiseEventAsync(this._messageCreated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the message update event.
	/// </summary>
	/// <param name="message">The message.</param>
	/// <param name="rawData">The raw gateway payload for the message update event.</param>
	/// <param name="author">The transport user (author).</param>
	/// <param name="member">The transport member.</param>
	/// <param name="referenceAuthor">The reference transport user (author).</param>
	/// <param name="referenceMember">The reference transport member.</param>
	internal async Task OnMessageUpdateEventAsync(DiscordMessage message, JObject rawData, TransportUser author, TransportMember member, TransportUser referenceAuthor, TransportMember referenceMember)
	{
		DiscordGuild guild;

		message.Discord = this;
		var eventMessage = message;

		DiscordMessage oldmsg = null;
		if (this.Configuration.Cache.MessageCacheSize == 0
			|| this.MessageCache == null
			|| !this.MessageCache.TryGet(xm => xm.Id == eventMessage.Id && xm.ChannelId == eventMessage.ChannelId, out message))
		{
			message = eventMessage;
			this.PopulateMessageReactionsAndCache(message, author, member);
			guild = message.Channel?.Guild;

			if (message.ReferencedMessage != null)
			{
				message.ReferencedMessage.Discord = this;
				this.PopulateMessageReactionsAndCache(message.ReferencedMessage, referenceAuthor, referenceMember);
				message.ReferencedMessage.PopulateMentions();
			}
		}
		else
		{
			oldmsg = new(message);

			guild = message.Channel?.Guild;
			if (rawData.TryGetValue("edited_timestamp", out _))
				message.EditedTimestampRaw = eventMessage.EditedTimestampRaw;
			if (rawData.TryGetValue("content", out _) && eventMessage.Content != null)
				message.Content = eventMessage.Content;
			if (rawData.TryGetValue("attachments", out _))
			{
				message.AttachmentsInternal.Clear();
				message.AttachmentsInternal.AddRange(eventMessage.AttachmentsInternal);
			}
			if (rawData.TryGetValue("embeds", out _))
			{
				message.EmbedsInternal.Clear();
				message.EmbedsInternal.AddRange(eventMessage.EmbedsInternal);
			}
			if (rawData.TryGetValue("components", out _))
				message.Components = eventMessage.Components;
			if (rawData.TryGetValue("mention_everyone", out _))
				message.MentionEveryone = eventMessage.MentionEveryone;
			if (rawData.TryGetValue("mentions", out _))
			{
				message.MentionedUsersInternal.Clear();
				message.MentionedUsersInternal.AddRange(eventMessage.MentionedUsersInternal);
			}
			if (rawData.TryGetValue("mention_roles", out _))
			{
				message.MentionedRoleIds = [.. eventMessage.MentionedRoleIds];
				message.MentionedRolesInternal.Clear();
				message.MentionedRolesInternal.AddRange(eventMessage.MentionedRolesInternal);
			}
			if (rawData.TryGetValue("mention_channels", out _))
			{
				message.MentionedChannelsPartial = [.. eventMessage.MentionedChannelsPartial];
				message.MentionedChannelsInternal.Clear();
				message.MentionedChannelsInternal.AddRange(eventMessage.MentionedChannelsInternal);
			}
			if (rawData.TryGetValue("flags", out _))
				message.Flags = eventMessage.Flags;
			if (rawData.TryGetValue("pinned", out _))
				message.Pinned = eventMessage.Pinned;
			if (rawData.TryGetValue("tts", out _))
				message.IsTts = eventMessage.IsTts;
			if (rawData.TryGetValue("poll", out _))
			{
				message.Poll = eventMessage.Poll;
				if (message.Poll is not null)
				{
					message.Poll.ChannelId = message.ChannelId;
					message.Poll.MessageId = message.Id;
					message.Poll.Discord = this;
				}
			}
		}

		message.MessageSnapshots?.ForEach(x =>
		{
			x.Message.Discord = this;
			if (x.Message.MentionedUsersInternal.Count is not 0)
				x.Message.MentionedUsersInternal.ForEach(u => u.Discord = this);
			if (x.Message.AttachmentsInternal.Count is not 0)
				x.Message.AttachmentsInternal.ForEach(a => a.Discord = this);
			if (x.Message.EmbedsInternal.Count is not 0)
				x.Message.EmbedsInternal.ForEach(a => a.Discord = this);
			if (message.Reference is { GuildId: not null })
				x.Message.GuildId = message.Reference.GuildId;
			if (x.Message.MentionedChannelsInternal.Count is not 0)
				x.Message.MentionedChannelsInternal.ForEach(u => u.Discord = this);
			if (x.Message.MentionedRolesInternal.Count is not 0)
				x.Message.MentionedRolesInternal.ForEach(u => u.Discord = this);
			x.Message.PopulateMentions();
		});

		oldmsg?.MessageSnapshots?.ForEach(x =>
		{
			x.Message.Discord = this;
			if (x.Message.MentionedUsersInternal.Count is not 0)
				x.Message.MentionedUsersInternal.ForEach(u => u.Discord = this);
			if (x.Message.AttachmentsInternal.Count is not 0)
				x.Message.AttachmentsInternal.ForEach(a => a.Discord = this);
			if (x.Message.EmbedsInternal.Count is not 0)
				x.Message.EmbedsInternal.ForEach(a => a.Discord = this);
			if (oldmsg.Reference is { GuildId: not null })
				x.Message.GuildId = oldmsg.Reference.GuildId;
			if (x.Message.MentionedChannelsInternal.Count is not 0)
				x.Message.MentionedChannelsInternal.ForEach(u => u.Discord = this);
			if (x.Message.MentionedRolesInternal.Count is not 0)
				x.Message.MentionedRolesInternal.ForEach(u => u.Discord = this);
			x.Message.PopulateMentions();
		});

		message.PopulateMentions();

		var ea = new MessageUpdateEventArgs(this.ServiceProvider)
		{
			Message = message,
			MessageBefore = oldmsg,
			MentionedUsers = new ReadOnlyCollection<DiscordUser>(message.MentionedUsersInternal),
			MentionedRoles = message.MentionedRolesInternal != null ? new ReadOnlyCollection<DiscordRole>(message.MentionedRolesInternal) : null,
			MentionedChannels = message.MentionedChannelsInternal != null ? new ReadOnlyCollection<DiscordChannel>(message.MentionedChannelsInternal) : null
		};
		await this.RaiseEventAsync(this._messageUpdated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the message delete event.
	/// </summary>
	/// <param name="messageId">The message id.</param>
	/// <param name="channelId">The channel id.</param>
	/// <param name="guildId">The optional guild id.</param>
	internal async Task OnMessageDeleteEventAsync(ulong messageId, ulong channelId, ulong? guildId)
	{
		var channel = this.InternalGetCachedChannel(channelId) ?? this.InternalGetCachedThread(channelId);
		var guild = this.InternalGetCachedGuild(guildId);

		if (channel == null
			|| this.Configuration.Cache.MessageCacheSize == 0
			|| this.MessageCache == null
			|| !this.MessageCache.TryGet(xm => xm.Id == messageId && xm.ChannelId == channelId, out var msg))
			msg = new()
			{
				Id = messageId,
				ChannelId = channelId,
				GuildId = guildId,
				Discord = this
			};

		if (this.Configuration.Cache.MessageCacheSize > 0)
			this.MessageCache?.Remove(xm => xm.Id == msg.Id && xm.ChannelId == channelId);

		var ea = new MessageDeleteEventArgs(this.ServiceProvider)
		{
			Channel = channel,
			Message = msg,
			Guild = guild
		};
		await this.RaiseEventAsync(this._messageDeleted, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the message bulk delete event.
	/// </summary>
	/// <param name="messageIds">The message ids.</param>
	/// <param name="channelId">The channel id.</param>
	/// <param name="guildId">The optional guild id.</param>
	internal async Task OnMessageBulkDeleteEventAsync(ulong[] messageIds, ulong channelId, ulong? guildId)
	{
		var channel = this.InternalGetCachedChannel(channelId) ?? this.InternalGetCachedThread(channelId);

		var msgs = new List<DiscordMessage>(messageIds.Length);
		foreach (var messageId in messageIds)
		{
			if (channel == null
				|| this.Configuration.Cache.MessageCacheSize == 0
				|| this.MessageCache == null
				|| !this.MessageCache.TryGet(xm => xm.Id == messageId && xm.ChannelId == channelId, out var msg))
				msg = new()
				{
					Id = messageId,
					ChannelId = channelId,
					GuildId = guildId,
					Discord = this
				};
			if (this.Configuration.Cache.MessageCacheSize > 0)
				this.MessageCache?.Remove(xm => xm.Id == msg.Id && xm.ChannelId == channelId);
			msgs.Add(msg);
		}

		var guild = this.InternalGetCachedGuild(guildId);

		var ea = new MessageBulkDeleteEventArgs(this.ServiceProvider)
		{
			Channel = channel,
			Messages = new ReadOnlyCollection<DiscordMessage>(msgs),
			Guild = guild
		};
		await this.RaiseEventAsync(this._messagesBulkDeleted, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the message poll vote add event.
	/// </summary>
	/// <param name="dat">The raw jobject.</param>
	internal async Task OnMessagePollVoteAddEventAsync(JObject dat)
	{
		var channelId = (ulong)dat["channel_id"]!;
		var messageId = (ulong)dat["message_id"]!;
		var guildId = (ulong?)dat["guild_id"];
		var userId = (ulong)dat["user_id"]!;
		var answerId = (int)dat["answer_id"]!;

		var channel = this.InternalGetCachedChannel(channelId) ?? this.InternalGetCachedThread(channelId);
		var guild = this.InternalGetCachedGuild(guildId);

		if (!this.UserCache.TryGetValue(userId, out var user))
			user = new()
			{
				Id = userId,
				Discord = this
			};

		if (channel == null
			|| this.Configuration.Cache.MessageCacheSize == 0
			|| this.MessageCache == null
			|| !this.MessageCache.TryGet(xm => xm.Id == messageId && xm.ChannelId == channelId, out var message))
			message = new()
			{
				Id = messageId,
				ChannelId = channelId,
				GuildId = guildId,
				Discord = this
			};

		var ea = new MessagePollVoteAddEventArgs(this.ServiceProvider)
		{
			Channel = channel,
			ChannelId = channelId,
			Message = message,
			MessageId = messageId,
			Guild = guild,
			GuildId = guildId,
			User = user,
			UserId = userId,
			AnswerId = answerId
		};
		await this.RaiseEventAsync(this._messagePollVoteAdded, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the message poll vote remove event.
	/// </summary>
	/// <param name="dat">The raw jobject.</param>
	internal async Task OnMessagePollVoteRemoveEventAsync(JObject dat)
	{
		var channelId = (ulong)dat["channel_id"]!;
		var messageId = (ulong)dat["message_id"]!;
		var guildId = (ulong?)dat["guild_id"];
		var userId = (ulong)dat["user_id"]!;
		var answerId = (int)dat["answer_id"]!;

		var channel = this.InternalGetCachedChannel(channelId) ?? this.InternalGetCachedThread(channelId);
		var guild = this.InternalGetCachedGuild(guildId);

		if (!this.UserCache.TryGetValue(userId, out var user))
			user = new()
			{
				Id = userId,
				Discord = this
			};

		if (channel == null
			|| this.Configuration.Cache.MessageCacheSize == 0
			|| this.MessageCache == null
			|| !this.MessageCache.TryGet(xm => xm.Id == messageId && xm.ChannelId == channelId, out var message))
			message = new()
			{
				Id = messageId,
				ChannelId = channelId,
				GuildId = guildId,
				Discord = this
			};

		var ea = new MessagePollVoteRemoveEventArgs(this.ServiceProvider)
		{
			Channel = channel,
			ChannelId = channelId,
			Message = message,
			MessageId = messageId,
			Guild = guild,
			GuildId = guildId,
			User = user,
			UserId = userId,
			AnswerId = answerId
		};
		await this.RaiseEventAsync(this._messagePollVoteRemoved, ea).ConfigureAwait(false);
	}

	#endregion

	// BUG: Possible ratelimit bug in big guilds like Belugang due to message fetching and message cache

	#region Message Reaction

	/// <summary>
	///     Handles the message reaction add event.
	/// </summary>
	/// <param name="userId">The user id.</param>
	/// <param name="messageId">The message id.</param>
	/// <param name="channelId">The channel id.</param>
	/// <param name="guildId">The optional guild id.</param>
	/// <param name="mbr">The transport member.</param>
	/// <param name="emoji">The emoji.</param>
	/// <param name="isBurst">Whether a burst reaction was added.</param>
	internal async Task OnMessageReactionAddAsync(ulong userId, ulong messageId, ulong channelId, ulong? guildId, TransportMember mbr, DiscordEmoji emoji, bool isBurst)
	{
		var channel = this.InternalGetCachedChannel(channelId) ?? this.InternalGetCachedThread(channelId) ?? new DiscordChannel
		{
			Type = ChannelType.Unknown,
			Id = channelId,
			GuildId = guildId,
			Discord = this
		};

		var guild = this.InternalGetCachedGuild(guildId);
		emoji.Discord = this;

		var usr = this.UpdateUser(new()
		{
			Id = userId,
			Discord = this
		}, guildId, guild, mbr);

		if (channel == null
			|| this.Configuration.Cache.MessageCacheSize == 0
			|| this.MessageCache == null
			|| !this.MessageCache.TryGet(xm => xm.Id == messageId && xm.ChannelId == channelId, out var msg))
			msg = new()
			{
				Id = messageId,
				ChannelId = channelId,
				GuildId = guildId,
				Discord = this,
				ReactionsInternal = []
			};

		var react = msg.ReactionsInternal.FirstOrDefault(xr => xr.Emoji == emoji);
		if (react == null)
			msg.ReactionsInternal.Add(react = new()
			{
				Count = 1,
				Emoji = emoji,
				IsMe = this.CurrentUser.Id == userId
			});
		else
		{
			react.Count++;
			react.IsMe |= this.CurrentUser.Id == userId;
		}

		var ea = new MessageReactionAddEventArgs(this.ServiceProvider)
		{
			Message = msg,
			User = usr,
			Guild = guild,
			Emoji = emoji,
			IsBurst = isBurst,
			Channel = channel,
			ChannelId = channelId
		};
		await this.InternalMessageReactionAdded.InvokeAsync(this, ea).ConfigureAwait(false);
		await this.RaiseEventAsync(this._messageReactionAdded, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the message reaction remove event.
	/// </summary>
	/// <param name="userId">The user id.</param>
	/// <param name="messageId">The message id.</param>
	/// <param name="channelId">The channel id.</param>
	/// <param name="guildId">The guild id.</param>
	/// <param name="emoji">The emoji.</param>
	/// <param name="isBurst">Whether a burst reaction was added.</param>
	internal async Task OnMessageReactionRemoveAsync(ulong userId, ulong messageId, ulong channelId, ulong? guildId, DiscordEmoji emoji, bool isBurst)
	{
		var channel = this.InternalGetCachedChannel(channelId) ?? this.InternalGetCachedThread(channelId) ?? new DiscordChannel
		{
			Type = ChannelType.Unknown,
			Id = channelId,
			GuildId = guildId,
			Discord = this
		};

		emoji.Discord = this;

		if (!this.UserCache.TryGetValue(userId, out var usr))
			usr = new()
			{
				Id = userId,
				Discord = this
			};

		if (channel?.Guild != null)
			usr = channel.Guild.Members.TryGetValue(userId, out var member)
				? member
				: new(usr)
				{
					Discord = this,
					GuildId = channel.GuildId.Value
				};

		if (channel == null
			|| this.Configuration.Cache.MessageCacheSize == 0
			|| this.MessageCache == null
			|| !this.MessageCache.TryGet(xm => xm.Id == messageId && xm.ChannelId == channelId, out var msg))
			msg = new()
			{
				Id = messageId,
				ChannelId = channelId,
				GuildId = guildId,
				Discord = this,
				ReactionsInternal = []
			};

		var react = msg.ReactionsInternal?.FirstOrDefault(xr => xr.Emoji == emoji);
		if (react != null)
		{
			react.Count--;
			react.IsMe &= this.CurrentUser.Id != userId;

			if (msg.ReactionsInternal != null && react.Count <= 0) // shit happens
				msg.ReactionsInternal.RemoveFirst(x => x.Emoji == emoji);
		}

		var guild = this.InternalGetCachedGuild(guildId);

		var ea = new MessageReactionRemoveEventArgs(this.ServiceProvider)
		{
			Message = msg,
			User = usr,
			Guild = guild,
			Emoji = emoji,
			IsBurst = isBurst,
			Channel = channel,
			ChannelId = channelId
		};
		await this.InternalMessageReactionRemoved.InvokeAsync(this, ea).ConfigureAwait(false);
		await this.RaiseEventAsync(this._messageReactionRemoved, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the message reaction remove event.
	///     Fired when all message reactions were removed.
	/// </summary>
	/// <param name="messageId">The message id.</param>
	/// <param name="channelId">The channel id.</param>
	/// <param name="guildId">The optional guild id.</param>
	internal async Task OnMessageReactionRemoveAllAsync(ulong messageId, ulong channelId, ulong? guildId)
	{
		var channel = this.InternalGetCachedChannel(channelId) ?? this.InternalGetCachedThread(channelId) ?? new DiscordChannel
		{
			Type = ChannelType.Unknown,
			Id = channelId,
			GuildId = guildId,
			Discord = this
		};

		if (channel == null
			|| this.Configuration.Cache.MessageCacheSize == 0
			|| this.MessageCache == null
			|| !this.MessageCache.TryGet(xm => xm.Id == messageId && xm.ChannelId == channelId, out var msg))
			msg = new()
			{
				Id = messageId,
				ChannelId = channelId,
				Discord = this
			};

		msg.ReactionsInternal?.Clear();

		var guild = this.InternalGetCachedGuild(guildId);

		var ea = new MessageReactionsClearEventArgs(this.ServiceProvider)
		{
			Message = msg
		};

		await this.InternalMessageReactionsCleared.InvokeAsync(this, ea).ConfigureAwait(false);
		await this.RaiseEventAsync(this._messageReactionsCleared, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the message reaction remove event.
	///     Fired when a emoji got removed.
	/// </summary>
	/// <param name="messageId">The message id.</param>
	/// <param name="channelId">The channel id.</param>
	/// <param name="guildId">The guild id.</param>
	/// <param name="partialEmoji">The raw discord emoji.</param>
	internal async Task OnMessageReactionRemoveEmojiAsync(ulong messageId, ulong channelId, ulong guildId, DiscordEmoji partialEmoji)
	{
		var guild = this.InternalGetCachedGuild(guildId);
		var channel = this.InternalGetCachedChannel(channelId) ?? this.InternalGetCachedThread(channelId);

		if (channel == null
			|| this.Configuration.Cache.MessageCacheSize == 0
			|| this.MessageCache == null
			|| !this.MessageCache.TryGet(xm => xm.Id == messageId && xm.ChannelId == channelId, out var msg))
			msg = new()
			{
				Id = messageId,
				ChannelId = channelId,
				GuildId = guildId,
				Discord = this
			};

		if (guild == null || !guild.EmojisInternal.TryGetValue(partialEmoji.Id, out var emoji))
		{
			emoji = partialEmoji;
			emoji.Discord = this;
		}

		msg.ReactionsInternal?.RemoveAll(r => r.Emoji.Equals(emoji));

		var ea = new MessageReactionRemoveEmojiEventArgs(this.ServiceProvider)
		{
			Channel = channel,
			Guild = guild,
			Message = msg,
			Emoji = emoji
		};

		await this.RaiseEventAsync(this._messageReactionRemovedEmoji, ea).ConfigureAwait(false);
	}

	#endregion

	#region Stage Instance

	/// <summary>
	///     Handles the stage instance create event.
	/// </summary>
	/// <param name="stage">The created stage instance.</param>
	internal async Task OnStageInstanceCreateEventAsync(DiscordStageInstance stage)
	{
		stage.Discord = this;

		var guild = this.InternalGetCachedGuild(stage.GuildId);
		if (guild is not null)
			guild.StageInstancesInternal[stage.Id] = stage;
		else
			this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received stage_instance_create for unknown guild {GuildId}; raising event with transient guild.", stage.GuildId);

		await this.RaiseEventAsync(this._stageInstanceCreated, new(this.ServiceProvider)
		{
			StageInstance = stage,
			Guild = guild ?? this.CreateTransientGuild(stage.GuildId)
		}).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the stage instance update event.
	/// </summary>
	/// <param name="stage">The updated stage instance.</param>
	internal async Task OnStageInstanceUpdateEventAsync(DiscordStageInstance stage)
	{
		stage.Discord = this;
		var guild = this.InternalGetCachedGuild(stage.GuildId);
		if (guild is not null)
			guild.StageInstancesInternal[stage.Id] = stage;
		else
			this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received stage_instance_update for unknown guild {GuildId}; raising event with transient guild.", stage.GuildId);

		await this.RaiseEventAsync(this._stageInstanceUpdated, new(this.ServiceProvider)
		{
			StageInstance = stage,
			Guild = guild ?? this.CreateTransientGuild(stage.GuildId)
		}).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the stage instance delete event.
	/// </summary>
	/// <param name="stage">The deleted stage instance.</param>
	internal async Task OnStageInstanceDeleteEventAsync(DiscordStageInstance stage)
	{
		stage.Discord = this;
		var guild = this.InternalGetCachedGuild(stage.GuildId);
		if (guild?.StageInstancesInternal.TryRemove(stage.Id, out var cachedStage) ?? false)
			stage = cachedStage;
		else if (guild is null)
			this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received stage_instance_delete for unknown guild {GuildId}; raising event with transient guild.", stage.GuildId);

		await this.RaiseEventAsync(this._stageInstanceDeleted, new(this.ServiceProvider)
		{
			StageInstance = stage,
			Guild = guild ?? this.CreateTransientGuild(stage.GuildId)
		}).ConfigureAwait(false);
	}

	#endregion

	#region Thread

	/// <summary>
	///     Handles the thread create event.
	/// </summary>
	/// <param name="thread">The created thread.</param>
	internal async Task OnThreadCreateEventAsync(DiscordThreadChannel thread)
	{
		thread.Discord = this;
		var guild = this.InternalGetCachedGuild(thread.GuildId);
		var parent = thread.ParentId.HasValue
			? this.InternalGetCachedChannel(thread.ParentId.Value)
			: null;
		guild?.ThreadsInternal.AddOrUpdate(thread.Id, thread, (oldThread, newThread) => newThread);

		await this.RaiseEventAsync(this._threadCreated, new(this.ServiceProvider)
		{
			Thread = thread,
			Guild = guild ?? new DiscordGuild
			{
				Id = thread.GuildId.GetValueOrDefault(),
				Discord = this
			},
			Parent = parent ?? new DiscordChannel
			{
				Id = thread.ParentId.GetValueOrDefault(),
				GuildId = thread.GuildId,
				Discord = this,
				Type = ChannelType.Unknown
			}
		}).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the thread update event.
	/// </summary>
	/// <param name="thread">The updated thread.</param>
	internal async Task OnThreadUpdateEventAsync(DiscordThreadChannel thread)
	{
		if (thread == null)
			return;

		thread.Discord = this;
		var guild = thread.Guild;

		var threadNew = this.InternalGetCachedThread(thread.Id);
		DiscordThreadChannel threadOld = null;
		ThreadUpdateEventArgs updateEvent;

		if (threadNew != null)
		{
			threadOld = new()
			{
				Discord = this,
				Type = threadNew.Type,
				ThreadMetadata = thread.ThreadMetadata,
				ThreadMembersInternal = threadNew.ThreadMembersInternal,
				ParentId = thread.ParentId,
				OwnerId = thread.OwnerId,
				Name = thread.Name,
				LastMessageId = threadNew.LastMessageId,
				MessageCount = thread.MessageCount,
				MemberCount = thread.MemberCount,
				GuildId = thread.GuildId,
				LastPinTimestampRaw = threadNew.LastPinTimestampRaw,
				PerUserRateLimit = threadNew.PerUserRateLimit,
				CurrentMember = threadNew.CurrentMember,
				TotalMessagesSent = threadNew.TotalMessagesSent
			};

			if (this.Guilds != null)
			{
				var parentChannel = thread.ParentId.HasValue ? this.InternalGetCachedChannel(thread.ParentId.Value) : null;
				if (parentChannel?.Type == ChannelType.Forum)
				{
					threadOld.AppliedTagIdsInternal = threadNew.AppliedTagIdsInternal;
					threadNew.AppliedTagIdsInternal = thread.AppliedTagIdsInternal;
				}
				else
				{
					threadOld.AppliedTagIdsInternal = null;
					threadNew.AppliedTagIdsInternal = null;
				}
			}
			else
			{
				threadOld.AppliedTagIdsInternal = threadNew.AppliedTagIdsInternal;
				threadNew.AppliedTagIdsInternal = thread.AppliedTagIdsInternal;
			}

			threadNew.ThreadMetadata = thread.ThreadMetadata;
			threadNew.ParentId = thread.ParentId;
			threadNew.OwnerId = thread.OwnerId;
			threadNew.Name = thread.Name;
			threadNew.LastMessageId = thread.LastMessageId.HasValue ? thread.LastMessageId : threadOld.LastMessageId;
			threadNew.MessageCount = thread.MessageCount;
			threadNew.MemberCount = thread.MemberCount;
			threadNew.GuildId = thread.GuildId;
			threadNew.Discord = this;
			threadNew.TotalMessagesSent = thread.TotalMessagesSent;

			updateEvent = new(this.ServiceProvider)
			{
				ThreadAfter = thread,
				ThreadBefore = threadOld,
				Guild = thread.Guild,
				Parent = thread.Parent
			};
		}
		else
		{
			updateEvent = new(this.ServiceProvider)
			{
				ThreadAfter = thread,
				Guild = thread.Guild,
				Parent = thread.Parent
			};
			guild.ThreadsInternal[thread.Id] = thread;
		}

		await this.RaiseEventAsync(this._threadUpdated, updateEvent).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the thread delete event.
	/// </summary>
	/// <param name="thread">The deleted thread.</param>
	internal async Task OnThreadDeleteEventAsync(DiscordThreadChannel thread)
	{
		if (thread == null)
			return;

		thread.Discord = this;

		var gld = thread.Guild;
		if (gld.ThreadsInternal.TryRemove(thread.Id, out var cachedThread))
			thread = cachedThread;

		await this.RaiseEventAsync(this._threadDeleted, new(this.ServiceProvider)
		{
			Thread = thread,
			Guild = thread.Guild,
			Parent = thread.Parent,
			Type = thread.Type
		}).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the thread list sync event.
	/// </summary>
	/// <param name="guild">The synced guild.</param>
	/// <param name="channelIds">The synced channel ids.</param>
	/// <param name="threads">The synced threads.</param>
	/// <param name="members">The synced thread members.</param>
	internal async Task OnThreadListSyncEventAsync(DiscordGuild guild, IReadOnlyList<ulong?> channelIds, IReadOnlyList<DiscordThreadChannel> threads, IReadOnlyList<DiscordThreadChannelMember> members)
	{
		guild.Discord = this;

		var channels = channelIds
			.Where(x => x.HasValue)
			.Select(x => guild.GetChannel(x!.Value))
			.Where(x => x is not null)
			.ToList();

		foreach (var chan in channels)
			chan.Discord = this;

		var syncedThreads = new List<DiscordThreadChannel>(threads.Count);
		foreach (var thread in threads)
		{
			thread.Discord = this;
			if (thread.GuildId is 0)
				thread.GuildId = guild.Id;

			syncedThreads.Add(guild.ThreadsInternal.AddOrUpdate(thread.Id, thread, (_, cachedThread) =>
			{
				cachedThread.Discord = this;
				cachedThread.Type = thread.Type;
				cachedThread.ThreadMetadata = thread.ThreadMetadata;
				cachedThread.ParentId = thread.ParentId;
				cachedThread.OwnerId = thread.OwnerId;
				cachedThread.Name = thread.Name;
				cachedThread.LastMessageId = thread.LastMessageId ?? cachedThread.LastMessageId;
				cachedThread.MessageCount = thread.MessageCount;
				cachedThread.MemberCount = thread.MemberCount;
				cachedThread.GuildId = thread.GuildId;
				cachedThread.LastPinTimestampRaw = thread.LastPinTimestampRaw ?? cachedThread.LastPinTimestampRaw;
				cachedThread.PerUserRateLimit = thread.PerUserRateLimit;
				cachedThread.TotalMessagesSent = thread.TotalMessagesSent;

				if (thread.AppliedTagIdsInternal is not null)
					cachedThread.AppliedTagIdsInternal = thread.AppliedTagIdsInternal;

				if (thread.ThreadMembersInternal is not null)
					cachedThread.ThreadMembersInternal = thread.ThreadMembersInternal;

				if (thread.CurrentMember is not null)
					cachedThread.CurrentMember = thread.CurrentMember;

				return cachedThread;
			}));
		}

		var syncedMembers = new List<DiscordThreadChannelMember>(members.Count);
		foreach (var member in members)
		{
			member.Discord = this;
			if (member.GuildId is 0)
				member.GuildId = guild.Id;

			syncedMembers.Add(member);

			if (!guild.ThreadsInternal.TryGetValue(member.Id, out var thread))
				continue;

			thread.CurrentMember = member;
		}

		await this.RaiseEventAsync(this._threadListSynced, new(this.ServiceProvider)
		{
			Guild = guild,
			Channels = channels.AsReadOnly(),
			Threads = syncedThreads.AsReadOnly(),
			Members = syncedMembers.AsReadOnly()
		}).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the thread member update event.
	/// </summary>
	/// <param name="member">The updated member.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	internal async Task OnThreadMemberUpdateEventAsync(DiscordThreadChannelMember member, CancellationToken cancellationToken = default)
	{
		member.Discord = this;
		var thread = this.InternalGetCachedThread(member.Id);
		if (thread == null)
		{
			var tempThread = await this.ApiClient.GetThreadAsync(member.Id, cancellationToken: cancellationToken).ConfigureAwait(false);
			if (!this.GuildsInternal.TryGetValue(member.GuildId, out var tmGuild))
			{
				this.Logger.LogWarning(LoggerEvents.WebSocketReceive, "Received thread_member_update for unknown guild {GuildId}, skipping.", member.GuildId);
				return;
			}

			thread = tmGuild.ThreadsInternal.AddOrUpdate(member.Id, tempThread, (old, newThread) => newThread);
		}

		thread.CurrentMember = member;
		thread.Guild.ThreadsInternal.AddOrUpdate(member.Id, thread, (oldThread, newThread) => newThread);

		await this.RaiseEventAsync(this._threadMemberUpdated, new(this.ServiceProvider)
		{
			ThreadMember = member,
			Thread = thread
		}).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the thread members update event.
	/// </summary>
	/// <param name="guild">The target guild.</param>
	/// <param name="threadId">The thread id of the target thread this update belongs to.</param>
	/// <param name="membersAdded">The added members.</param>
	/// <param name="membersRemoved">The ids of the removed members.</param>
	/// <param name="memberCount">The new member count.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	internal async Task OnThreadMembersUpdateEventAsync(DiscordGuild guild, ulong threadId, JArray membersAdded, JArray membersRemoved, int memberCount, CancellationToken cancellationToken = default)
	{
		var thread = this.InternalGetCachedThread(threadId);
		if (thread == null)
		{
			var tempThread = await this.ApiClient.GetThreadAsync(threadId, cancellationToken: cancellationToken).ConfigureAwait(false);
			thread = guild.ThreadsInternal.AddOrUpdate(threadId, tempThread, (old, newThread) => newThread);
		}

		thread.Discord = this;
		guild.Discord = this;
		List<DiscordThreadChannelMember> addedMembers = [];
		List<ulong> removedMemberIds = [];

		if (membersAdded != null)
			foreach (var xj in membersAdded)
			{
				var xtm = xj.ToDiscordObject<DiscordThreadChannelMember>();
				xtm.Discord = this;
				if (xtm.GuildId is 0)
					xtm.GuildId = guild.Id;
				if (xtm != null)
					addedMembers.Add(xtm);

				if (xtm.Id == this.CurrentUser.Id)
					thread.CurrentMember = xtm;
			}

		var removedMembers = new List<DiscordMember>();
		if (membersRemoved != null)
			foreach (var removedId in membersRemoved)
			{
				var removedMemberId = (ulong)removedId;
				removedMemberIds.Add(removedMemberId);

				removedMembers.Add(guild.MembersInternal.TryGetValue(removedMemberId, out var member)
					? member
					: new()
					{
						Id = removedMemberId,
						GuildId = guild.Id,
						Discord = this
					});
			}

		if (removedMemberIds.Contains(this.CurrentUser.Id)) //indicates the bot was removed from the thread
			thread.CurrentMember = null;

		thread.MemberCount = memberCount;

		var threadMembersUpdateArg = new ThreadMembersUpdateEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			Thread = thread,
			AddedMembers = addedMembers,
			RemovedMembers = removedMembers,
			MemberCount = memberCount
		};

		await this.RaiseEventAsync(this._threadMembersUpdated, threadMembersUpdateArg).ConfigureAwait(false);
	}

	#endregion

	#region Activities

	/// <summary>
	///     Dispatches the <see cref="EmbeddedActivityUpdated" /> event.
	/// </summary>
	/// <param name="trActivity">The transport activity.</param>
	/// <param name="guild">The guild.</param>
	/// <param name="channelId">The channel id.</param>
	/// <param name="jUsers">The users in the activity.</param>
	/// <param name="appId">The application id.</param>
	internal async Task OnEmbeddedActivityUpdateAsync(JObject trActivity, DiscordGuild guild, ulong channelId, JArray jUsers, ulong appId)
		=> await Task.Delay(20).ConfigureAwait(false);

	/*{
            try
            {
                var users = j_users?.ToObject<List<ulong>>();

                DiscordActivity old = null;
                var uid = $"{guild.Id}_{channel_id}_{app_id}";

                if (this._embeddedActivities.TryGetValue(uid, out var activity))
                {
                    old = new DiscordActivity(activity);
                    DiscordJson.PopulateObject(tr_activity, activity);
                }
                else
                {
                    activity = tr_activity.ToObject<DiscordActivity>();
                    this._embeddedActivities[uid] = activity;
                }

                var activity_users = new List<DiscordMember>();

                var channel = this.InternalGetCachedChannel(channel_id) ?? await this.ApiClient.GetChannelAsync(channel_id);

                if (users != null)
                {
                    foreach (var user in users)
                    {
                        var activity_user = guild._members.TryGetValue(user, out var member) ? member : new DiscordMember { Id = user, _guild_id = guild.Id, Discord = this };
                        activity_users.Add(activity_user);
                    }
                }
                else
                    activity_users = null;

                var ea = new EmbeddedActivityUpdateEventArgs(this.ServiceProvider)
                {
                    Guild = guild,
                    Users = activity_users,
                    Channel = channel

                };
                await this.RaiseEventAsync(this._embeddedActivityUpdated, ea).ConfigureAwait(false);
            } catch (Exception ex)
            {
                this.Logger.LogError(ex, ex.Message);
            }
        }*/

	#endregion

	#region User/Presence Update

	/// <summary>
	///     Handles the presence update event.
	/// </summary>
	/// <param name="rawPresence">The raw presence.</param>
	/// <param name="rawUser">The raw user.</param>
	internal async Task OnPresenceUpdateEventAsync(JObject rawPresence, JObject rawUser)
	{
		var uid = (ulong)rawUser["id"]!;
		var guildId = (ulong?)rawPresence["guild_id"];
		var guild = this.InternalGetCachedGuild(guildId);
		var hasListeners = this._presenceUpdated.HasHandlers;
		DiscordPresence? old = null;

		// Look up existing presence from centralized store.
		DiscordPresence? existingPresence = null;
		bool hasExisting;
		if (guildId.HasValue)
			hasExisting = this.TryGetPresence(uid, guildId.Value, out existingPresence);
		else
		{
			// No guild_id — pick any cached presence for this user.
			hasExisting = this.PresenceStore.TryGetValue(uid, out var inner)
				&& (existingPresence = inner.Values.FirstOrDefault()) is not null;
		}

		DiscordPresence presence;
		if (hasExisting)
		{
			presence = new(existingPresence!);

			// Only clone the "before" snapshot when someone is actually listening to the event.
			if (hasListeners)
				old = new(existingPresence!);

			DiscordJson.PopulateObject(rawPresence, presence);
		}
		else
		{
			presence = DiscordJson.DeserializeObject<DiscordPresence>(rawPresence.ToString(), this);
			this.PreparePresence(presence, guild);
		}

		if (guild is not null)
			presence.GuildId = guild.Id;

		// reuse arrays / avoid linq (this is a hot zone)
		presence.RawActivities = rawPresence["activities"]?.ToObject<List<TransportActivity>?>();
		if (presence.Activities == null || rawPresence["activities"] == null)
			presence.InternalActivities = [];
		else if (presence.RawActivities is not null)
		{
			if (presence.InternalActivities?.Count != presence.RawActivities.Count)
			{
				presence.InternalActivities = new(presence.RawActivities.Count);
				for (var i = 0; i < presence.RawActivities.Count; i++)
					presence.InternalActivities.Add(new(presence.RawActivities[i]));
			}
			else
			{
				for (var i = 0; i < presence.InternalActivities.Count; i++)
					presence.InternalActivities[i] = new(presence.RawActivities[i]);
			}

			if (presence.InternalActivities.Count > 0)
			{
				presence.RawActivity = presence.RawActivities[0];

				if (presence.Activity != null)
					presence.Activity.UpdateWith(presence.RawActivity);
				else
					presence.Activity = new(presence.RawActivity);
			}
			else
			{
				presence.RawActivity = null;
				presence.Activity = null;
			}
		}

		// Write to centralized presence store. Guild reference is only used for GuildId assignment.
		this.CachePresence(guild, presence);

		// Skip event args allocation + dispatch when nobody is listening.
		if (!hasListeners)
			return;

		var ea = new PresenceUpdateEventArgs(this.ServiceProvider)
		{
			Status = presence.Status,
			Activity = presence.Activity,
			Activities = presence.Activities,
			User = presence.User,
			PresenceBefore = old,
			PresenceAfter = presence
		};
		await this.RaiseEventAsync(this._presenceUpdated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the user settings update event.
	/// </summary>
	/// <param name="user">The transport user.</param>
	internal async Task OnUserSettingsUpdateEventAsync(TransportUser user)
	{
		var usr = new DiscordUser(user)
		{
			Discord = this
		};

		var ea = new UserSettingsUpdateEventArgs(this.ServiceProvider)
		{
			User = usr
		};
		await this.RaiseEventAsync(this._userSettingsUpdated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the user update event.
	/// </summary>
	/// <param name="user">The transport user.</param>
	internal async Task OnUserUpdateEventAsync(TransportUser user)
	{
		var usrOld = new DiscordUser
		{
			AvatarHash = this.CurrentUser.AvatarHash,
			Discord = this,
			Discriminator = this.CurrentUser.Discriminator,
			Email = this.CurrentUser.Email,
			Id = this.CurrentUser.Id,
			IsBot = this.CurrentUser.IsBot,
			IsSystem = this.CurrentUser.IsSystem,
			MfaEnabled = this.CurrentUser.MfaEnabled,
			Username = this.CurrentUser.Username,
			Verified = this.CurrentUser.Verified
		};

		this.CurrentUser.AvatarHash = user.AvatarHash;
		this.CurrentUser.Discriminator = user.Discriminator;
		this.CurrentUser.Email = user.Email;
		this.CurrentUser.Id = user.Id;
		this.CurrentUser.IsBot = user.IsBot;
		this.CurrentUser.IsSystem = user.IsSystem;
		this.CurrentUser.MfaEnabled = user.MfaEnabled;
		this.CurrentUser.Username = user.Username;
		this.CurrentUser.Verified = user.Verified;

		var ea = new UserUpdateEventArgs(this.ServiceProvider)
		{
			UserAfter = this.CurrentUser,
			UserBefore = usrOld
		};
		await this.RaiseEventAsync(this._userUpdated, ea).ConfigureAwait(false);
	}

	#endregion

	#region Voice

	/// <summary>
	///     Handles the voice state update event.
	/// </summary>
	/// <param name="raw">The raw voice state update object.</param>
	internal async Task OnVoiceStateUpdateEventAsync(JObject raw)
	{
		var gid = (ulong)raw["guild_id"];
		var uid = (ulong)raw["user_id"];
		var gld = this.InternalGetCachedGuild(gid);
		if (gld == null)
		{
			gld = new()
			{
				Id = gid,
				Discord = this
			};

			_ = this.GuildsInternal.TryAdd(gid, gld);
		}

		var vstateNew = DiscordJson.DeserializeObject<DiscordVoiceState>(raw.ToString(), this);
		vstateNew.Discord = this;

		gld.VoiceStatesInternal.TryRemove(uid, out var vstateOld);

		if (vstateNew.Channel != null)
			gld.VoiceStatesInternal[vstateNew.UserId] = vstateNew;

		if (gld.MembersInternal.TryGetValue(uid, out var mbr) && mbr is not null)
		{
			mbr.IsMuted = vstateNew.IsServerMuted;
			mbr.IsDeafened = vstateNew.IsServerDeafened;
		}
		else if (vstateNew.TransportMember?.User is not null)
		{
			var transportMbr = vstateNew.TransportMember;
			this.UpdateUser(new(transportMbr.User)
			{
				Discord = this
			}, gid, gld, transportMbr);
		}
		else
			this.Logger.LogDebug(LoggerEvents.WebSocketReceive, "Voice state update for user {UserId} in guild {GuildId} has no cached or transport member, skipping member cache update.", uid, gid);

		var ea = new VoiceStateUpdateEventArgs(this.ServiceProvider)
		{
			Guild = vstateNew.Guild,
			Channel = vstateNew.Channel,
			User = vstateNew.User,
			SessionId = vstateNew.SessionId,
			Before = vstateOld,
			After = vstateNew
		};
		await this.InternalVoiceStateUpdated.InvokeAsync(this, ea).ConfigureAwait(false);
		await this.RaiseEventAsync(this._voiceStateUpdated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the voice server update event.
	/// </summary>
	/// <param name="endpoint">The new endpoint.</param>
	/// <param name="token">The new token.</param>
	/// <param name="guild">The guild.</param>
	internal async Task OnVoiceServerUpdateEventAsync(string endpoint, string token, DiscordGuild guild)
	{
		var ea = new VoiceServerUpdateEventArgs(this.ServiceProvider)
		{
			Endpoint = endpoint,
			VoiceToken = token,
			Guild = guild
		};
		await this.InternalVoiceServerUpdated.InvokeAsync(this, ea).ConfigureAwait(false);
		await this.RaiseEventAsync(this._voiceServerUpdated, ea).ConfigureAwait(false);
	}

	internal async Task OnVoiceChannelEffectSendEventAsync(ulong gid, ulong cid, ulong uid, JObject rawObject)
	{
		var emoji = rawObject.TryGetValue("emoji", out var rawEmoji) ? rawEmoji.ToDiscordObject<DiscordEmoji>() : null;
		if (emoji is not null)
			emoji.Discord = this;
		AnimationType? animationType = rawObject.TryGetValue("animation_type", out var rawAnimationType) && Enum.TryParse<AnimationType>((string)rawAnimationType!, out var parsedType) ? parsedType : null;
		int? animationId = rawObject.TryGetValue("animation_id", out var rawAnimationId) ? Convert.ToInt32(rawAnimationId.ToString()) : null;
		ulong? soundId = rawObject.TryGetValue("sound_id", out var rawSoundId) ? Convert.ToUInt64(rawSoundId.ToString()) : null;
		double? soundVolume = rawObject.TryGetValue("sound_volume", out var rawSoundVolume) ? Convert.ToDouble(rawSoundVolume.ToString()) : null;

		VoiceChannelEffectSendEventArgs ea = new(this.ServiceProvider)
		{
			Channel = this.Guilds.TryGetValue(gid, out var cacheGuild)
				? cacheGuild.Channels.TryGetValue(cid, out var channel)
					? channel
					: new()
					{
						Id = cid,
						GuildId = gid,
						Discord = this
					}
				: new()
				{
					Id = cid,
					GuildId = gid,
					Discord = this
				},
			Guild = this.Guilds.TryGetValue(gid, out var guild)
				? guild
				: new()
				{
					Id = gid,
					Discord = this
				},
			User = this.UserCache.TryGetValue(uid, out var user)
				? user
				: new()
				{
					Id = uid,
					Discord = this
				},
			Emoji = emoji,
			AnimationType = animationType,
			AnimationId = animationId,
			SoundId = soundId,
			SoundVolume = soundVolume
		};

		await this.RaiseEventAsync(this._voiceChannelEffectSend, ea).ConfigureAwait(false);
	}

	#endregion

	#region Commands

	/// <summary>
	///     Handles the application command create event.
	/// </summary>
	/// <param name="cmd">The application command.</param>
	/// <param name="guildId">The optional guild id.</param>
	internal async Task OnApplicationCommandCreateAsync(DiscordApplicationCommand cmd, ulong? guildId)
	{
		cmd.Discord = this;

		var guild = this.InternalGetCachedGuild(guildId);

		if (guild == null && guildId.HasValue)
			guild = new()
			{
				Id = guildId.Value,
				Discord = this
			};

		var ea = new ApplicationCommandEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			Command = cmd
		};

		await this.RaiseEventAsync(this._applicationCommandCreated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the application command update event.
	/// </summary>
	/// <param name="cmd">The application command.</param>
	/// <param name="guildId">The optional guild id.</param>
	internal async Task OnApplicationCommandUpdateAsync(DiscordApplicationCommand cmd, ulong? guildId)
	{
		cmd.Discord = this;

		var guild = this.InternalGetCachedGuild(guildId);

		if (guild == null && guildId.HasValue)
			guild = new()
			{
				Id = guildId.Value,
				Discord = this
			};

		var ea = new ApplicationCommandEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			Command = cmd
		};

		await this.RaiseEventAsync(this._applicationCommandUpdated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the application command delete event.
	/// </summary>
	/// <param name="cmd">The application command.</param>
	/// <param name="guildId">The optional guild id.</param>
	internal async Task OnApplicationCommandDeleteAsync(DiscordApplicationCommand cmd, ulong? guildId)
	{
		cmd.Discord = this;

		var guild = this.InternalGetCachedGuild(guildId);

		if (guild == null && guildId.HasValue)
			guild = new()
			{
				Id = guildId.Value,
				Discord = this
			};

		var ea = new ApplicationCommandEventArgs(this.ServiceProvider)
		{
			Guild = guild,
			Command = cmd
		};

		await this.RaiseEventAsync(this._applicationCommandDeleted, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the guild application command counts update event.
	/// </summary>
	/// <param name="chatInputCommandCount">The <see cref="ApplicationCommandType.ChatInput" /> count.</param>
	/// <param name="userContextMenuCommandCount">The <see cref="ApplicationCommandType.User" /> count.</param>
	/// <param name="messageContextMenuCount">The <see cref="ApplicationCommandType.Message" /> count.</param>
	/// <param name="guildId">The guild id.</param>
	/// <returns>Count of application commands.</returns>
	internal async Task OnGuildApplicationCommandCountsUpdateAsync(int chatInputCommandCount, int userContextMenuCommandCount, int messageContextMenuCount, ulong guildId)
	{
		var guild = this.InternalGetCachedGuild(guildId) ?? new DiscordGuild
		{
			Id = guildId,
			Discord = this
		};
		var ea = new GuildApplicationCommandCountEventArgs(this.ServiceProvider)
		{
			SlashCommands = chatInputCommandCount,
			UserContextMenuCommands = userContextMenuCommandCount,
			MessageContextMenuCommands = messageContextMenuCount,
			Guild = guild
		};

		await this.RaiseEventAsync(this._guildApplicationCommandCountUpdated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the application command permissions update event.
	/// </summary>
	/// <param name="perms">The new permissions.</param>
	/// <param name="targetId">The command or application id whose permissions were updated.</param>
	/// <param name="guildId">The guild id.</param>
	/// <param name="applicationId">The application id.</param>
	internal async Task OnApplicationCommandPermissionsUpdateAsync(IEnumerable<DiscordApplicationCommandPermission> perms, ulong targetId, ulong guildId, ulong applicationId)
	{
		if (applicationId != this.CurrentApplication.Id)
			return;

		var guild = this.InternalGetCachedGuild(guildId);

		if (guild == null)
			guild = new()
			{
				Id = guildId,
				Discord = this
			};

		var ea = new ApplicationCommandPermissionsUpdateEventArgs(this.ServiceProvider)
		{
			Permissions = [.. perms],
			Id = targetId,
			ApplicationId = applicationId,
			Guild = guild
		};

		await this.RaiseEventAsync(this._applicationCommandPermissionsUpdated, ea).ConfigureAwait(false);
	}

	#endregion

	#region Interaction

	/// <summary>
	///     Handles the interaction create event.
	/// </summary>
	/// <param name="guildId">The guild id.</param>
	/// <param name="channelId">The channel id.</param>
	/// <param name="user">The transport user.</param>
	/// <param name="member">The transport member.</param>
	/// <param name="interaction">The interaction.</param>
	/// <param name="rawInteraction">Debug.</param>
	[SuppressMessage("Style", "IDE0060:Remove unused parameter", Justification = "<Pending>")]
	internal async Task OnInteractionCreateAsync(ulong? guildId, ulong channelId, TransportUser user, TransportMember member, DiscordInteraction interaction, string rawInteraction)
	{
		if (this.Configuration.EnableLibraryDeveloperMode)
		{
			//this.Logger.LogDebug("Interaction from {guild} on shard {shard}", guildId.HasValue ? guildId.Value : "dm", this.ShardId);
			//this.Logger.LogDebug("Interaction: {interaction}", rawInteraction);
		}

		var usr = new DiscordUser(user)
		{
			Discord = this
		};
		this.UserCache.AddOrUpdate(usr.Id, usr, (old, @new) => @new);

		interaction.ChannelId = channelId;
		interaction.GuildId = guildId;
		if (interaction.PartialGuild is not null)
			interaction.PartialGuild.Discord = this;
		interaction.Discord = this;
		interaction.Data.Discord = this;

		if (member is not null)
		{
			usr = new DiscordMember(member)
			{
				GuildId = guildId.Value,
				Discord = this
			};
			if (interaction.Guild is not null)
				this.UpdateUser(usr, guildId, interaction.Guild, member);
		}

		usr.Locale = interaction.Locale;
		interaction.User = usr;

		var resolved = interaction.Data.Resolved;
		if (resolved is not null)
		{
			if (resolved.Users is not null)
				foreach (var c in resolved.Users)
				{
					c.Value.Discord = this;
					this.UserCache.AddOrUpdate(c.Value.Id, c.Value, (old, @new) => @new);
				}

			if (resolved.Members is not null)
				foreach (var c in resolved.Members)
				{
					c.Value.Discord = this;
					c.Value.Id = c.Key;
					c.Value.GuildId = guildId.Value;
					c.Value.ManualUser = resolved.Users != null && resolved.Users.TryGetValue(c.Key, out var usrResolved)
						? usrResolved
						: new DiscordUser
						{
							Id = c.Key,
							Discord = this
						};
					c.Value.User.Discord = this;
					this.UserCache.AddOrUpdate(c.Value.User.Id, c.Value.User, (old, @new) => @new);
				}

			if (resolved.Channels is not null)
				foreach (var c in resolved.Channels)
				{
					c.Value.Discord = this;

					if (guildId.HasValue)
					{
						c.Value.GuildId = guildId.Value;
						try
						{
							if (this.Guilds.TryGetValue(guildId.Value, out var guild))
								if (guild.ChannelsInternal.TryGetValue(c.Key, out var channel) && channel.PermissionOverwritesInternal != null && channel.PermissionOverwritesInternal.Count != 0)
									c.Value.PermissionOverwritesInternal = channel.PermissionOverwritesInternal;
						}
						catch (Exception)
						{ }
					}
				}

			if (resolved.Roles is not null)
				foreach (var c in resolved.Roles)
				{
					c.Value.Discord = this;

					if (guildId.HasValue)
						c.Value.GuildId = guildId.Value;
				}

			if (resolved.Messages is not null)
				foreach (var m in resolved.Messages)
				{
					m.Value.Discord = this;

					if (guildId.HasValue)
						m.Value.GuildId = guildId.Value;
				}

			if (resolved.Attachments is not null)
				foreach (var a in resolved.Attachments)
					a.Value.Discord = this;
		}

		if (interaction.Type is InteractionType.Component or InteractionType.ModalSubmit)
		{
			if (interaction.Message is not null)
			{
				interaction.Message.Discord = this;
				interaction.Message.ChannelId = interaction.ChannelId;
			}

			var cea = new ComponentInteractionCreateEventArgs(this.ServiceProvider)
			{
				Message = interaction.Message,
				Interaction = interaction
			};

			await this.InternalComponentInteractionCreated.InvokeAsync(this, cea).ConfigureAwait(false);
			await this.RaiseEventAsync(this._componentInteractionCreated, cea).ConfigureAwait(false);
		}
		else
		{
			if (interaction.Data.Target.HasValue) // Context-Menu. //
			{
				var targetId = interaction.Data.Target.Value;
				DiscordUser targetUser = null;
				DiscordMember targetMember = null;
				DiscordMessage targetMessage = null;

				interaction.Data.Resolved.Messages?.TryGetValue(targetId, out targetMessage);
				interaction.Data.Resolved.Members?.TryGetValue(targetId, out targetMember);
				interaction.Data.Resolved.Users?.TryGetValue(targetId, out targetUser);

				var ea = new ContextMenuInteractionCreateEventArgs(this.ServiceProvider)
				{
					Interaction = interaction,
					TargetUser = targetMember ?? targetUser,
					TargetMessage = targetMessage,
					Type = interaction.Data.Type
				};
				await this.InternalContextMenuInteractionCreated.InvokeAsync(this, ea).ConfigureAwait(false);
				await this.RaiseEventAsync(this._contextMenuInteractionCreated, ea).ConfigureAwait(false);
			}
			else
			{
				var ea = new InteractionCreateEventArgs(this.ServiceProvider)
				{
					Interaction = interaction
				};

				await this.InternalInteractionCreated.InvokeAsync(this, ea).ConfigureAwait(false);
				await this.RaiseEventAsync(this._interactionCreated, ea).ConfigureAwait(false);
			}
		}
	}

	#endregion

	#region Misc

	/// <summary>
	///     Handles the entitlement create event.
	/// </summary>
	/// <param name="entitlement">The created entitlement</param>
	internal async Task OnEntitlementCreateAsync(DiscordEntitlement entitlement)
	{
		var ea = new EntitlementCreateEventArgs(this.ServiceProvider)
		{
			Entitlement = entitlement
		};
		await this.RaiseEventAsync(this._entitlementCreated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the entitlement update event.
	/// </summary>
	/// <param name="entitlement">The updated entitlement</param>
	internal async Task OnEntitlementUpdateAsync(DiscordEntitlement entitlement)
	{
		var ea = new EntitlementUpdateEventArgs(this.ServiceProvider)
		{
			Entitlement = entitlement
		};
		await this.RaiseEventAsync(this._entitlementUpdated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the entitlement delete event.
	/// </summary>
	/// <param name="entitlement">The deleted entitlement</param>
	internal async Task OnEntitlementDeleteAsync(DiscordEntitlement entitlement)
	{
		var ea = new EntitlementDeleteEventArgs(this.ServiceProvider)
		{
			Entitlement = entitlement
		};
		await this.RaiseEventAsync(this._entitlementDeleted, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the subscription create event.
	/// </summary>
	/// <param name="subscription">The created subscription</param>
	internal async Task OnSubscriptionCreateAsync(DiscordSubscription subscription)
	{
		var ea = new SubscriptionCreateEventArgs(this.ServiceProvider)
		{
			Subscription = subscription
		};
		await this.RaiseEventAsync(this._subscriptionCreated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the subscription update event.
	/// </summary>
	/// <param name="subscription">The updated subscription</param>
	internal async Task OnSubscriptionUpdateAsync(DiscordSubscription subscription)
	{
		var ea = new SubscriptionUpdateEventArgs(this.ServiceProvider)
		{
			Subscription = subscription
		};
		await this.RaiseEventAsync(this._subscriptionUpdated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the typing start event.
	/// </summary>
	/// <param name="userId">The user id.</param>
	/// <param name="channelId">The channel id.</param>
	/// <param name="channel">The channel.</param>
	/// <param name="guildId">The optional guild id.</param>
	/// <param name="started">The time when the user started typing.</param>
	/// <param name="mbr">The transport member.</param>
	internal async Task OnTypingStartEventAsync(ulong userId, ulong channelId, DiscordChannel channel, ulong? guildId, DateTimeOffset started, TransportMember mbr)
	{
		if (channel == null)
			channel = new()
			{
				Discord = this,
				Id = channelId,
				GuildId = guildId ?? default
			};

		var guild = this.InternalGetCachedGuild(guildId);
		var usr = this.UpdateUser(new()
		{
			Id = userId,
			Discord = this
		}, guildId, guild, mbr);
		var ea = new TypingStartEventArgs(this.ServiceProvider)
		{
			Channel = channel,
			User = usr,
			Guild = guild,
			StartedAt = started
		};
		await this.InternalTypingStarted.InvokeAsync(this, ea).ConfigureAwait(false);
		await this.RaiseEventAsync(this._typingStarted, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles the webhooks update.
	/// </summary>
	/// <param name="channelId">The channel id.</param>
	/// <param name="guildId">The guild id.</param>
	internal async Task OnWebhooksUpdateAsync(ulong channelId, ulong guildId)
	{
		var guild = this.InternalGetCachedGuild(guildId) ?? new DiscordGuild
		{
			Id = guildId,
			Discord = this
		};
		var channel = guild.GetChannel(channelId) ?? this.InternalGetCachedThread(channelId) ?? new DiscordChannel
		{
			Id = channelId,
			GuildId = guildId,
			Discord = this,
			Type = ChannelType.Unknown
		};

		var ea = new WebhooksUpdateEventArgs(this.ServiceProvider)
		{
			Channel = channel,
			Guild = guild
		};
		await this.RaiseEventAsync(this._webhooksUpdated, ea).ConfigureAwait(false);
	}

	/// <summary>
	///     Handles all unknown events.
	/// </summary>
	/// <param name="payload">The payload.</param>
	internal async Task OnUnknownEventAsync(GatewayPayload payload)
	{
		var ea = new UnknownEventArgs(this.ServiceProvider)
		{
			EventName = payload.EventName,
			Json = (payload.Data as JObject)?.ToString()
		};
		await this.RaiseEventAsync(this._unknownEvent, ea).ConfigureAwait(false);
	}

	#endregion

	#endregion
}
