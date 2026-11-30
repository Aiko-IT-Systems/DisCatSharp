namespace DisCatSharp.Voice.Entities;

/// <summary>
///     Identifiers required to attach a separate RTC connection to a Gateway stream.
/// </summary>
/// <param name="StreamKey">The Gateway stream key.</param>
/// <param name="RtcServerId">The stream RTC server snowflake.</param>
/// <param name="RtcChannelId">The stream RTC channel snowflake.</param>
/// <param name="DaveGroupId">The stream-specific MLS group identifier.</param>
/// <param name="IsOwner">Whether this connection owns and may control the stream.</param>
internal sealed record VoiceStreamContext(string StreamKey, ulong RtcServerId, ulong RtcChannelId, ulong DaveGroupId, bool IsOwner);
