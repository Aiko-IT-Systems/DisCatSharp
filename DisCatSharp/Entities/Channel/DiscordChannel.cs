using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DisCatSharp.Enums;
using DisCatSharp.Exceptions;
using DisCatSharp.Net.Abstractions;
using DisCatSharp.Net.Models;

using Newtonsoft.Json;

namespace DisCatSharp.Entities;

/// <summary>
///     Represents a discord channel.
/// </summary>
public class DiscordChannel : SnowflakeObject, IEquatable<DiscordChannel>
{
	/// <summary>Stores the application associated with the channel.</summary>
	private ulong? _applicationId;

	/// <summary>Whether an application ID was supplied by the payload, including an explicit null.</summary>
	[JsonIgnore]
	internal bool HasApplicationId { get; private set; }

	[JsonIgnore]
	private readonly Lazy<IReadOnlyList<DiscordOverwrite>> _permissionOverwritesLazy;

	[JsonProperty("permission_overwrites", NullValueHandling = NullValueHandling.Ignore)]
	internal List<DiscordOverwrite> PermissionOverwritesInternal = [];

	/// <summary>
	///     Initializes a new instance of the <see cref="DiscordChannel" /> class.
	/// </summary>
	internal DiscordChannel()
		: base(["hashes", "guild_hashes", "owner_id", "thread_metadata", "message_count", "member_count", "total_message_sent", "member", "voice_background_display", "voice_hangout"])
	{
		this._permissionOverwritesLazy = new(() => new ReadOnlyCollection<DiscordOverwrite>(this.PermissionOverwritesInternal));
	}

	/// <summary>
	///     Initializes a new instance of the <see cref="DiscordChannel" /> class.
	/// </summary>
	internal DiscordChannel(List<string>? ignored = null)
		: base(ignored)
	{
		this._permissionOverwritesLazy = new(() => new ReadOnlyCollection<DiscordOverwrite>(this.PermissionOverwritesInternal));
	}

	/// <summary>
	///     Gets ID of the guild to which this channel belongs.
	/// </summary>
	[JsonProperty("guild_id", NullValueHandling = NullValueHandling.Ignore)]
	public ulong? GuildId { get; internal set; }

	/// <summary>
	///     Gets the version number for this channel.
	/// </summary>
	[JsonProperty("version", NullValueHandling = NullValueHandling.Ignore)]
	public ulong Version { get; internal set; }

	/// <summary>
	///     Gets ID of the category that contains this channel.
	/// </summary>
	[JsonProperty("parent_id", NullValueHandling = NullValueHandling.Include)]
	public ulong? ParentId { get; internal set; }

	/// <summary>
	///     Gets the category that contains this channel.
	/// </summary>
	[JsonIgnore]
	public DiscordChannel? Parent
		=> this.ParentId.HasValue && this.Guild != null ? this.Guild.GetChannel(this.ParentId.Value) : null;

	/// <summary>
	///     Gets the name of this channel.
	/// </summary>
	[JsonProperty("name", NullValueHandling = NullValueHandling.Ignore)]
	public string Name { get; internal set; }

	/// <summary>
	///     Gets the type of this channel.
	/// </summary>
	[JsonProperty("type", NullValueHandling = NullValueHandling.Ignore)]
	public ChannelType Type { get; internal set; }

	/// <summary>
	///     Gets the template for new posts in this channel.
	///     Applicable if forum channel.
	/// </summary>
	[JsonProperty("template", NullValueHandling = NullValueHandling.Ignore)]
	public string Template { get; internal set; }

	/// <summary>
	///     Gets the position of this channel.
	/// </summary>
	[JsonProperty("position", NullValueHandling = NullValueHandling.Ignore)]
	public int Position { get; internal set; }

	/// <summary>
	///     Gets the flags of this channel.
	/// </summary>
	[JsonProperty("flags", NullValueHandling = NullValueHandling.Ignore)]
	public ChannelFlags Flags { get; internal set; }

	/// <summary>
	///     Gets the bot's computed permissions for an interaction-resolved channel, before implicit permission masking.
	/// </summary>
	[JsonProperty("app_permissions", NullValueHandling = NullValueHandling.Ignore)]
	public Permissions? AppPermissions { get; internal set; }

	/// <summary>
	///     Gets the icon emoji for this channel.
	///     Only visible and configurable on mobile with the new layout.
	/// </summary>
	[JsonProperty("icon_emoji", NullValueHandling = NullValueHandling.Ignore)]
	public DiscordEmoji? IconEmoji { get; internal set; }

	/// <summary>
	///     Gets the theme color for this channel.
	///     Only visible and configurable on mobile with the new layout.
	/// </summary>
	[JsonProperty("theme_color", NullValueHandling = NullValueHandling.Ignore)]
	internal int? ThemeColorInt { get; set; }

	[JsonIgnore]
	public DiscordColor? ThemeColor
		=> this.ThemeColorInt.HasValue ? new DiscordColor(this.ThemeColorInt.Value) : null;

	/// <summary>
	///     Gets whether this channel is a DM channel.
	/// </summary>
	[JsonIgnore]
	public bool IsPrivate
		=> this.Type is ChannelType.Private or ChannelType.Group;

	/// <summary>
	///     Gets whether this channel is a channel category.
	/// </summary>
	[JsonIgnore]
	public bool IsCategory
		=> this.Type == ChannelType.Category;

	/// <summary>
	///     Gets whether this channel is a stage channel.
	/// </summary>
	[JsonIgnore]
	public bool IsStage
		=> this.Type == ChannelType.Stage;

	/// <summary>
	///     Gets the guild to which this channel belongs.
	/// </summary>
	[JsonIgnore]
	public DiscordGuild? Guild
		=> this.GuildId.HasValue ? this.Discord is DiscordClient client && client.GuildsInternal.TryGetValue(this.GuildId.Value, out var guild) ? guild : this.Discord.Guilds.TryGetValue(this.GuildId.Value, out guild) ? guild : null : null;

	/// <summary>
	///     Gets a collection of permission overwrites for this channel.
	/// </summary>
	[JsonIgnore]
	public IReadOnlyList<DiscordOverwrite> PermissionOverwrites
		=> this._permissionOverwritesLazy.Value;

	/// <summary>
	///     Gets the channel's topic. This is applicable to text channels only.
	/// </summary>
	[JsonProperty("topic", NullValueHandling = NullValueHandling.Ignore)]
	public string Topic { get; internal set; }

	/// <summary>
	///     Gets the ID of the last message sent in this channel. This is applicable to text channels only.
	/// </summary>
	[JsonProperty("last_message_id", NullValueHandling = NullValueHandling.Ignore)]
	public ulong? LastMessageId { get; internal set; }

	/// <summary>
	///     Gets this channel's bitrate. This is applicable to voice channels only.
	/// </summary>
	[JsonProperty("bitrate", NullValueHandling = NullValueHandling.Ignore)]
	public int? Bitrate { get; internal set; }

	/// <summary>
	///     Gets this channel's user limit. This is applicable to voice channels only.
	/// </summary>
	[JsonProperty("user_limit", NullValueHandling = NullValueHandling.Ignore)]
	public int? UserLimit { get; internal set; }

	/// <summary>
	///     <para>Gets the slow mode delay configured for this channel.</para>
	///     <para>
	///         All bots, as well as users with <see cref="Permissions.ManageChannels" /> or
	///         <see cref="Permissions.ManageMessages" /> permissions in the channel are exempt from slow mode.
	///     </para>
	/// </summary>
	[JsonProperty("rate_limit_per_user", NullValueHandling = NullValueHandling.Ignore)]
	public int? PerUserRateLimit { get; internal set; }

	/// <summary>
	///     <para>Gets the slow mode delay configured for this channel for post creations.</para>
	///     <para>
	///         All bots, as well as users with <see cref="Permissions.ManageChannels" /> or
	///         <see cref="Permissions.ManageMessages" /> permissions in the channel are exempt from slow mode.
	///     </para>
	/// </summary>
	[JsonProperty("default_thread_rate_limit_per_user", NullValueHandling = NullValueHandling.Ignore)]
	public int? PostCreateUserRateLimit { get; internal set; }

	/// <summary>
	///     Gets this channel's video quality mode. This is applicable to voice channels only.
	/// </summary>
	[JsonProperty("video_quality_mode", NullValueHandling = NullValueHandling.Ignore)]
	public VideoQualityMode? QualityMode { get; internal set; }

	/// <summary>
	///     List of available tags for forum posts.
	/// </summary>
	[JsonIgnore]
	public IReadOnlyList<ForumPostTag> AvailableTags => this.InternalAvailableTags;

	/// <summary>
	///     List of available tags for forum posts.
	/// </summary>
	[JsonProperty("available_tags", NullValueHandling = NullValueHandling.Ignore)]
	internal List<ForumPostTag> InternalAvailableTags { get; set; } = [];

	/// <summary>
	///     List of available tags for forum posts.
	/// </summary>
	[JsonProperty("default_reaction_emoji", NullValueHandling = NullValueHandling.Ignore)]
	public ForumReactionEmoji DefaultReactionEmoji { get; internal set; }

	[JsonProperty("default_sort_order", NullValueHandling = NullValueHandling.Include)]
	public ForumPostSortOrder? DefaultSortOrder { get; internal set; }

