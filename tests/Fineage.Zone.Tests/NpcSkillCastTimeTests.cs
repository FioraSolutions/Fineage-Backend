using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Geo;
using Fineage.Zone.Npcs;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1276 round 5 (review r3 remarks 1/4/6): an NPC attack skill takes hit AND cool of the rank it casts from the skills.json
/// template, through the one formula, not a first-rank scalar from skill-combat.json. Ranks chosen where Mobius tables change:
/// NPC Windstrike 4001 (magic, #hitTime 4000 for ranks 1-7, 1000 for 8-12) and Soul Breaker 281 (physical, hit 1360/cool 440
/// up to rank 20, then 1409/391). Red before: the NPC cast used combat.HitTimeMs/CoolTimeMs (rank 1) for every rank.
/// </summary>
public sealed class NpcSkillCastTimeTests
{
    const int AntPatrol = 20084;
    const int MobObjectId = 9_000_300;

    sealed class AlwaysRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0d;
    }

    [Theory]
    [InlineData(4001, 10, 1000, 0, true)]  // NPC Windstrike rank 10: hit 1000 (rank 1 is 4000), magic: Cspd-scaled
    [InlineData(281, 30, 1409, 391, true)]  // Soul Breaker rank 30: hit 1409 + cool 391 (rank 1 is 1360 + 440), physical: Pspd
    public async Task Npc_attack_skill_cast_takes_hit_and_cool_of_its_rank_from_skills_json(
        int skillId, int level, int hit, int cool, bool scaled)
    {
        var template = NpcCatalog.LoadDefault().Get(AntPatrol) with
        {
            AiSkills = [new NpcAiSkill(skillId, level)],
            MinSkillChance = 100,
            MaxSkillChance = 100
        };
        var row = SpawnCatalog.FromTemplate(MobObjectId, template, 20_000, 20_000, -3400, heading: 0);
        var kit = new NetTestKit(
        loadTestCombat: LoadTestCombatSettings.Disabled,
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["npccast"] = new("npccast", true, [row])
        }),
        "npccast",
        geo: GeoEngine.Empty,
        combatRandom: new AlwaysRoll()
);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.True(kit.World.TryGetEntityById(MobObjectId, out var mob));

        // the data under test: skills.json carries this rank's Mobius values
        var def = TestCatalogs.Game.Skills.Require(skillId);
        Assert.Equal(hit, def.HitTimeMsAt(level));
        Assert.Equal(cool, def.CoolTimeMsAt(level));

        var (session, victim) = await kit.EnterAsync();
        victim.X = mob.X - 30;
        victim.Y = mob.Y;
        victim.Z = mob.Z;
        victim.MaxHp = victim.CurHp = 50_000;
        session.X = victim.X;
        session.Y = victim.Y;
        session.Z = victim.Z;
        mob.CurMp = mob.MaxMp = 10_000;
        mob.Heading = 32_768;
        kit.World.SetAggroTarget(mob, victim.ObjectId);
        mob.NextMobAttackMs = 0;

        rec.Calls.Clear();
        kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + 100);
        long castAt = kit.Now.ToUnixTimeMilliseconds();
        await kit.World.RunCombatTickAsync(CancellationToken.None);

        var use = rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse))
            .Select(c => Assert.IsType<MagicSkillUseMsg>(c[1]))
            .Single(m => m.SkillId == skillId && m.CasterObjectId == MobObjectId);
        Assert.Equal(level, use.SkillLevel);
        if (scaled)
        {
            // hit and hit+cool scaled together (Creature.java:1809-1815): cast * hit == hitMs * (hit + cool) within truncation
            Assert.InRange(Math.Abs((long)use.CastTimeMs * hit - (long)use.HitTimeMs * (hit + cool)), 0, hit + cool);
        }
        else
        {
            Assert.Equal(hit, use.HitTimeMs);
            Assert.Equal(hit + cool, use.CastTimeMs);
        }
        Assert.InRange(mob.CastingUntilMs - use.CastTimeMs, castAt - 1_000, castAt + 1_000);
    }
}
