using System;
using System.Linq;
using System.Threading;
using Fineage.Accounts;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// A damage skill's outcome rides on MagicSkillLaunched (Fineage extension): Mobius rolls the skill in
/// <c>onMagicHitTimer</c> at the same hitTime the launch goes out, and the client presents the row at the skill clip's
/// AnimNotify_AttackShot (or the skill arrow's arrival) exactly like an Attack row.
/// </summary>
public sealed class SkillHitRowsOnLaunchedTests
{
    const int PowerStrike = 3;
    const int SquiresSword = 2369;

    static WorldBench Bench() => new(
        LoadTestCombatSettings.Disabled,
        clock: () => DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000),
        spawns: Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(),
        mapId: null,
        combatRandom: new Random(7));

    async Task<(WorldBench Bench, BenchPlayer Actor, ZoneEntity Caster, ZoneEntity Gremlin)> CastPowerStrikeAsync(bool soulshot)
    {
        var bench = Bench();
        var home = TalkingIsland.Gremlins[0];
        BenchPlayer actor = await bench.EnterAsync("skillrows", "Slayer", classId: HumanClasses.Fighter, level: 5,
            x: home.X, y: home.Y, z: home.Z);
        Assert.True(bench.World.TryGetLivePlayer(actor.Session, out var caster));
        caster.KnownSkills[PowerStrike] = 1;
        caster.Inventory!.Equip(caster.Inventory.Add(SquiresSword));
        int gremlinId = bench.World.NpcInfoByTemplateForTests(TalkingIsland.GremlinNpcId).ObjectId;
        Assert.True(bench.World.TryGetEntityById(gremlinId, out var gremlin));
        Assert.Null(await bench.World.TryMoveAsync(actor.Session, gremlin.X, gremlin.Y, gremlin.Z, CancellationToken.None));
        Assert.Null(await bench.World.TrySelectTargetAsync(actor.Session, gremlinId, CancellationToken.None));
        caster.CurMp = caster.MaxMp;
        caster.SoulshotCharged = soulshot;
        gremlin.MaxHp = 50_000;
        gremlin.CurHp = 50_000;
        bench.Rec.Calls.Clear();
        Assert.Null(await bench.World.TrySkillUseAsync(actor.Session, PowerStrike, gremlinId, CancellationToken.None));
        await bench.World.CompleteCastForTestAsync(actor.Session);
        return (bench, actor, caster, gremlin);
    }

    static SkillHitRow LaunchedRow(WorldBench bench, int skillId)
    {
        var launched = bench.Rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillLaunched))
            .Single(a => (int)a[2]! == skillId);
        var hits = Assert.IsType<SkillHitRow[]>(launched[5]);
        return Assert.Single(hits);
    }

    [Fact]
    public async Task Power_strike_launch_carries_the_target_row_that_matches_the_hp_drop()
    {
        var (bench, _, _, gremlin) = await CastPowerStrikeAsync(soulshot: false);

        var row = LaunchedRow(bench, PowerStrike);
        Assert.Equal(gremlin.ObjectId, row.TargetObjectId);
        Assert.Equal(50_000 - gremlin.CurHp, row.Damage);
        Assert.Equal(row.Damage > 0, ZoneCombat.HitLanded(row.Flags));
        Assert.Equal(0, row.Flags & ZoneCombat.HitFlagSoulshot);
    }

    [Fact]
    public async Task Charged_soulshot_is_flagged_on_the_skill_row_and_spent()
    {
        var (bench, _, caster, _) = await CastPowerStrikeAsync(soulshot: true);

        var row = LaunchedRow(bench, PowerStrike);
        Assert.NotEqual(0, row.Flags & ZoneCombat.HitFlagSoulshot);
        Assert.False(caster.SoulshotCharged);
    }
}
