using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class SkillFriendlyTargetTypeTests
{
    [Theory]
    [InlineData("SELF", true)]
    [InlineData("ONE", true)]
    [InlineData("PARTY", true)]
    [InlineData("party", true)]
    [InlineData("PARTY_MEMBER", true)]
    [InlineData("party_member", true)]
    [InlineData("ENEMY", false)]
    [InlineData("AURA", false)]
    public void IsFriendlyTargetType_includes_party_member(string targetType, bool friendly)
    {
        Assert.Equal(friendly, SkillDefinition.IsFriendlyTargetType(targetType));
    }

    [Theory]
    [InlineData("PARTY", true)]
    [InlineData("PARTY_MEMBER", false)]
    [InlineData("ONE", false)]
    public void IsPartyAffectTarget_only_party(string targetType, bool partyAffect)
    {
        Assert.Equal(partyAffect, SkillDefinition.IsPartyAffectTarget(targetType));
    }
}