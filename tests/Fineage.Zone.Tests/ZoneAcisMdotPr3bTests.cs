using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

[Trait("Category", "Integration")]
public sealed class ZoneAcisMdotPr3bTests
{
    const int AuraSink = 1102;
    const int SealOfGloom = 1210;
    const int GremlinNpcId = 20_001;
    const int MobId = 9_403_101;

    [Fact]
    public async Task Aura_sink_level1_mdot_drains_12_mp_after_3_seconds()
    {
        var clock = new MutableClock();
        var bench = Bench(clock);
        var caster = await EnterCasterAsync(bench);
        var mob = Mob(bench, mp: 800);
        await CastDebuffAsync(bench, clock, caster, mob.ObjectId, AuraSink, level: 1);

        Assert.Contains(mob.Abnormals, a => a.Id == AuraSink);
        int mp0 = mob.CurMp;
        Advance(clock, 3000);
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(mp0 - 12, mob.CurMp);
        Assert.Equal(9, FindAbnormal(mob, AuraSink).MdotTicksRemaining);
    }

    [Fact]
    public async Task Seal_of_gloom_level1_mdot_drains_21_mp_after_3_seconds()
    {
        var clock = new MutableClock();
        var bench = Bench(clock);
        var caster = await EnterCasterAsync(bench, SealOfGloom);
        var mob = Mob(bench, mp: 800);
        await CastDebuffAsync(bench, clock, caster, mob.ObjectId, SealOfGloom, level: 1);

        int mp0 = mob.CurMp;
        Advance(clock, 3000);
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(mp0 - 21, mob.CurMp);
    }

    [Fact]
    public async Task Aura_sink_instant_mp_uses_calc_mana_dam_not_flat_power()
    {
        var clock = new MutableClock();
        var bench = Bench(clock);
        var caster = await EnterCasterAsync(bench);
        var mob = Mob(bench, mp: 800, maxMp: 970);
        Assert.True(bench.Game.Skills.Require(AuraSink).TryLevelData(1, out var level));
        Assert.Equal(16, level.Power);

        int mpBefore = mob.CurMp;
        await CastDebuffAsync(bench, clock, caster, mob.ObjectId, AuraSink, level: 1);
        int burned = mpBefore - mob.CurMp;
        Assert.True(burned > 16, $"expected calcManaDam > flat power 16, burned={burned}");
        Assert.True(burned < mpBefore);
    }

    static WorldBench Bench(MutableClock clock)
    {
        var npcs = new List<SpawnNpcDefinition>
        {
            new(MobId, GremlinNpcId, "Gremlin",
                NetTestKit.ElfX + 40, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true)
        };
        return new WorldBench(
            LoadTestCombatSettings.Disabled,
            clock: () => DateTimeOffset.FromUnixTimeMilliseconds(Volatile.Read(ref clock.NowMs)),
            spawns: SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["mdot-pr3b"] = new("mdot-pr3b", true, npcs)
            }),
            mapId: "mdot-pr3b",
            geo: GeoEngine.Empty,
            combatRandom: new AlwaysLandRandom());
    }

    static async Task<BenchPlayer> EnterCasterAsync(WorldBench bench, int skillId = AuraSink, int skillLevel = 1)
    {
        var caster = await bench.EnterAsync(
            classId: HumanClasses.Mystic,
            level: 76,
            x: NetTestKit.ElfX,
            y: NetTestKit.ElfY,
            z: NetTestKit.ElfZ);
        caster.Player.KnownSkills[skillId] = skillLevel;
        caster.Player.MaxMp = caster.Player.CurMp = 2_000;
        return caster;
    }

    static ZoneEntity Mob(WorldBench bench, int mp, int maxMp = 0)
    {
        Assert.True(bench.World.TryGetEntityById(MobId, out var mob));
        mob.MaxMp = maxMp > 0 ? maxMp : mp;
        mob.CurMp = mp;
        return mob;
    }

    static async Task CastDebuffAsync(
        WorldBench bench, MutableClock clock, BenchPlayer caster, int targetId, int skillId, int level)
    {
        caster.Player.KnownSkills[skillId] = level;
        Assert.Null(await bench.World.TrySelectTargetAsync(caster.Session, targetId, CancellationToken.None));
        Assert.Null(await bench.World.TrySkillUseAsync(caster.Session, skillId, targetId, CancellationToken.None));
        Assert.NotNull(caster.Player.PendingHit);
        Advance(clock, 10_000);
        await bench.World.RunCombatTickAsync(CancellationToken.None);
    }

    static void Advance(MutableClock clock, int milliseconds) =>
        Interlocked.Add(ref clock.NowMs, milliseconds);

    static ZoneAbnormalEntry FindAbnormal(ZoneEntity entity, int skillId)
    {
        var ab = entity.Abnormals.FirstOrDefault(a => a.Id == skillId);
        Assert.NotNull(ab);
        return ab!;
    }

    sealed class MutableClock
    {
        public long NowMs = 1_800_000_000_000;
    }

    sealed class AlwaysLandRandom : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0d;
    }
}