using System;

using DisCatSharp.Enums;
using DisCatSharp.Net.Abstractions;
using DisCatSharp.Net.Serialization;

using Xunit;

namespace DisCatSharp.Copilot.Tests.Rest;

public class TransportMemberDeserializationTests
{
	[Fact]
	public void MemberPayload_WithNullGamingLeaderboardData_IsNotReportedAsMissing()
	{
		const string json = """
		                    {
		                      "user": { "id": "930465196974166016", "username": "test", "discriminator": "0" },
		                      "roles": [],
		                      "joined_at": "2025-10-11T08:15:00+00:00",
		                      "deaf": false,
		                      "mute": false,
		                      "flags": 0,
		                      "member_gaming_leaderboard_data": null
		                    }
		                    """;

		var member = DiscordJson.DeserializeObject<TransportMember>(json, null);

		Assert.DoesNotContain("member_gaming_leaderboard_data", member.AdditionalProperties.Keys);
		Assert.Null(member.GamingLeaderboardData);
	}

	[Fact]
	public void MemberPayload_WithWinningLeaderboardData_IsMapped()
	{
		const string json = """
		                    {
		                      "roles": [],
		                      "member_gaming_leaderboard_data": {
		                        "winning_stat": 2,
		                        "winning_streak": 2,
		                        "winning_week": "2026-11-16T07:00:00+00:00",
		                        "winning_value": 4,
		                        "current_leader_stat": 0,
		                        "current_leader_week": null
		                      }
		                    }
		                    """;

		var member = DiscordJson.DeserializeObject<TransportMember>(json, null);

		Assert.DoesNotContain("member_gaming_leaderboard_data", member.AdditionalProperties.Keys);
		var data = Assert.IsType<DisCatSharp.Entities.DiscordMemberGamingLeaderboardData>(member.GamingLeaderboardData);
		Assert.Empty(data.AdditionalProperties);
		Assert.Equal(GamingLeaderboardStat.MostGameDays, data.WinningStat);
		Assert.Equal(2, data.WinningStreak);
		Assert.Equal(new DateTimeOffset(2026, 11, 16, 7, 0, 0, TimeSpan.Zero), data.WinningWeek);
		Assert.Equal(4, data.WinningValue);
		Assert.Equal(GamingLeaderboardStat.None, data.CurrentLeaderStat);
		Assert.Null(data.CurrentLeaderWeek);
	}

	[Fact]
	public void MemberPayload_WithCurrentLeaderData_IsMapped()
	{
		const string json = """
		                    {
		                      "roles": [],
		                      "member_gaming_leaderboard_data": {
		                        "winning_stat": 0,
		                        "winning_streak": 0,
		                        "winning_week": null,
		                        "winning_value": null,
		                        "current_leader_stat": 1,
		                        "current_leader_week": "2026-11-30T07:00:00+00:00"
		                      }
		                    }
		                    """;

		var member = DiscordJson.DeserializeObject<TransportMember>(json, null);

		var data = Assert.IsType<DisCatSharp.Entities.DiscordMemberGamingLeaderboardData>(member.GamingLeaderboardData);
		Assert.Equal(GamingLeaderboardStat.None, data.WinningStat);
		Assert.Equal(0, data.WinningStreak);
		Assert.Null(data.WinningWeek);
		Assert.Null(data.WinningValue);
		Assert.Equal(GamingLeaderboardStat.MostGameTime, data.CurrentLeaderStat);
		Assert.Equal(new DateTimeOffset(2026, 11, 30, 7, 0, 0, TimeSpan.Zero), data.CurrentLeaderWeek);
	}

	[Fact]
	public void MemberPayload_WithUnknownLeaderboardStat_PreservesRawValue()
	{
		const string json = """
		                    { "roles": [], "member_gaming_leaderboard_data": { "winning_stat": 42, "current_leader_stat": 0 } }
		                    """;

		var member = DiscordJson.DeserializeObject<TransportMember>(json, null);

		Assert.Equal((GamingLeaderboardStat)42, member.GamingLeaderboardData!.WinningStat);
	}
}
