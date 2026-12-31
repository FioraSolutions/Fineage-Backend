using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis skill 2234 gates on <c>&lt;using kind="BOW"/&gt;</c> inside <c>&lt;cond&gt;</c>, not a zone id (PR B #1622).
/// </summary>
[Trait("Category", "Integration")]
public sealed class InsideZoneSkillCastConditionTests
{
    const int SoulBreakingArrow = 2234;

    [Fact]
    public async Task Soul_breaking_arrow_refuses_without_bow_equipped()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 25, level: 80);
        var skill = GameData.LoadDefault().Skills.Require(SoulBreakingArrow);
        bool met = kit.World.SkillCastConditionsMet(session, player, target: null, skill, SoulBreakingArrow,
            out int? refusal, out bool _);
        Assert.False(met);
        Assert.Equal(ZoneWorld.SysMsgUnsuitableTerms, refusal);
    }

    [Fact]
    public async Task Soul_breaking_arrow_passes_with_bow_equipped()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 25, level: 80);
        player.Inventory!.Equip(player.Inventory.Add(278)); // bow item
        var skill = GameData.LoadDefault().Skills.Require(SoulBreakingArrow);
        bool met = kit.World.SkillCastConditionsMet(session, player, target: null, skill, SoulBreakingArrow,
            out int? refusal, out bool _);
        Assert.True(met);
        Assert.Null(refusal);
    }
}