	/// <summary>
	///     Gets the default forum layout for this channel
	/// </summary>
	[JsonProperty("default_forum_layout", NullValueHandling = NullValueHandling.Ignore)]
	public ForumLayout? DefaultForumLayout { get; internal set; }

	/// <summary>
	///     Gets the tag matching mode for this forum channel.
	/// </summary>
	[JsonProperty("default_tag_setting", NullValueHandling = NullValueHandling.Ignore)]
	public TagMatching? DefaultTagSetting { get; internal set; }

	/// <summary>
	///     Gets when the last pinned message was pinned.
	/// </summary>
	[JsonIgnore]
	public DateTimeOffset? LastPinTimestamp
		=> !string.IsNullOrWhiteSpace(this.LastPinTimestampRaw) && DateTimeOffset.TryParse(this.LastPinTimestampRaw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto) ? dto : null;

	/// <summary>
	///     Gets when the last pinned message was pinned as raw string.
	/// </summary>
	[JsonProperty("last_pin_timestamp", NullValueHandling = NullValueHandling.Ignore)]
	internal string LastPinTimestampRaw { get; set; }

	/// <summary>
	///     Gets this channel's default duration for newly created threads, in minutes, to automatically archive the thread
	///     after recent activity.
	/// </summary>
	[JsonProperty("default_auto_archive_duration", NullValueHandling = NullValueHandling.Ignore)]
	public ThreadAutoArchiveDuration? DefaultAutoArchiveDuration { get; internal set; }

	/// <summary>
	///     Gets this channel's mention string.
	/// </summary>
	[JsonIgnore]
	public string Mention
		=> this.Mention();

	/// <summary>
	///     Gets this channel's children. This applies only to channel categories.
	/// </summary>
	[JsonIgnore]
	public IReadOnlyList<DiscordChannel> Children =>
		!this.IsCategory
			? throw new ArgumentException("Only channel categories contain children.")
			: this.Guild.ChannelsInternal.Values.Where(e => e.ParentId == this.Id).ToList();

	/// <summary>
	///     Gets the list of members currently in the channel (if voice channel), or members who can see the channel
	///     (otherwise).
	/// </summary>
	[JsonIgnore]
	public virtual IReadOnlyList<DiscordMember> Users =>
		this.Guild == null
			? throw new InvalidOperationException("Cannot query users outside of guild channels.")
			: this.IsVoiceJoinable()
				? this.Guild.Members.Values.Where(x => x.VoiceState?.ChannelId == this.Id).ToList()
				: [.. this.Guild.Members.Values.Where(x => (this.PermissionsFor(x) & Permissions.AccessChannels) == Permissions.AccessChannels)];

	/// <summary>
	///     Gets whether this channel is an NSFW channel.
	/// </summary>
	[JsonProperty("nsfw")]
	public bool IsNsfw { get; internal set; }

	/// <summary>
	///     Gets the id of the application powering this channel or the creator application if it's a GDM.
	/// </summary>
	[JsonProperty("application_id", NullValueHandling = NullValueHandling.Include)]
	public ulong? ApplicationId
	{
		get => this._applicationId;
		internal set
		{
			this._applicationId = value;
			this.HasApplicationId = true;
		}
	}

	/// <summary>Preserves the distinction between an omitted application ID and an explicit null.</summary>
	internal bool ShouldSerializeApplicationId() => this.HasApplicationId;

	/// <summary>
	///     Gets this channel's region id (if voice channel).
	/// </summary>
	[JsonProperty("rtc_region", NullValueHandling = NullValueHandling.Ignore)]
	internal string RtcRegionId { get; set; }

	/// <summary>
	///     Gets this channel's region override (if voice channel).
	/// </summary>
	[JsonIgnore]
	public DiscordVoiceRegion RtcRegion
		=> this.RtcRegionId != null ? this.Discord.VoiceRegions[this.RtcRegionId] : null;

	/// <summary>
	///     Only sent on the resolved channels of interaction responses for application commands.
	///     Gets the permissions of the user in this channel who invoked the command.
	/// </summary>
	[JsonProperty("permissions", NullValueHandling = NullValueHandling.Ignore)]
	public Permissions? UserPermissions { get; internal set; }

	/// <summary>
	/// Gets the voice channel status.
	/// </summary>
	[JsonProperty("status", NullValueHandling = NullValueHandling.Include)]
	public string? Status { get; internal set; }

	/// <summary>
	///    Gets the voice channel start time.
	/// </summary>
	[JsonIgnore]
	public DateTimeOffset? VoiceStartTime { get; internal set; }

	/// <summary>
	///     Checks whether this <see cref="DiscordChannel" /> is equal to another <see cref="DiscordChannel" />.
	/// </summary>
	/// <param name="e"><see cref="DiscordChannel" /> to compare to.</param>
	/// <returns>Whether the <see cref="DiscordChannel" /> is equal to this <see cref="DiscordChannel" />.</returns>
	public bool Equals(DiscordChannel e)
		=> e is not null && (ReferenceEquals(this, e) || this.Id == e.Id);

	/// <summary>
	///     Gets the maximum available position to move the channel to.
	///     This can contain outdated information.
	/// </summary>
	public int GetMaxPosition()
	{
		var channels = this.Guild.Channels.Values;
		return this.ParentId != null
			? this.Type == ChannelType.Text || this.Type == ChannelType.News
				? channels.Where(xc => xc.ParentId == this.ParentId && (xc.Type == ChannelType.Text || xc.Type == ChannelType.News)).OrderBy(xc => xc.Position).Last().Position
				: this.Type == ChannelType.Voice || this.Type == ChannelType.Stage
					? channels.Where(xc => xc.ParentId == this.ParentId && (xc.Type == ChannelType.Voice || xc.Type == ChannelType.Stage)).OrderBy(xc => xc.Position).Last().Position
					: channels.Where(xc => xc.ParentId == this.ParentId && xc.Type == this.Type).OrderBy(xc => xc.Position).Last().Position
			: channels.Where(xc => xc.ParentId == null && xc.Type == this.Type).OrderBy(xc => xc.Position).Last().Position;
	}

	/// <summary>
	///     Gets the minimum available position to move the channel to.
	/// </summary>
	public int GetMinPosition()
	{
		var channels = this.Guild.Channels.Values;
		return this.ParentId != null
			? this.Type == ChannelType.Text || this.Type == ChannelType.News
				? channels.Where(xc => xc.ParentId == this.ParentId && (xc.Type == ChannelType.Text || xc.Type == ChannelType.News)).OrderBy(xc => xc.Position).First().Position
				: this.Type == ChannelType.Voice || this.Type == ChannelType.Stage
					? channels.Where(xc => xc.ParentId == this.ParentId && (xc.Type == ChannelType.Voice || xc.Type == ChannelType.Stage)).OrderBy(xc => xc.Position).First().Position
					: channels.Where(xc => xc.ParentId == this.ParentId && xc.Type == this.Type).OrderBy(xc => xc.Position).First().Position
			: channels.Where(xc => xc.ParentId == null && xc.Type == this.Type).OrderBy(xc => xc.Position).First().Position;
	}

	/// <summary>
	///     Checks whether this <see cref="DiscordChannel" /> is equal to another object.
	/// </summary>
	/// <param name="obj">Object to compare to.</param>
	/// <returns>Whether the object is equal to this <see cref="DiscordChannel" />.</returns>
	public override bool Equals(object obj)
		=> obj is DiscordChannel x && this.Equals(x);

	/// <summary>
	///     Gets the hash code for this <see cref="DiscordChannel" />.
	/// </summary>
	/// <returns>The hash code for this <see cref="DiscordChannel" />.</returns>
	public override int GetHashCode()
		=> this.Id.GetHashCode();

	/// <summary>
	///     Gets whether the two <see cref="DiscordChannel" /> objects are equal.
	/// </summary>
	/// <param name="e1">First channel to compare.</param>
	/// <param name="e2">Second channel to compare.</param>
	/// <returns>Whether the two channels are equal.</returns>
	public static bool operator ==(DiscordChannel e1, DiscordChannel e2)
	{
		var o1 = e1 as object;
		var o2 = e2 as object;

		return (o1 != null || o2 == null) && (o1 == null || o2 != null) && ((o1 == null && o2 == null) || e1.Id == e2.Id);
	}

	/// <summary>
	///     Gets whether the two <see cref="DiscordChannel" /> objects are not equal.
	/// </summary>
	/// <param name="e1">First channel to compare.</param>
	/// <param name="e2">Second channel to compare.</param>
	/// <returns>Whether the two channels are not equal.</returns>
	public static bool operator !=(DiscordChannel e1, DiscordChannel e2)
		=> !(e1 == e2);

	#region Methods

	/// <summary>
	///     Sends a message to this channel.
	/// </summary>
	/// <param name="content">Content of the message to send.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <returns>The sent message.</returns>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.SendMessages" /> permission if TTS is true and <see cref="Permissions.SendTtsMessages" /> if
	///     TTS is true.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task<DiscordMessage> SendMessageAsync(string content, CancellationToken cancellationToken = default) =>
		!this.IsWritable()
			? throw new ArgumentException("Cannot send a text message to a non-text channel.")
			: this.Discord.ApiClient.CreateMessageAsync(this.Id, content, null, null, null, false, false, cancellationToken: cancellationToken);

