using DisCatSharp.Net.Abstractions;
using DisCatSharp.Net.Serialization;

using Newtonsoft.Json.Linq;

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
		Assert.Null(member.MemberGamingLeaderboardData);
	}

	[Fact]
	public void MemberPayload_WithGamingLeaderboardObject_IsMapped()
	{
		const string json = """
		                    {
		                      "roles": [],
		                      "member_gaming_leaderboard_data": { "rank": 1 }
		                    }
		                    """;

		var member = DiscordJson.DeserializeObject<TransportMember>(json, null);

		Assert.DoesNotContain("member_gaming_leaderboard_data", member.AdditionalProperties.Keys);
		var data = Assert.IsType<JObject>(member.MemberGamingLeaderboardData);
		Assert.Equal(1, data.Value<int>("rank"));
	}
}
