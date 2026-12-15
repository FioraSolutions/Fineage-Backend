using System.Text.Json;
using Fineage.Game.Skills;
using Fineage.Zone.Geo.ZoneTypes;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius <c>ConditionPlayerInsideZoneId</c> on a skill cast gate: the condition asks whether the caster stands
/// inside a loaded zone carrying that id (<c>ConditionPlayerInsideZoneId.java:41-53</c> →
/// <c>ZoneManager.getZones(creature)</c>, <c>ZoneManager.java:643-655</c>). Before the seam was removed the world
/// answered <c>player.InstanceId == zoneId</c> plus a test stub that always returned false, so a skill gated on
/// <c>insideZoneId</c> was refused everywhere — including inside its own allow-zone. This drives the production
/// condition path (<see cref="ZoneWorld.SkillCastConditionsMet"/>) against the real <c>data/zone-types.json</c>
/// registry, so the gate is proven where the game asks it, not by re-implementing the tree.
/// </summary>
[Trait("Category", "Integration")]
public sealed class InsideZoneSkillCastConditionTests
{
    /// <summary>Skill 2234 "Disrupting Arrow" carries <c>castCondition {op: player, insideZoneId: 2234}</c>.</summary>
    const int DisruptingArrow = 2234;

    /// <summary>ScriptZone 2234 <c>allow_s_disrupting_arrow</c>, an NPoly body around (-87943, -153213).</summary>
    const int ArrowZone = 2234;
    const int InsideX = -87_943, InsideY = -153_213, InsideZ = -9_000;

    /// <summary>The same X/Y far outside the polygon, in no zone row at all.</summary>
    const int OutsideX = -87_943, OutsideY = -140_000, OutsideZ = -9_000;

    /// <summary>Skill 2234's own gate: <c>&lt;player insideZoneId="2234"/&gt;</c>.</summary>
    static SkillDefinition ArrowTemplate() =>
        new(DisruptingArrow, "Disrupting Arrow", passive: false, operateType: "A1", targetType: "ONE",
            castRange: 900, reuseDelayMs: 30_000, abnormalTimeSeconds: 0, isDebuff: false,
            levels: [new SkillLevelData(1, mpConsume: 0, power: 2320)])
        {
            CastCondition = SkillCastCondition.Parse(
                JsonDocument.Parse("""{"op":"player","insideZoneId":2234}""").RootElement)!
        };

    [Fact]
    public void The_arrow_allow_zone_is_a_loaded_zone_row()
    {
        // Premise guard: the id the skill names exists in the datapack and covers the test point.
        Assert.True(ZoneTypeRegistry.SharedDefault.HasId(ArrowZone));
        Assert.True(ZoneTypeRegistry.SharedDefault.ContainsId(ArrowZone, InsideX, InsideY, InsideZ));
        Assert.False(ZoneTypeRegistry.SharedDefault.ContainsId(ArrowZone, OutsideX, OutsideY, OutsideZ));
    }

    [Fact]
    public async Task Cast_condition_passes_inside_its_allow_zone()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 25, x: InsideX, y: InsideY, z: InsideZ);

        bool met = kit.World.SkillCastConditionsMet(session, player, target: null, ArrowTemplate(), DisruptingArrow, out int? refusal);

        Assert.True(met, "insideZoneId 2234 must hold for a player standing in zone 2234");
        Assert.Null(refusal);
    }

    [Fact]
    public async Task Cast_condition_refuses_outside_the_zone()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 25, x: OutsideX, y: OutsideY, z: OutsideZ);

        bool met = kit.World.SkillCastConditionsMet(session, player, target: null, ArrowTemplate(), DisruptingArrow, out int? refusal);

        Assert.False(met);
        Assert.Null(refusal); // plain unsuitable terms (SysMsg 113), not the servitor refusal
    }
}