	/// <summary>
	///     Sends a message to this channel.
	/// </summary>
	/// <param name="embed">Embed to attach to the message.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <returns>The sent message.</returns>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.SendMessages" /> permission and <see cref="Permissions.SendTtsMessages" /> if TTS is true.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task<DiscordMessage> SendMessageAsync(DiscordEmbed embed, CancellationToken cancellationToken = default) =>
		!this.IsWritable()
			? throw new ArgumentException("Cannot send a text message to a non-text channel.")
			: this.Discord.ApiClient.CreateMessageAsync(this.Id, null, embed != null
				? new[] { embed }
				: null, null, null, false, false, cancellationToken: cancellationToken);

	/// <summary>
	///     Sends a message to this channel.
	/// </summary>
	/// <param name="embed">Embed to attach to the message.</param>
	/// <param name="content">Content of the message to send.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <returns>The sent message.</returns>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.SendMessages" /> permission if TTS is true and <see cref="Permissions.SendTtsMessages" /> if
	///     TTS is true.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public
		Task<DiscordMessage> SendMessageAsync(string content, DiscordEmbed embed, CancellationToken cancellationToken = default) =>
		!this.IsWritable()
			? throw new ArgumentException("Cannot send a text message to a non-text channel.")
			: this.Discord.ApiClient.CreateMessageAsync(this.Id, content, embed != null
				? new[] { embed }
				: null, null, null, false, false, cancellationToken: cancellationToken);

	/// <summary>
	///     Sends a message to this channel.
	/// </summary>
	/// <param name="builder">The builder with all the items to send.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <returns>The sent message.</returns>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.SendMessages" /> permission TTS is true and <see cref="Permissions.SendTtsMessages" /> if
	///     TTS is true.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public
		Task<DiscordMessage> SendMessageAsync(DiscordMessageBuilder builder, CancellationToken cancellationToken = default)
		=> this.Discord.ApiClient.CreateMessageAsync(this.Id, builder, cancellationToken: cancellationToken);

	/// <summary>
	///     Sends a message to this channel.
	/// </summary>
	/// <param name="action">The builder with all the items to send.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <returns>The sent message.</returns>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.SendMessages" /> permission TTS is true and <see cref="Permissions.SendTtsMessages" /> if
	///     TTS is true.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task<DiscordMessage> SendMessageAsync(Action<DiscordMessageBuilder> action, CancellationToken cancellationToken = default)
	{
		var builder = new DiscordMessageBuilder();
		action(builder);

		return !this.IsWritable()
			? throw new ArgumentException("Cannot send a text message to a non-text channel.")
			: this.Discord.ApiClient.CreateMessageAsync(this.Id, builder, cancellationToken: cancellationToken);
	}

	/// <summary>
	///     Sends a soundboard sound to a voice channel the user is connected to.
	/// </summary>
	/// <param name="soundId">The ID of the soundboard sound to play.</param>
	/// <param name="sourceGuildId">
	///     The ID of the guild the soundboard sound is from, required to play sounds from different
	///     servers. Optional.
	/// </param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the <see cref="Permissions.Speak" />, <see cref="Permissions.UseSoundboard" />
	///     ,
	///     or <see cref="Permissions.UseExternalSounds" /> permissions, or if the user's voice state is invalid.
	/// </exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task SendSoundboardSoundAsync(ulong soundId, ulong? sourceGuildId = null)
		=> this.Type is not ChannelType.Voice and ChannelType.Stage
			? throw new ArgumentException("Cannot send a soundboard sound to a non-voice channel.")
			: this.Discord.ApiClient.SendSoundboardSoundAsync(this.Id, soundId, sourceGuildId);

	/// <summary>
	///     Deletes a guild channel
	/// </summary>
	/// <param name="reason">Reason for audit logs.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageChannels" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task DeleteAsync(string reason = null, CancellationToken cancellationToken = default)
		=> this.Discord.ApiClient.DeleteChannelAsync(this.Id, reason, cancellationToken: cancellationToken);

	/// <summary>
	///     Clones this channel. This operation will create a channel with identical settings to this one. Note that this will
	///     not copy messages or tags.
	/// </summary>
	/// <param name="reason">Reason for audit logs.</param>
	/// <returns>Newly-created channel.</returns>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageChannels" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public async Task<DiscordChannel> CloneAsync(string reason = null)
	{
		if (this.Guild == null)
			throw new InvalidOperationException("Non-guild channels cannot be cloned.");

		var ovrs = new List<DiscordOverwriteBuilder>();
		foreach (var ovr in this.PermissionOverwritesInternal)
			ovrs.Add(new(ovr));

		var bitrate = this.Bitrate;
		var userLimit = this.UserLimit;
		Optional<int?> perUserRateLimit = this.PerUserRateLimit;

		if (!this.IsVoiceJoinable())
		{
			bitrate = null;
			userLimit = null;
		}

		if (this.Type == ChannelType.Stage)
			userLimit = null;
		if (!this.IsWritable())
			perUserRateLimit = Optional.None;

		if (this.Type == ChannelType.Application)
			return await this.Guild.CreateApplicationChannelAsync(this.Name, this.ApplicationId ?? throw new InvalidOperationException("Cannot clone an application channel without its application ID."), this.Parent, this.Topic, ovrs, this.IsNsfw, perUserRateLimit, this.DefaultAutoArchiveDuration ?? ThreadAutoArchiveDuration.OneDay, this.Flags, reason).ConfigureAwait(false);

		return await this.Guild.CreateChannelAsync(this.Name, this.Type, this.Parent, this.Topic, bitrate, userLimit, ovrs, this.IsNsfw, perUserRateLimit, this.QualityMode, this.DefaultAutoArchiveDuration, this.Flags, reason).ConfigureAwait(false);
	}

