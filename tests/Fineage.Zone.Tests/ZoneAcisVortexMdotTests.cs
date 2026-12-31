using Fineage.Accounts;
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
    const int MobId = 9_402_001;
    const int DarkVortex = 1343;
    const int FireVortex = 1339;
    const int ArcaneChaos = 1338;

    [Fact]
    public void Dark_vortex_subDiv_increases_dark_magic_damage_on_target()
    {
        var (kit, caster, target) = Bench();
        int before = kit.World.TestRollSkillCombatDamage(caster, target, DarkVortex, 1);
        Assert.True(kit.Game.Skills.Require(DarkVortex).TryLevelData(1, out var level));
        Assert.True(kit.World.ApplyAbnormalFromSkill(kit.Game.Skills.Require(DarkVortex), level, target, force: true));
        int after = kit.World.TestRollSkillCombatDamage(caster, target, DarkVortex, 1);
        Assert.True(after > before, $"expected more dark damage after debuff, before={before} after={after}");
    }

    [Fact]
    public void Mana_dot_first_tick_fires_after_period_not_immediately()
    {
        var (kit, _, mob) = Bench(mp: 500);
        long t0 = kit.Now.ToUnixTimeMilliseconds();
        ApplyVortex(kit, FireVortex, mob);
        int mp0 = mob.CurMp;
        kit.World.AdvanceMdotDamage(mob, t0 + 500);
        Assert.Equal(mp0, mob.CurMp);
        kit.World.AdvanceMdotDamage(mob, t0 + 2_000);
        Assert.Equal(mp0 - 40, mob.CurMp);
    }

    [Fact]
    public void Fire_vortex_drains_five_ticks_of_40_when_target_has_sufficient_mp()
    {
        var (kit, _, mob) = Bench(mp: 500);
        long t0 = kit.Now.ToUnixTimeMilliseconds();
        ApplyVortex(kit, FireVortex, mob);
        for (int i = 1; i <= 5; i++)
            kit.World.AdvanceMdotDamage(mob, t0 + i * 2_000);
        Assert.Equal(500 - 5 * 40, mob.CurMp);
        Assert.Equal(0, FindAbnormal(mob, FireVortex).MdotTicksRemaining);
    }

    [Fact]
    public void Mana_dot_with_low_mp_still_drains_to_zero_without_extra_penalty()
    {
        var (kit, _, mob) = Bench(mp: 50);
        long t0 = kit.Now.ToUnixTimeMilliseconds();
        ApplyVortex(kit, FireVortex, mob);
        kit.World.AdvanceMdotDamage(mob, t0 + 2_000);
        Assert.Equal(10, mob.CurMp);
        kit.World.AdvanceMdotDamage(mob, t0 + 4_000);
        Assert.Equal(0, mob.CurMp);
    }

    [Fact]
    public void Arcane_chaos_uses_10_ticks_of_72_every_3_seconds()
    {
        var mdots = SkillMdotCatalog.LoadDefault();
        Assert.True(mdots.TryGet(ArcaneChaos, out var row));
        Assert.Equal(10, row.TickCountAt(1));
        Assert.Equal(72, row.MpAt(1));
        Assert.Equal(3_000, row.PeriodMs);

        var (kit, _, mob) = Bench(mp: 1_000);
        long t0 = kit.Now.ToUnixTimeMilliseconds();
        ApplyVortex(kit, ArcaneChaos, mob);
        kit.World.AdvanceMdotDamage(mob, t0 + 2_999);
        Assert.Equal(1_000, mob.CurMp);
        kit.World.AdvanceMdotDamage(mob, t0 + 3_000);
        Assert.Equal(1_000 - 72, mob.CurMp);
    }

    [Fact]
    public void Target_death_skips_mana_dot_ticks()
    {
        var (kit, _, mob) = Bench(mp: 500);
        long t0 = kit.Now.ToUnixTimeMilliseconds();
        ApplyVortex(kit, FireVortex, mob);
        mob.CurHp = 0;
        mob.Dead = true;
        kit.World.AdvanceMdotDamage(mob, t0 + 2_000);
        Assert.Equal(500, mob.CurMp);
    }

    [Fact]
    public void Early_dispel_stops_mana_dot()
    {
        var (kit, _, mob) = Bench(mp: 500);
        long t0 = kit.Now.ToUnixTimeMilliseconds();
        ApplyVortex(kit, FireVortex, mob);
        ZoneAbnormals.RemoveBySkillId(mob.Abnormals, FireVortex);
        kit.World.AdvanceMdotDamage(mob, t0 + 2_000);
        Assert.Equal(500, mob.CurMp);
    }

    [Fact]
    public void Recast_while_active_resets_mana_dot_tick_budget()
    {
        var (kit, _, mob) = Bench(mp: 500);
        long t0 = kit.Now.ToUnixTimeMilliseconds();
        ApplyVortex(kit, FireVortex, mob);
        kit.World.AdvanceMdotDamage(mob, t0 + 2_000);
        Assert.Equal(460, mob.CurMp);
        Assert.Equal(4, FindAbnormal(mob, FireVortex).MdotTicksRemaining);
        kit.Now = DateTimeOffset.FromUnixTimeMilliseconds(t0 + 2_500);
        ApplyVortex(kit, FireVortex, mob);
        var ab = FindAbnormal(mob, FireVortex);
        Assert.Equal(5, ab.MdotTicksRemaining);
        kit.World.AdvanceMdotDamage(mob, t0 + 4_500);
        Assert.Equal(420, mob.CurMp);
    }

    [Fact]
    public void Relog_restores_mana_dot_tick_state()
    {
        var kit = CreateKit();
        var (session, player) = kit.EnterAsync(classId: 13, race: 0, level: 40).GetAwaiter().GetResult();
        long t0 = kit.Now.ToUnixTimeMilliseconds();
        var template = kit.Game.Skills.Require(FireVortex);
        template.TryLevelData(1, out var level);
        kit.World.ApplyAbnormalFromSkill(template, level, player, force: true);
        kit.World.AdvanceMdotDamage(player, t0 + 2_000);
        Assert.Equal(4, FindAbnormal(player, FireVortex).MdotTicksRemaining);

        kit.World.TestPersistEffects(session, player);
        var stored = kit.Store.FindById(session.Account, session.ObjectId)?.Effects;
        Assert.NotNull(stored);
        var row = Assert.Single(stored!.Where(e => e.SkillId == FireVortex));
        Assert.Equal(4, row.MdotTicksRemaining);

        player.Abnormals.Clear();
        kit.World.TestRestoreEffects(player, stored);
        var restored = FindAbnormal(player, FireVortex);
        Assert.Equal(4, restored.MdotTicksRemaining);
        int mpBefore = player.CurMp;
        kit.World.AdvanceMdotDamage(player, restored.NextDotAtUnixMs + 1);
        Assert.Equal(mpBefore - 40, player.CurMp);
    }

    static void ApplyVortex(NetTestKit kit, int skillId, ZoneEntity target)
    {
        var template = kit.Game.Skills.Require(skillId);
        Assert.True(template.TryLevelData(1, out var level));
        Assert.True(kit.World.ApplyAbnormalFromSkill(template, level, target, force: true));
    }

    static ZoneAbnormalEntry FindAbnormal(ZoneEntity entity, int skillId)
    {
        var ab = entity.Abnormals.FirstOrDefault(a => a.Id == skillId);
        Assert.NotNull(ab);
        return ab!;
    }

    static (NetTestKit Kit, ZoneEntity Player, ZoneEntity Mob) Bench(int mp = 500)
    {
        var kit = CreateKit();
        var (_, player) = kit.EnterAsync(classId: 13, race: 0, level: 40).GetAwaiter().GetResult();
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.MaxMp = mob.CurMp = mp;
        player.MaxMp = player.CurMp = 2_000;
        return (kit, player, mob);
    }

    static NetTestKit CreateKit()
    {
        var npcs = new List<SpawnNpcDefinition>
        {
            new(MobId, 90000 + 2001, "Gremlin",
                NetTestKit.ElfX + 40, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true)
        };
        return new NetTestKit(
            LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["vortex-mdot"] = new("vortex-mdot", true, npcs)
            }),
            "vortex-mdot",
            geo: GeoEngine.Empty,
            combatRandom: new FixedRoll());
    }

    sealed class FixedRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0d;
    }
}