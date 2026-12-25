using DisCatSharp.Entities;
using DisCatSharp.Net.Serialization;

using Xunit;

namespace DisCatSharp.Copilot.Tests.Rest;

/// <summary>
///     Regression tests for invite payload deserialization.
/// </summary>
public class InviteDeserializationTests
{
	/// <summary>
	///     Verifies that <c>target_user_type</c> is mapped instead of reported as a missing property.
	/// </summary>
	[Fact]
	public void InvitePayload_WithTargetUserType_IsMapped()
	{
		const string json = """
		                    {
		                      "code": "abc123",
		                      "type": 0,
		                      "channel_id": "930465196974166016",
		                      "target_user_type": 1
		                    }
		                    """;

		var invite = DiscordJson.DeserializeObject<DiscordInvite>(json, null);

		Assert.DoesNotContain("target_user_type", invite.AdditionalProperties.Keys);
		Assert.Equal(1, invite.TargetUserType);
	}
}
