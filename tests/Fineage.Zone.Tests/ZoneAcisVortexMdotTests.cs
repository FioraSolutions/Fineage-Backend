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
public sealed class ZoneAcisVortexMdotTests
{
    const int GremlinNpcId = 20_001;
    const int MobId = 9_402_001;
    /// <summary>Gremlin template MP is 40; five Fire Vortex ticks need headroom above 5×40.</summary>
    const int SufficientMdotMp = 500;
    const int DarkVortex = 1343;
    const int FireVortex = 1339;
    const int ArcaneChaos = 1338;

    [Fact]
    public async Task Dark_vortex_second_cast_deals_more_damage_after_debuff_lands()
    {
        var clock = new MutableClock();
        var bench = Bench(clock);
        var caster = await EnterCasterAsync(bench, DarkVortex);
        var mob = Mob(bench);
        mob.MaxHp = mob.CurHp = 50_000;

        int first = await CastVortexDamageAsync(bench, clock, caster, mob.ObjectId, DarkVortex);
        Assert.Contains(mob.Abnormals, a => a.Id == DarkVortex);
        caster.Player.SkillReuseUntilMs.Clear();
        int second = await CastVortexDamageAsync(bench, clock, caster, mob.ObjectId, DarkVortex);
        Assert.True(second > first, $"expected higher dark damage after debuff, first={first} second={second}");
    }

    [Fact]
    public async Task Mana_dot_first_tick_fires_after_period_not_immediately()
    {
        var clock = new MutableClock();
        var bench = Bench(clock);
        var caster = await EnterCasterAsync(bench, FireVortex);
        var mob = Mob(bench, mp: 500);
        await CastVortexDebuffAsync(bench, clock, caster, mob.ObjectId, FireVortex);
        int mp0 = mob.CurMp;

        Advance(clock, 500);
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(mp0, mob.CurMp);

        Advance(clock, 1_500);
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(mp0 - 40, mob.CurMp);
    }

    [Fact]
    public async Task Fire_vortex_drains_five_ticks_of_40_when_target_has_sufficient_mp()
    {
        Assert.True(SufficientMdotMp > 5 * 40);
        var clock = new MutableClock();
        var bench = Bench(clock);
        var caster = await EnterCasterAsync(bench, FireVortex);
        var mob = Mob(bench, mp: SufficientMdotMp);
        Assert.True(mob.MaxMp > 200);
        await CastVortexDebuffAsync(bench, clock, caster, mob.ObjectId, FireVortex);

        int expectedMp = SufficientMdotMp;
        for (int tick = 0; tick < 5; tick++)
        {
            Advance(clock, 2_000);
            await bench.World.RunAbnormalTickAsync(CancellationToken.None);
            expectedMp -= 40;
            Assert.Equal(expectedMp, mob.CurMp);
            Assert.Equal(4 - tick, FindAbnormal(mob, FireVortex).MdotTicksRemaining);
        }

        Assert.Equal(0, FindAbnormal(mob, FireVortex).MdotTicksRemaining);
    }

    [Fact]
    public async Task Mana_dot_with_low_mp_still_drains_to_zero_without_extra_penalty()
    {
        var clock = new MutableClock();
        var bench = Bench(clock);
        var caster = await EnterCasterAsync(bench, FireVortex);
        var mob = Mob(bench, mp: 50);
        await CastVortexDebuffAsync(bench, clock, caster, mob.ObjectId, FireVortex);

        Advance(clock, 2_000);
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(10, mob.CurMp);
        Advance(clock, 2_000);
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(0, mob.CurMp);
    }

    [Fact]
    public async Task Arcane_chaos_uses_10_ticks_of_72_every_3_seconds()
    {
        var mdots = SkillMdotCatalog.LoadDefault();
        Assert.True(mdots.TryGet(ArcaneChaos, out var row));
        Assert.Equal(10, row.TickCountAt(1));
        Assert.Equal(72, row.MpAt(1));
        Assert.Equal(3_000, row.PeriodMs);

        var clock = new MutableClock();
        var bench = Bench(clock);
        var caster = await EnterCasterAsync(bench, ArcaneChaos);
        var mob = Mob(bench, mp: 1_000);
        await CastVortexDebuffAsync(bench, clock, caster, mob.ObjectId, ArcaneChaos);

        Advance(clock, 2_999);
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(1_000, mob.CurMp);
        Advance(clock, 1);
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(1_000 - 72, mob.CurMp);
    }

    [Fact]
    public async Task Target_death_skips_mana_dot_ticks()
    {
        var clock = new MutableClock();
        var bench = Bench(clock);
        var caster = await EnterCasterAsync(bench, FireVortex);
        var mob = Mob(bench, mp: 500);
        await CastVortexDebuffAsync(bench, clock, caster, mob.ObjectId, FireVortex);
        mob.CurHp = 0;
        mob.Dead = true;

        Advance(clock, 2_000);
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(500, mob.CurMp);
    }