	/// <summary>
	///     Gets a specific message.
	/// </summary>
	/// <param name="id">The id of the message</param>
	/// <param name="fetch">Whether to bypass the cache. Defaults to false.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ReadMessageHistory" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public async Task<DiscordMessage> GetMessageAsync(ulong id, bool fetch = false, CancellationToken cancellationToken = default) =>
		this.Discord.Configuration.Cache.MessageCacheSize > 0
		&& !fetch
		&& this.Discord is DiscordClient { MessageCache: not null } dc
		&& dc.MessageCache.TryGet(xm => xm.Id == id && xm.ChannelId == this.Id, out var msg)
			? msg
			: await this.Discord.ApiClient.GetMessageAsync(this.Id, id, cancellationToken: cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Tries to get a specific message.
	/// </summary>
	/// <param name="id">The id of the message</param>
	/// <param name="fetch">Whether to bypass the cache. Defaults to true.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ReadMessageHistory" /> permission.
	/// </exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public async Task<DiscordMessage?> TryGetMessageAsync(ulong id, bool fetch = true, CancellationToken cancellationToken = default)
	{
		try
		{
			return await this.GetMessageAsync(id, fetch, cancellationToken: cancellationToken).ConfigureAwait(false);
		}
		catch (NotFoundException)
		{
			return null;
		}
	}

	/// <summary>
	///     Modifies the current channel.
	/// </summary>
	/// <param name="action">Action to perform on this channel</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageChannels" />.
	/// </exception>
	/// <exception cref="NotSupportedException">
	///     Thrown when the client does not have the correct <see cref="PremiumTier" /> for
	///     modifying the <see cref="ThreadAutoArchiveDuration" />.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task ModifyAsync(Action<ChannelEditModel> action, CancellationToken cancellationToken = default)
	{
		if (this.Type == ChannelType.Forum)
			throw new NotSupportedException("Cannot execute this request on a forum channel.");

		var mdl = new ChannelEditModel();
		action(mdl);

		return this.Discord.ApiClient.ModifyChannelAsync(this.Id, mdl.Name, mdl.Position, mdl.Topic, mdl.Nsfw,
			mdl.Parent.Map(p => p?.Id), mdl.Bitrate, mdl.UserLimit, mdl.PerUserRateLimit, mdl.RtcRegion.Map(r => r?.Id),
			mdl.QualityMode, mdl.ForumLayout, mdl.DefaultAutoArchiveDuration, mdl.Type, mdl.PermissionOverwrites, mdl.Flags, mdl.AuditLogReason, cancellationToken: cancellationToken);
	}

	/// <summary>
	///     Modifies the current forum channel.
	/// </summary>
	/// <param name="action">Action to perform on this channel</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageChannels" />.
	/// </exception>
	/// <exception cref="NotSupportedException">
	///     Thrown when the client does not have the correct <see cref="PremiumTier" /> for
	///     modifying the <see cref="ThreadAutoArchiveDuration" />.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task ModifyForumAsync(Action<ForumChannelEditModel> action, CancellationToken cancellationToken = default)
	{
		if (this.Type != ChannelType.Forum)
			throw new NotSupportedException("Cannot execute this request on a non-forum channel.");

		var mdl = new ForumChannelEditModel();
		action(mdl);

		return mdl.AvailableTags.HasValue && mdl.AvailableTags.Value.Count > 20
			? throw new NotSupportedException("Cannot have more than 20 tags in a forum channel.")
			: (Task)this.Discord.ApiClient.ModifyForumChannelAsync(this.Id, mdl.Name, mdl.Position, mdl.Topic, mdl.Template, mdl.Nsfw,
				mdl.Parent.Map(p => p?.Id), mdl.AvailableTags, mdl.DefaultReactionEmoji, mdl.PerUserRateLimit, mdl.PostCreateUserRateLimit,
				mdl.DefaultSortOrder, mdl.DefaultForumLayout, mdl.DefaultAutoArchiveDuration, mdl.DefaultTagSetting, mdl.PermissionOverwrites, mdl.Flags, mdl.AuditLogReason, cancellationToken: cancellationToken);
	}

	/// <summary>
	///     Updates the channel position when it doesn't have a category.
	///     Use <see cref="ModifyParentAsync" /> for moving to other categories.
	///     Use <see cref="RemoveParentAsync" /> to move out of a category.
	///     Use <see cref="ModifyPositionInCategoryAsync" /> for moving within a category.
	/// </summary>
	/// <param name="position">Position the channel should be moved to.</param>
	/// <param name="reason">Reason for audit logs.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageChannels" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task ModifyPositionAsync(int position, string reason = null, CancellationToken cancellationToken = default)
	{
		if (this.Guild == null)
			throw new ArgumentException("Cannot modify order of non-guild channels.");
		if (!this.IsMovable())
			throw new NotSupportedException("You can't move this type of channel in categories.");
		if (this.ParentId != null)
			throw new ArgumentException("Cannot modify order of channels within a category. Use ModifyPositionInCategoryAsync instead.");

		var pmds = this.Guild.ChannelsInternal.Values.Where(xc => xc.Type == this.Type).OrderBy(xc => xc.Position)
			.Select(x => new RestGuildChannelReorderPayload
			{
				ChannelId = x.Id,
				Position = x.Id == this.Id
					? position
					: x.Position >= position
						? x.Position + 1
						: x.Position
			});

		return this.Discord.ApiClient.ModifyGuildChannelPositionAsync(this.Guild.Id, pmds, reason, cancellationToken: cancellationToken);
	}

	/// <summary>
	///     Updates the channel position within it's own category.
	///     Use <see cref="ModifyParentAsync" /> for moving to other categories.
	///     Use <see cref="RemoveParentAsync" /> to move out of a category.
	///     Use <see cref="ModifyPositionAsync" /> to move channels outside a category.
	/// </summary>
	/// <param name="position">The position.</param>
	/// <param name="reason">The reason.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageChannels" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	/// <exception cref="IndexOutOfRangeException">Thrown when <paramref name="position" /> is out of range.</exception>
	/// <exception cref="ArgumentException">Thrown when function is called on a channel without a parent channel.</exception>
	public async Task ModifyPositionInCategoryAsync(int position, string reason = null, CancellationToken cancellationToken = default)
	{
		if (!this.IsMovableInParent())
			throw new NotSupportedException("You can't move this type of channel in categories.");

		var isUp = position > this.Position;

		var channels = await this.InternalRefreshChannelsAsync(cancellationToken).ConfigureAwait(false);

		var chns = this.ParentId != null
			? this.Type == ChannelType.Text || this.Type == ChannelType.News
				? channels.Where(xc => xc.ParentId == this.ParentId && (xc.Type == ChannelType.Text || xc.Type == ChannelType.News))
				: this.Type == ChannelType.Voice || this.Type == ChannelType.Stage
					? channels.Where(xc => xc.ParentId == this.ParentId && (xc.Type == ChannelType.Voice || xc.Type == ChannelType.Stage))
					: channels.Where(xc => xc.ParentId == this.ParentId && xc.Type == this.Type)
			: this.Type == ChannelType.Text || this.Type == ChannelType.News
				? channels.Where(xc => xc.ParentId == null && (xc.Type == ChannelType.Text || xc.Type == ChannelType.News))
				: this.Type == ChannelType.Voice || this.Type == ChannelType.Stage
					? channels.Where(xc => xc.ParentId == null && (xc.Type == ChannelType.Voice || xc.Type == ChannelType.Stage))
					: channels.Where(xc => xc.ParentId == null && xc.Type == this.Type);

		var ochns = chns.OrderBy(xc => xc.Position).ToArray();
		var min = ochns.First().Position;
		var max = ochns.Last().Position;

		if (position > max || position < min)
			throw new IndexOutOfRangeException($"Position is not in range. {position} is {(position > max ? "greater then the maximal" : "lower then the minimal")} position.");

		var pmds = ochns.Select(x =>
			new RestGuildChannelReorderPayload
			{
				ChannelId = x.Id,
				Position = x.Id == this.Id
					? position
					: isUp
						? x.Position <= position && x.Position > this.Position ? x.Position - 1 : x.Position
						: x.Position >= position && x.Position < this.Position
							? x.Position + 1
							: x.Position
			}
		);

		await this.Discord.ApiClient.ModifyGuildChannelPositionAsync(this.Guild.Id, pmds, reason, cancellationToken: cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	///     Internally refreshes the channel list.
	/// </summary>
	private async Task<IReadOnlyList<DiscordChannel>> InternalRefreshChannelsAsync(CancellationToken cancellationToken = default)
	{
		await this.RefreshPositionsAsync(cancellationToken).ConfigureAwait(false);
		return this.Guild.Channels.Values.ToList().AsReadOnly();
	}

	internal void Initialize(BaseDiscordClient client)
	{
		this.Discord = client;
		foreach (var xo in this.PermissionOverwritesInternal)
		{
			xo.Discord = this.Discord;
			xo.ChannelId = this.Id;
		}

		if (this.InternalAvailableTags != null)
			foreach (var xo in this.InternalAvailableTags)
			{
				xo.Discord = this.Discord;
				xo.ChannelId = this.Id;
				xo.Channel = this;
			}
	}

	/// <summary>
	///     Refreshes the positions.
	/// </summary>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	public async Task RefreshPositionsAsync(CancellationToken cancellationToken = default)
	{
		var channels = await this.Discord.ApiClient.GetGuildChannelsAsync(this.Guild.Id, cancellationToken: cancellationToken).ConfigureAwait(false);
		this.Guild.ChannelsInternal.Clear();
		foreach (var channel in channels.ToList())
		{
			channel.Initialize(this.Discord);
			this.Guild.ChannelsInternal[channel.Id] = channel;
		}
	}

	/// <summary>
	///     Updates the channel position within it's own category.
	///     Valid modes: '+' or 'down' to move a channel down | '-' or 'up' to move a channel up.
	///     Use <see cref="ModifyParentAsync" /> for moving to other categories.
	///     Use <see cref="RemoveParentAsync" /> to move out of a category.
	///     Use <see cref="ModifyPositionAsync" /> to move channels outside a category.
	/// </summary>
	/// <param name="mode">The mode. Valid: '+' or 'down' to move a channel down | '-' or 'up' to move a channel up</param>
	/// <param name="position">The position.</param>
	/// <param name="reason">The reason.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageChannels" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	/// <exception cref="IndexOutOfRangeException">Thrown when <paramref name="position" /> is out of range.</exception>
	/// <exception cref="ArgumentException">
	///     Thrown when function is called on a channel without a parent channel, a wrong mode
	///     is given or given position is zero.
	/// </exception>
	public Task ModifyPositionInCategorySmartAsync(string mode, int position, string reason = null, CancellationToken cancellationToken = default)
	{
		if (!this.IsMovableInParent())
			throw new NotSupportedException("You can't move this type of channel in categories.");

		if (mode != "+" && mode != "-" && mode != "down" && mode != "up")
			throw new ArgumentException("Error with the selected mode: Valid is '+' or 'down' to move a channel down and '-' or 'up' to move a channel up");

		var positive = mode == "+" || mode == "positive" || mode == "down";
		var negative = mode == "-" || mode == "negative" || mode == "up";
		return positive
			? position < this.GetMaxPosition()
				? this.ModifyPositionInCategoryAsync(this.Position + position, reason, cancellationToken: cancellationToken)
				: throw new IndexOutOfRangeException("Position is not in range of category.")
			: negative
				? position > this.GetMinPosition()
					? this.ModifyPositionInCategoryAsync(this.Position - position, reason, cancellationToken: cancellationToken)
					: throw new IndexOutOfRangeException("Position is not in range of category.")
				: throw new ArgumentException("You can only modify with +X or -X. 0 is not valid.");
	}

	/// <summary>
	///     Updates the channel parent, moving the channel to the bottom of the new category.
	/// </summary>
	/// <param name="newParent">New parent for channel. Use <see cref="RemoveParentAsync(string, CancellationToken)" /> to remove from parent.</param>
	/// <param name="lockPermissions">Sync permissions with parent. Defaults to null.</param>
	/// <param name="reason">Reason for audit logs.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageChannels" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task ModifyParentAsync(DiscordChannel newParent, bool? lockPermissions = null, string reason = null, CancellationToken cancellationToken = default)
	{
		if (this.Guild == null)
			throw new ArgumentException("Cannot modify parent of non-guild channels.");
		if (!this.IsMovableInParent())
			throw new NotSupportedException("You can't move this type of channel in categories.");
		if (newParent.Type is not ChannelType.Category)
			throw new ArgumentException("Only category type channels can be parents.");

		var position = this.Guild.ChannelsInternal.Values.Where(xc => xc.Type == this.Type && xc.ParentId == newParent.Id) // gets list same type channels in parent
			.Select(xc => xc.Position).DefaultIfEmpty(-1).Max() + 1; // returns highest position of list +1, default val: 0

		var pmds = this.Guild.ChannelsInternal.Values.Where(xc => xc.Type == this.Type)
			.OrderBy(xc => xc.Position)
			.Select(x =>
			{
				var pmd = new RestGuildChannelNewParentPayload
				{
					ChannelId = x.Id,
					Position = x.Position >= position ? x.Position + 1 : x.Position
				};
				if (x.Id == this.Id)
				{
					pmd.Position = position;
					pmd.ParentId = newParent?.Id;
					pmd.LockPermissions = lockPermissions;
				}

				return pmd;
			});

		return this.Discord.ApiClient.ModifyGuildChannelParentAsync(this.Guild.Id, pmds, reason, cancellationToken: cancellationToken);
	}

	/// <summary>
	///     Moves the channel out of a category.
	/// </summary>
	/// <param name="reason">Reason for audit logs.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageChannels" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task RemoveParentAsync(string reason = null, CancellationToken cancellationToken = default)
	{
		if (this.Guild == null)
			throw new ArgumentException("Cannot modify parent of non-guild channels.");
		if (!this.IsMovableInParent())
			throw new NotSupportedException("You can't move this type of channel in categories.");

		var pmds = this.Guild.ChannelsInternal.Values.Where(xc => xc.Type == this.Type)
			.OrderBy(xc => xc.Position)
			.Select(x =>
			{
				var pmd = new RestGuildChannelNoParentPayload
				{
					ChannelId = x.Id
				};
				if (x.Id == this.Id)
				{
					pmd.Position = 1;
					pmd.ParentId = null;
				}
				else
					pmd.Position = x.Position < this.Position ? x.Position + 1 : x.Position;

				return pmd;
			});

		return this.Discord.ApiClient.DetachGuildChannelParentAsync(this.Guild.Id, pmds, reason, cancellationToken: cancellationToken);
	}

	/// <summary>
	///     Returns a list of messages before a certain message.
	///     <param name="limit">The amount of messages to fetch.</param>
	///     <param name="before">Message to fetch before from.</param>
	/// </summary>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.AccessChannels" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task<IReadOnlyList<DiscordMessage>> GetMessagesBeforeAsync(ulong before, int limit = 100)
		=> this.GetMessagesInternalAsync(limit, before);

	/// <summary>
	///     Returns a list of messages after a certain message.
	///     <param name="limit">The amount of messages to fetch.</param>
	///     <param name="after">Message to fetch after from.</param>
	/// </summary>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.AccessChannels" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task<IReadOnlyList<DiscordMessage>> GetMessagesAfterAsync(ulong after, int limit = 100)
		=> this.GetMessagesInternalAsync(limit, null, after);

	/// <summary>
	///     Returns a list of messages around a certain message.
	///     <param name="limit">The amount of messages to fetch.</param>
	///     <param name="around">Message to fetch around from.</param>
	/// </summary>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.AccessChannels" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task<IReadOnlyList<DiscordMessage>> GetMessagesAroundAsync(ulong around, int limit = 100)
		=> this.GetMessagesInternalAsync(limit, null, null, around);

	/// <summary>
	///     Returns a list of messages from the last message in the channel.
	///     <param name="limit">The amount of messages to fetch.</param>
	/// </summary>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.AccessChannels" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task<IReadOnlyList<DiscordMessage>> GetMessagesAsync(int limit = 100) =>
		this.GetMessagesInternalAsync(limit);

	/// <summary>
	///     Returns a list of messages
	/// </summary>
	/// <param name="limit">How many messages should be returned.</param>
	/// <param name="before">Get messages before snowflake.</param>
	/// <param name="after">Get messages after snowflake.</param>
	/// <param name="around">Get messages around snowflake.</param>
	private async Task<IReadOnlyList<DiscordMessage>> GetMessagesInternalAsync(int limit = 100, ulong? before = null, ulong? after = null, ulong? around = null)
	{
		if (!this.IsWritable())
			throw new ArgumentException("Cannot get the messages of a non-text channel.");

		if (limit < 0)
			throw new ArgumentException("Cannot get a negative number of messages.");

		if (limit == 0)
			return [];

		//return this.Discord.ApiClient.GetChannelMessagesAsync(this.Id, limit, before, after, around);
		if (limit > 100 && around != null)
			throw new InvalidOperationException("Cannot get more than 100 messages around the specified ID.");

		var msgs = new List<DiscordMessage>(limit);
		var remaining = limit;
		ulong? last = null;
		var isAfter = after != null;

		int lastCount;
		do
		{
			var fetchSize = remaining > 100 ? 100 : remaining;
			var fetch = await this.Discord.ApiClient.GetChannelMessagesAsync(this.Id, fetchSize, !isAfter ? last ?? before : null, isAfter ? last ?? after : null, around).ConfigureAwait(false);

			lastCount = fetch.Count;
			remaining -= lastCount;

			if (!isAfter)
			{
				msgs.AddRange(fetch);
				last = fetch.LastOrDefault()?.Id;
			}
			else
			{
				msgs.InsertRange(0, fetch);
				last = fetch.FirstOrDefault()?.Id;
			}
		}
		while (remaining > 0 && lastCount > 0);

		return new ReadOnlyCollection<DiscordMessage>(msgs);
	}

	/// <summary>
	///     Deletes multiple messages if they are less than 14 days old.  If they are older, none of the messages will be
	///     deleted and you will receive a <see cref="BadRequestException" /> error.
	/// </summary>
	/// <param name="messages">A collection of messages to delete.</param>
	/// <param name="reason">Reason for audit logs.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageMessages" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public async Task DeleteMessagesAsync(IEnumerable<DiscordMessage> messages, string reason = null, CancellationToken cancellationToken = default)
	{
		var msgs = messages.Where(x => x.Channel.Id == this.Id).Select(x => x.Id).ToArray();
		if (messages is null || msgs.Length is 0)
			throw new ArgumentException("You need to specify at least one message to delete.");

		if (msgs.Length < 2)
		{
			await this.Discord.ApiClient.DeleteMessageAsync(this.Id, msgs.Single(), reason, cancellationToken: cancellationToken).ConfigureAwait(false);
			return;
		}

		for (var i = 0; i < msgs.Length; i += 100)
			await this.Discord.ApiClient.DeleteMessagesAsync(this.Id, msgs.Skip(i).Take(100), reason, cancellationToken: cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	///     Deletes a message
	/// </summary>
	/// <param name="message">The message to be deleted.</param>
	/// <param name="reason">Reason for audit logs.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageMessages" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task DeleteMessageAsync(DiscordMessage message, string reason = null, CancellationToken cancellationToken = default)
		=> this.Discord.ApiClient.DeleteMessageAsync(this.Id, message.Id, reason, cancellationToken: cancellationToken);

	/// <summary>
	///     Returns a list of invite objects
	/// </summary>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.CreateInstantInvite" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task<IReadOnlyList<DiscordInvite>> GetInvitesAsync(CancellationToken cancellationToken = default) =>
		this.Guild == null
			? throw new ArgumentException("Cannot get the invites of a channel that does not belong to a guild.")
			: this.Discord.ApiClient.GetChannelInvitesAsync(this.Id, cancellationToken: cancellationToken);

	/// <summary>
	///     Create a new invite object
	/// </summary>
	/// <param name="maxAge">Duration of invite in seconds before expiry, or 0 for never.  Defaults to 86400.</param>
	/// <param name="maxUses">Max number of uses or 0 for unlimited. Defaults to 0</param>
	/// <param name="temporary">Whether this invite should be temporary. Defaults to false.</param>
	/// <param name="unique">Whether this invite should be unique. Defaults to false.</param>
	/// <param name="targetType">The target type. Defaults to null.</param>
	/// <param name="targetApplicationId">The target activity ID. Defaults to null.</param>
	/// <param name="targetUser">The target user id. Defaults to null.</param>
	/// <param name="reason">The audit log reason.</param>
	/// <param name="roleIds">Role ids to grant when the invite is accepted.</param>
	/// <param name="targetUserIds">Allowed target user ids for the invite.</param>
	/// <param name="targetUsers">Allowed target users for the invite.</param>
	/// <param name="targetUsersCsv">Optional CSV stream defining allowed users.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.CreateInstantInvite" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	/// <exception cref="ArgumentException">Thrown when the provided stream is not readable.</exception>
	public Task<DiscordInvite> CreateInviteAsync(int maxAge = 86400, int maxUses = 0, bool temporary = false, bool unique = false, TargetType? targetType = null, ulong? targetApplicationId = null, ulong? targetUser = null, string reason = null, IEnumerable<ulong>? roleIds = null, IEnumerable<ulong>? targetUserIds = null, IEnumerable<DiscordUser>? targetUsers = null, Stream? targetUsersCsv = null, CancellationToken cancellationToken = default)
	{
		return targetUsersCsv is not null && !targetUsersCsv.CanRead
			? throw new ArgumentException("The provided stream must be readable.", nameof(targetUsersCsv))
			: this.Discord.ApiClient.CreateChannelInviteAsync(this.Id, maxAge, maxUses, targetType, targetApplicationId, targetUser, temporary, unique, reason, roleIds, targetUserIds, targetUsers, targetUsersCsv, cancellationToken: cancellationToken);
	}

	#region Voice Channel

	/// <summary>
	///     Sets a voice channels status.
	/// </summary>
	/// <param name="status">Status of the voice channel.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="NotFoundException">Thrown when the voice channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task SetVoiceChannelStatusAsync(string status, CancellationToken cancellationToken = default)
		=> this.Type != ChannelType.Voice ? throw new NotSupportedException("Cannot execute this request on a non-voice channel.") : this.Discord.ApiClient.ModifyVoiceChannelStatusAsync(this.Id, status, cancellationToken: cancellationToken);

	/// <summary>
	///     Removes a voice channels status.
	/// </summary>
	/// <param name="reason">Audit log reason.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="NotFoundException">Thrown when the voice channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task RemoveVoiceChannelStatusAsync(string? reason = null, CancellationToken cancellationToken = default)
		=> this.Type != ChannelType.Voice ? throw new NotSupportedException("Cannot execute this request on a non-voice channel.") : this.Discord.ApiClient.ModifyVoiceChannelStatusAsync(this.Id, null, cancellationToken: cancellationToken);

	#endregion

	#region Stage

	/// <summary>
	///     Opens a stage.
	/// </summary>
	/// <param name="topic">Topic of the stage.</param>
	/// <param name="sendStartNotification">Whether @everyone should be notified.</param>
	/// <param name="scheduledEventId">The associated scheduled event id.</param>
	/// <param name="reason">Audit log reason.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <returns>Stage instance</returns>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageChannels" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public async Task<DiscordStageInstance> OpenStageAsync(string topic, bool sendStartNotification = false, ulong? scheduledEventId = null, string reason = null, CancellationToken cancellationToken = default)
		=> await this.Discord.ApiClient.CreateStageInstanceAsync(this.Id, topic, sendStartNotification, scheduledEventId, reason, cancellationToken: cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Modifies a stage topic.
	/// </summary>
	/// <param name="topic">New topic of the stage.</param>
	/// <param name="reason">Audit log reason.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageChannels" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public async Task ModifyStageAsync(Optional<string> topic, string reason = null, CancellationToken cancellationToken = default)
		=> await this.Discord.ApiClient.ModifyStageInstanceAsync(this.Id, topic, reason, cancellationToken: cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Closes a stage.
	/// </summary>
	/// <param name="reason">Audit log reason.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageChannels" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public async Task CloseStageAsync(string reason = null, CancellationToken cancellationToken = default)
		=> await this.Discord.ApiClient.DeleteStageInstanceAsync(this.Id, reason, cancellationToken: cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Gets a stage.
	/// </summary>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <returns>The requested stage.</returns>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.AccessChannels" /> or <see cref="Permissions.UseVoice" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public async Task<DiscordStageInstance> GetStageAsync(CancellationToken cancellationToken = default)
		=> await this.Discord.ApiClient.GetStageInstanceAsync(this.Id, cancellationToken: cancellationToken).ConfigureAwait(false);

	#endregion

	#region Scheduled Events

	/// <summary>
	///     Creates a scheduled event based on the channel type.
	/// </summary>
	/// <param name="name">The name.</param>
	/// <param name="scheduledStartTime">The scheduled start time.</param>
	/// <param name="description">The description.</param>
	/// <param name="coverImage">The cover image.</param>
	/// <param name="recurrenceRule">The recurrence rule.</param>
	/// <param name="reason">The reason.</param>
	/// <returns>A scheduled event.</returns>
	/// <exception cref="ValidationException">Thrown if the user gave an invalid input.</exception>
	/// <exception cref="NotFoundException">Thrown when the resource does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public async Task<DiscordScheduledEvent> CreateScheduledEventAsync(string name, DateTimeOffset scheduledStartTime, string description = null, Optional<Stream> coverImage = default, DiscordScheduledEventRecurrenceRule? recurrenceRule = null, string reason = null)
	{
		if (!this.IsVoiceJoinable())
			throw new NotSupportedException("Cannot create a scheduled event for this type of channel. Channel type must be either voice or stage.");

		var type = this.Type is ChannelType.Voice ? ScheduledEventEntityType.Voice : ScheduledEventEntityType.StageInstance;

		return await this.Guild.CreateScheduledEventAsync(name, scheduledStartTime, null, this, null, description, type, coverImage, recurrenceRule, reason).ConfigureAwait(false);
	}

	#endregion

	#region Threads

	/// <summary>
	///     Creates a thread.
	/// </summary>
	/// <param name="name">The name of the thread.</param>
	/// <param name="autoArchiveDuration">
	///     <see cref="ThreadAutoArchiveDuration" /> till it gets archived. Defaults to
	///     <see cref="ThreadAutoArchiveDuration.OneHour" />.
	/// </param>
	/// <param name="type">
	///     Can be either an <see cref="ChannelType.PrivateThread" />, <see cref="ChannelType.NewsThread" /> or
	///     an <see cref="ChannelType.PublicThread" />.
	/// </param>
	/// <param name="rateLimitPerUser">The per user ratelimit, aka slowdown.</param>
	/// <param name="reason">Audit log reason.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <returns>The created thread.</returns>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.CreatePublicThreads" /> or <see cref="Permissions.SendMessagesInThreads" /> or if creating a
	///     private thread the <see cref="Permissions.CreatePrivateThreads" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the guild hasn't enabled threads atm.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	/// <exception cref="NotSupportedException">Thrown when a wrong <paramref name="type" /> was given.</exception>
	public async Task<DiscordThreadChannel> CreateThreadAsync(string name, ThreadAutoArchiveDuration autoArchiveDuration = ThreadAutoArchiveDuration.OneHour, ChannelType type = ChannelType.PublicThread, int? rateLimitPerUser = null, string reason = null, CancellationToken cancellationToken = default) =>
		type != ChannelType.NewsThread && type != ChannelType.PublicThread && type != ChannelType.PrivateThread
			? throw new NotSupportedException("Wrong thread type given.")
			: !this.IsThreadHolder()
				? throw new NotSupportedException("Parent channel can't have threads.")
				: await this.Discord.ApiClient.CreateThreadAsync(this.Id, null, name, autoArchiveDuration, this.Type == ChannelType.News
					? ChannelType.NewsThread
					: type == ChannelType.PrivateThread
						? ChannelType.PrivateThread
						: ChannelType.PublicThread, rateLimitPerUser, isForum: false, reason: reason, cancellationToken: cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Creates a post in a forum or media channel.
	/// </summary>
	/// <param name="name">The name of the post.</param>
	/// <param name="builder">The message of the post.</param>
	/// <param name="rateLimitPerUser">The per user ratelimit, aka slowdown.</param>
	/// <param name="tags">The tags to add on creation.</param>
	/// <param name="reason">Audit log reason.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <returns>The created thread.</returns>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.SendMessages" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the guild hasn't enabled threads atm.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public async Task<DiscordThreadChannel> CreatePostAsync(string name, DiscordMessageBuilder builder, int? rateLimitPerUser = null, IEnumerable<ForumPostTag>? tags = null, string reason = null, CancellationToken cancellationToken = default)
		=> this.Type is not (ChannelType.Forum or ChannelType.GuildMedia) ? throw new NotSupportedException("Parent channel must be a forum or media channel.") : await this.Discord.ApiClient.CreateThreadAsync(this.Id, null, name, null, null, rateLimitPerUser, tags, builder, true, reason, cancellationToken: cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Gets joined archived private threads. Can contain more threads.
	///     If the result's value 'HasMore' is true, you need to recall this function to get older threads.
	/// </summary>
	/// <param name="before">Get threads created before this thread id.</param>
	/// <param name="limit">Defines the limit of returned <see cref="DiscordThreadResult" />.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ReadMessageHistory" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public async Task<DiscordThreadResult> GetJoinedPrivateArchivedThreadsAsync(ulong? before, int? limit, CancellationToken cancellationToken = default)
		=> await this.Discord.ApiClient.GetJoinedPrivateArchivedThreadsAsync(this.Id, before, limit, cancellationToken: cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Gets archived public threads. Can contain more threads.
	///     If the result's value 'HasMore' is true, you need to recall this function to get older threads.
	/// </summary>
	/// <param name="before">Get threads created before this thread id.</param>
	/// <param name="limit">Defines the limit of returned <see cref="DiscordThreadResult" />.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ReadMessageHistory" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public async Task<DiscordThreadResult> GetPublicArchivedThreadsAsync(ulong? before, int? limit, CancellationToken cancellationToken = default)
		=> await this.Discord.ApiClient.GetPublicArchivedThreadsAsync(this.Id, before, limit, cancellationToken: cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Gets archived private threads. Can contain more threads.
	///     If the result's value 'HasMore' is true, you need to recall this function to get older threads.
	/// </summary>
	/// <param name="before">Get threads created before this thread id.</param>
	/// <param name="limit">Defines the limit of returned <see cref="DiscordThreadResult" />.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageThreads" /> or <see cref="Permissions.ReadMessageHistory" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public async Task<DiscordThreadResult> GetPrivateArchivedThreadsAsync(ulong? before, int? limit, CancellationToken cancellationToken = default)
		=> await this.Discord.ApiClient.GetPrivateArchivedThreadsAsync(this.Id, before, limit, cancellationToken: cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Gets a forum channel tag.
	/// </summary>
	/// <param name="id">The id of the tag to get.</param>
	/// <exception cref="InvalidOperationException">Thrown when the tag does not exist.</exception>
	public ForumPostTag GetForumPostTag(ulong id)
	{
		var tag = this.InternalAvailableTags.First(x => x.Id == id);
		tag.Discord = this.Discord;
		tag.ChannelId = this.Id;
		tag.Channel = this;
		return tag;
	}

	/// <summary>
	///     Tries to get a forum channel tag.
	/// </summary>
	/// <param name="id">The id of the tag to get or null if not found.</param>
	public ForumPostTag? TryGetForumPostTag(ulong id)
	{
		var tag = this.InternalAvailableTags.FirstOrDefault(x => x.Id == id);
		if (tag is not null)
		{
			tag.Discord = this.Discord;
			tag.ChannelId = this.Id;
		}

		return tag;
	}

	/// <summary>
	///     Creates a forum channel tag.
	/// </summary>
	/// <param name="name">The name of the tag.</param>
	/// <param name="emoji">
	///     The emoji of the tag. Has to be either a <see cref="DiscordGuildEmoji" /> of the current guild or a
	///     <see cref="DiscordUnicodeEmoji" />.
	/// </param>
	/// <param name="moderated">Whether only moderators should be able to apply this tag.</param>
	/// <param name="reason">The audit log reason.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageChannels" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the tag does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public async Task<DiscordChannel> CreateForumPostTagAsync(string name, DiscordEmoji emoji = null, bool moderated = false, string reason = null, CancellationToken cancellationToken = default)
		=> this.Type != ChannelType.Forum
			? throw new NotSupportedException("Channel needs to be type of Forum")
			: this.AvailableTags.Count == 20
				? throw new NotSupportedException("Cannot have more than 20 tags in a forum channel.")
				   : await this.Discord.ApiClient.ModifyForumChannelAsync(this.Id, null, null, Optional.None, Optional.None, null, Optional.None, this.InternalAvailableTags.Append(new()
				   {
					   Name = name,
					   EmojiId = emoji != null && emoji.Id != 0 ? emoji.Id : null,
					   UnicodeEmojiString = emoji?.Id == null || emoji?.Id == 0 ? emoji?.Name ?? null : null,
					   Moderated = moderated,
					   Id = null
				   }).ToList(), Optional.None, Optional.None, Optional.None, Optional.None, Optional.None, Optional.None, Optional.None, null, Optional.None, reason, cancellationToken: cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Deletes a forum channel tag.
	/// </summary>
	/// <param name="id">The id of the tag to delete.</param>
	/// <param name="reason">The audit log reason.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageChannels" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the tag does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public async Task<DiscordChannel> DeleteForumPostTag(ulong id, string reason = null, CancellationToken cancellationToken = default)
		=> this.Type != ChannelType.Forum ? throw new NotSupportedException("Channel needs to be type of Forum") : await this.Discord.ApiClient.ModifyForumChannelAsync(this.Id, null, null, Optional.None, Optional.None, null, Optional.None, this.InternalAvailableTags?.Where(x => x.Id != id)?.ToList(), Optional.None, Optional.None, Optional.None, Optional.None, Optional.None, Optional.None, Optional.None, null, Optional.None, reason, cancellationToken: cancellationToken).ConfigureAwait(false);

	#endregion

	/// <summary>
	///     Gets the member's channel permissions from Discord.
	/// </summary>
	/// <param name="memberId">The ID of the member.</param>
	/// <param name="includeImplicit">Whether to include implicit permissions. Leave null to use Discord's default.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <returns>The computed permissions, including channel overwrites.</returns>
	/// <exception cref="InvalidOperationException">Thrown when the channel does not belong to a guild.</exception>
	public Task<Permissions> GetMemberPermissionsAsync(ulong memberId, bool? includeImplicit = null, CancellationToken cancellationToken = default)
	{
		if (this.GuildId is null)
			throw new InvalidOperationException("Cannot get guild permissions for a channel without a guild.");

		return this.Discord.ApiClient.GetChannelMemberPermissionsAsync(this.Id, memberId, includeImplicit, cancellationToken: cancellationToken);
	}

	/// <summary>
	///     Gets the member's channel permissions from Discord.
	/// </summary>
	/// <param name="member">The member to get permissions for.</param>
	/// <param name="includeImplicit">Whether to include implicit permissions. Leave null to use Discord's default.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <returns>The computed permissions, including channel overwrites.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="member" /> is null.</exception>
	/// <exception cref="ArgumentException">Thrown when the member belongs to a different guild.</exception>
	public Task<Permissions> GetMemberPermissionsAsync(DiscordMember member, bool? includeImplicit = null, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(member);
		if (member.GuildId != this.GuildId)
			throw new ArgumentException("The member must belong to this channel's guild.", nameof(member));

		return this.GetMemberPermissionsAsync(member.Id, includeImplicit, cancellationToken: cancellationToken);
	}

	/// <summary>
	///     Gets the role's channel permissions from Discord.
	/// </summary>
	/// <param name="roleId">The ID of the role.</param>
	/// <param name="includeImplicit">Whether to include implicit permissions. Leave null to use Discord's default.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <returns>The computed permissions, including channel overwrites.</returns>
	/// <exception cref="InvalidOperationException">Thrown when the channel does not belong to a guild.</exception>
	public Task<Permissions> GetRolePermissionsAsync(ulong roleId, bool? includeImplicit = null, CancellationToken cancellationToken = default)
	{
		if (this.GuildId is null)
			throw new InvalidOperationException("Cannot get guild permissions for a channel without a guild.");

		return this.Discord.ApiClient.GetChannelRolePermissionsAsync(this.Id, roleId, includeImplicit, cancellationToken: cancellationToken);
	}

	/// <summary>
	///     Gets the role's channel permissions from Discord.
	/// </summary>
	/// <param name="role">The role to get permissions for.</param>
	/// <param name="includeImplicit">Whether to include implicit permissions. Leave null to use Discord's default.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <returns>The computed permissions, including channel overwrites.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="role" /> is null.</exception>
	/// <exception cref="ArgumentException">Thrown when the role belongs to a different guild.</exception>
	public Task<Permissions> GetRolePermissionsAsync(DiscordRole role, bool? includeImplicit = null, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(role);
		if (role.GuildId != this.GuildId)
			throw new ArgumentException("The role must belong to this channel's guild.", nameof(role));

		return this.GetRolePermissionsAsync(role.Id, includeImplicit, cancellationToken: cancellationToken);
	}

	/// <summary>
	///     Adds a channel permission overwrite for specified role.
	/// </summary>
	/// <param name="role">The role to have the permission added.</param>
	/// <param name="allow">The permissions to allow.</param>
	/// <param name="deny">The permissions to deny.</param>
	/// <param name="reason">Reason for audit logs.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the <see cref="Permissions.ManageRoles" />
	///     permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task AddOverwriteAsync(DiscordRole role, Permissions allow = Permissions.None, Permissions deny = Permissions.None, string reason = null, CancellationToken cancellationToken = default)
		=> this.Discord.ApiClient.EditChannelPermissionsAsync(this.Id, role.Id, allow, deny, "role", reason, cancellationToken: cancellationToken);

	/// <summary>
	///     Adds a channel permission overwrite for specified member.
	/// </summary>
	/// <param name="member">The member to have the permission added.</param>
	/// <param name="allow">The permissions to allow.</param>
	/// <param name="deny">The permissions to deny.</param>
	/// <param name="reason">Reason for audit logs.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the <see cref="Permissions.ManageRoles" />
	///     permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task AddOverwriteAsync(DiscordMember member, Permissions allow = Permissions.None, Permissions deny = Permissions.None, string reason = null, CancellationToken cancellationToken = default)
		=> this.Discord.ApiClient.EditChannelPermissionsAsync(this.Id, member.Id, allow, deny, "member", reason, cancellationToken: cancellationToken);

	/// <summary>
	///     Deletes a channel permission overwrite for specified member.
	/// </summary>
	/// <param name="member">The member to have the permission deleted.</param>
	/// <param name="reason">Reason for audit logs.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the <see cref="Permissions.ManageRoles" />
	///     permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task DeleteOverwriteAsync(DiscordMember member, string reason = null, CancellationToken cancellationToken = default)
		=> this.Discord.ApiClient.DeleteChannelPermissionAsync(this.Id, member.Id, reason, cancellationToken: cancellationToken);

	/// <summary>
	///     Deletes a channel permission overwrite for specified role.
	/// </summary>
	/// <param name="role">The role to have the permission deleted.</param>
	/// <param name="reason">Reason for audit logs.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the <see cref="Permissions.ManageRoles" />
	///     permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task DeleteOverwriteAsync(DiscordRole role, string reason = null, CancellationToken cancellationToken = default)
		=> this.Discord.ApiClient.DeleteChannelPermissionAsync(this.Id, role.Id, reason, cancellationToken: cancellationToken);

	/// <summary>
	///     Post a typing indicator.
	/// </summary>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task TriggerTypingAsync(CancellationToken cancellationToken = default) =>
		!this.IsWritable()
			? throw new ArgumentException("Cannot start typing in a non-text channel.")
			: this.Discord.ApiClient.TriggerTypingAsync(this.Id, cancellationToken: cancellationToken);

	/// <summary>
	///     Returns the pinned messages.
	/// </summary>
	/// <param name="before">Get messages pinned before this timestamp.</param>
	/// <param name="limit">Max number of pins to return (1-50).</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.AccessChannels" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task<IReadOnlyList<DiscordMessage>> GetPinnedMessagesAsync(ulong? before = null, int limit = 50, CancellationToken cancellationToken = default)
	=> !this.IsWritable()
			? throw new ArgumentException("A non-text channel does not have pinned messages.")
			: this.Discord.ApiClient.GetPinnedMessagesAsync(this.Id, before, limit, cancellationToken: cancellationToken);

	/// <summary>
	///     Create a new webhook.
	/// </summary>
	/// <param name="name">The name of the webhook.</param>
	/// <param name="avatar">The image for the default webhook avatar.</param>
	/// <param name="reason">Reason for audit logs.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageWebhooks" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public async Task<DiscordWebhook> CreateWebhookAsync(string name, Optional<Stream> avatar = default, string reason = null, CancellationToken cancellationToken = default)
		=> await this.Discord.ApiClient.CreateWebhookAsync(this.IsThread() ? this.ParentId!.Value : this.Id, name,
			MediaTool.Base64FromStream(avatar), reason, cancellationToken: cancellationToken).ConfigureAwait(false);

	/// <summary>
	///     Returns a list of webhooks.
	/// </summary>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the
	///     <see cref="Permissions.ManageWebhooks" /> permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exist.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public Task<IReadOnlyList<DiscordWebhook>> GetWebhooksAsync(CancellationToken cancellationToken = default)
		=> this.Discord.ApiClient.GetChannelWebhooksAsync(this.IsThread() ? this.ParentId!.Value : this.Id, cancellationToken: cancellationToken);

	/// <summary>
	///     Moves a member to this voice channel.
	/// </summary>
	/// <param name="member">The member to be moved.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the client does not have the <see cref="Permissions.MoveMembers" />
	///     permission.
	/// </exception>
	/// <exception cref="NotFoundException">Thrown when the channel does not exists or if the Member does not exists.</exception>
	/// <exception cref="BadRequestException">Thrown when an invalid parameter was provided.</exception>
	/// <exception cref="ServerErrorException">Thrown when Discord is unable to process the request.</exception>
	public async Task PlaceMemberAsync(DiscordMember member, CancellationToken cancellationToken = default)
	{
		if (!this.IsVoiceJoinable())
			throw new ArgumentException("Cannot place a member in a non-voice channel.");

		await this.Discord.ApiClient.ModifyGuildMemberAsync(this.Guild.Id, member.Id, default, default, default,
			default, this.Id, default, member.MemberFlags, null, cancellationToken: cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	///     Follows a news channel.
	/// </summary>
	/// <param name="targetChannel">Channel to crosspost messages to.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="ArgumentException">Thrown when trying to follow a non-news channel.</exception>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the current user doesn't have
	///     <see cref="Permissions.ManageWebhooks" /> on the target channel.
	/// </exception>
	public Task<DiscordFollowedChannel> FollowAsync(DiscordChannel targetChannel, CancellationToken cancellationToken = default) =>
		this.Type != ChannelType.News
			? throw new ArgumentException("Cannot follow a non-news channel.")
			: this.Discord.ApiClient.FollowChannelAsync(this.Id, targetChannel.Id, cancellationToken: cancellationToken);

	/// <summary>
	///     Publishes a message in a news channel to following channels.
	/// </summary>
	/// <param name="message">Message to publish.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="ArgumentException">Thrown when the message has already been crossposted.</exception>
	/// <exception cref="UnauthorizedException">
	///     Thrown when the current user doesn't have <see cref="Permissions.ManageWebhooks" /> and/or
	///     <see cref="Permissions.SendMessages" />
	/// </exception>
	public Task<DiscordMessage> CrosspostMessageAsync(DiscordMessage message, CancellationToken cancellationToken = default) =>
		(message.Flags & MessageFlags.Crossposted) == MessageFlags.Crossposted
			? throw new ArgumentException("Message is already crossposted.")
			: this.Discord.ApiClient.CrosspostMessageAsync(this.Id, message.Id, cancellationToken: cancellationToken);

	/// <summary>
	///     Updates the current user's suppress state in this channel, if stage channel.
	/// </summary>
	/// <param name="suppress">Toggles the suppress state.</param>
	/// <param name="requestToSpeakTimestamp">Sets the time the user requested to speak.</param>
	/// <param name="cancellationToken">A token to cancel the request.</param>
	/// <exception cref="ArgumentException">Thrown when the channel is not a stage channel.</exception>
	public async Task UpdateCurrentUserVoiceStateAsync(bool? suppress, DateTimeOffset? requestToSpeakTimestamp = null, CancellationToken cancellationToken = default)
	{
		if (this.Type != ChannelType.Stage)
			throw new ArgumentException("Voice state can only be updated in a stage channel.");

		if (this.GuildId is null)
			throw new InvalidOperationException("Cannot update voice state for a channel without a guild.");

		await this.Discord.ApiClient.UpdateCurrentUserVoiceStateAsync(this.GuildId.Value, this.Id, suppress, requestToSpeakTimestamp, cancellationToken: cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	///     Calculates permissions for a given member.
	/// </summary>
	/// <param name="mbr">Member to calculate permissions for.</param>
	/// <returns>Calculated permissions for a given member.</returns>
	/// <remarks>
	///     Uses the parent channel's permission overwrites for threads. Returns <see cref="Permissions.None" /> for
	///     a thread whose parent channel is not cached, including for guild owners and administrators.
	/// </remarks>
	public Permissions PermissionsFor(DiscordMember mbr)
	{
		if (this.IsThread())
			return this.Parent?.PermissionsFor(mbr) ?? Permissions.None;

		// user > role > everyone
		// allow > deny > undefined
		// =>
		// user allow > user deny > role allow > role deny > everyone allow > everyone deny

		if (this.IsPrivate || this.Guild == null)
			return Permissions.None;

		if (this.Guild.OwnerId == mbr.Id)
			return PermissionMethods.FullPerms;

		Permissions perms;

		// assign @everyone permissions
		var everyoneRole = this.Guild.EveryoneRole;
		perms = everyoneRole.Permissions;

		// roles that member is in
		var mbRoles = mbr.Roles.Where(xr => xr.Id != everyoneRole.Id);

		// assign permissions from member's roles (in order)
		perms |= mbRoles.Aggregate(Permissions.None, (c, role) => c | role.Permissions);

		// Administrator grants all permissions and cannot be overridden
		if ((perms & Permissions.Administrator) == Permissions.Administrator)
			return PermissionMethods.FullPerms;

		// channel overrides for roles that member is in
		var mbRoleOverrides = mbRoles
			.Select(xr => this.PermissionOverwritesInternal.FirstOrDefault(xo => xo.Id == xr.Id))
			.Where(xo => xo != null)
			.ToList();

		// assign channel permission overwrites for @everyone pseudo-role
		var everyoneOverwrites = this.PermissionOverwritesInternal.FirstOrDefault(xo => xo.Id == everyoneRole.Id);
		if (everyoneOverwrites != null)
		{
			perms &= ~everyoneOverwrites.Denied;
			perms |= everyoneOverwrites.Allowed;
		}

		// assign channel permission overwrites for member's roles (explicit deny)
		perms &= ~mbRoleOverrides.Aggregate(Permissions.None, (c, overs) => c | overs.Denied);
		// assign channel permission overwrites for member's roles (explicit allow)
		perms |= mbRoleOverrides.Aggregate(Permissions.None, (c, overs) => c | overs.Allowed);

		// channel overrides for just this member
		var mbOverrides = this.PermissionOverwritesInternal.FirstOrDefault(xo => xo.Id == mbr.Id);
		if (mbOverrides == null) return perms;

		// assign channel permission overwrites for just this member
		perms &= ~mbOverrides.Denied;
		perms |= mbOverrides.Allowed;

		return perms;
	}

	/// <summary>
	///     Returns a string representation of this channel.
	/// </summary>
	/// <returns>String representation of this channel.</returns>
	public override string ToString()
	{
		return this.Flags.HasChannelFlag(ChannelFlags.Obfuscated)
			? $"Obfuscated Channel ({this.Id})"
			: this.Type == ChannelType.Category
			? $"Channel Category {this.Name} ({this.Id})"
			: this.Type == ChannelType.Text || this.Type == ChannelType.News || this.IsThread()
				? $"Channel `#{this.Name}` ({this.Id})"
				: this.IsVoiceJoinable()
					? $"Channel `#!{this.Name}` ({this.Id})"
					: !string.IsNullOrWhiteSpace(this.Name)
						? $"Channel `{this.Name}` ({this.Id})"
						: $"Channel `{this.Id}`";
	}

	#endregion
}