    [Fact]
    public async Task Early_dispel_stops_mana_dot()
    {
        var clock = new MutableClock();
        var bench = Bench(clock);
        var caster = await EnterCasterAsync(bench, FireVortex);
        var mob = Mob(bench, mp: 500);
        await CastVortexDebuffAsync(bench, clock, caster, mob.ObjectId, FireVortex);
        ZoneAbnormals.RemoveBySkillId(mob.Abnormals, FireVortex);

        Advance(clock, 2_000);
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(500, mob.CurMp);
    }

    [Fact]
    public async Task Recast_while_active_resets_mana_dot_tick_budget()
    {
        var clock = new MutableClock();
        var bench = Bench(clock);
        var caster = await EnterCasterAsync(bench, FireVortex);
        var mob = Mob(bench, mp: 500);
        await CastVortexDebuffAsync(bench, clock, caster, mob.ObjectId, FireVortex);

        Advance(clock, 2_000);
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(460, mob.CurMp);
        Assert.Equal(4, FindAbnormal(mob, FireVortex).MdotTicksRemaining);

        caster.Player.SkillReuseUntilMs.Clear();
        await CastVortexDebuffAsync(bench, clock, caster, mob.ObjectId, FireVortex);
        var ab = FindAbnormal(mob, FireVortex);
        Assert.Equal(5, ab.MdotTicksRemaining);

        Advance(clock, 2_000);
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(420, mob.CurMp);
    }

    [Fact]
    public async Task Relog_restores_mana_dot_tick_state()
    {
        var clock = new MutableClock();
        var bench = Bench(clock);
        var me = await bench.EnterAsync(account: "mdot", name: "MdotHero", level: 76);
        me.Player.MaxMp = me.Player.CurMp = 2_000;
        var template = bench.Game.Skills.Require(FireVortex);
        Assert.True(template.TryLevelData(1, out var level));
        Assert.True(bench.World.ApplyAbnormalFromSkill(template, level, me.Player, force: true));

        Advance(clock, 2_000);
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(4, FindAbnormal(me.Player, FireVortex).MdotTicksRemaining);

        await bench.World.LeaveAsync(me.Session, CancellationToken.None);
        var stored = bench.Store.FindById("mdot", me.Session.ObjectId)!.Effects;
        Assert.NotNull(stored);
        var row = Assert.Single(stored!.Where(e => e.SkillId == FireVortex));
        Assert.Equal(4, row.MdotTicksRemaining);

        var again = await bench.EnterAsync(account: "mdot", name: "MdotHero", level: 76);
        var restored = FindAbnormal(again.Player, FireVortex);
        Assert.Equal(4, restored.MdotTicksRemaining);
        int mpBefore = again.Player.CurMp;

        Advance(clock, (int)Math.Max(1, restored.NextDotAtUnixMs - bench.Now().ToUnixTimeMilliseconds() + 1));
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(mpBefore - 40, again.Player.CurMp);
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
                ["vortex-mdot"] = new("vortex-mdot", true, npcs)
            }),
            mapId: "vortex-mdot",
            geo: GeoEngine.Empty,
            combatRandom: new AlwaysLandRandom());
    }

    static async Task<BenchPlayer> EnterCasterAsync(WorldBench bench, int skillId)
    {
        var caster = await bench.EnterAsync(
            classId: HumanClasses.Mystic,
            level: 76,
            x: NetTestKit.ElfX,
            y: NetTestKit.ElfY,
            z: NetTestKit.ElfZ);
        caster.Player.KnownSkills[skillId] = 1;
        caster.Player.MaxMp = caster.Player.CurMp = 2_000;
        return caster;
    }

    static ZoneEntity Mob(WorldBench bench, int mp = 500)
    {
        Assert.True(bench.World.TryGetEntityById(MobId, out var mob));
        mob.MaxMp = mob.CurMp = mp;
        return mob;
    }

    static async Task<int> CastVortexDamageAsync(
        WorldBench bench, MutableClock clock, BenchPlayer caster, int targetId, int skillId)
    {
        Assert.True(bench.World.TryGetEntityById(targetId, out var target));
        int hpBefore = target.CurHp;
        await CastVortexDebuffAsync(bench, clock, caster, targetId, skillId);
        Assert.True(bench.World.TryGetEntityById(targetId, out target));
        return hpBefore - target.CurHp;
    }

    static async Task CastVortexDebuffAsync(
        WorldBench bench, MutableClock clock, BenchPlayer caster, int targetId, int skillId)
    {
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