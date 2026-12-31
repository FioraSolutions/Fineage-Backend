using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

[Trait("Category", "Integration")]
public sealed class ZoneAcisDrainTests
{
    const int MobId = 9_401_801;
    const int DrainHealth = 70;
    const int DarkVortex = 1343;
    const int LifeScavenge = 46;

    [Fact]
    public void ApplyAcisDrainHeal_monster_target_ignores_cp_on_drain_base()
    {
        var (kit, player, mob) = Bench();
        mob.MaxCp = mob.CurCp = 500;
        mob.MaxHp = mob.CurHp = 20_000;
        player.CurHp = 1;
        player.MaxHp = 10_000;

        kit.World.ApplyAcisDrainHeal(player, mob, rolledDamage: 100, DrainHealth, skillLevel: 1);

        Assert.Equal(1 + (int)Math.Floor(0.2 * 100), player.CurHp);
    }

    [Theory]
    [InlineData(50, 80, 0)]
    [InlineData(120, 80, 40)]
    public void ApplyAcisDrainHeal_playable_target_subtracts_cp_from_rolled_damage(
        int rolledDamage, int targetCp, int expectedDrainBase)
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled);
        var (attackerSession, attacker) = kit.EnterAsync(classId: 13, race: 0, level: 40).GetAwaiter().GetResult();
        var defender = kit.Create(classId: 25, race: 0, level: 40);
        var (_, victim) = kit.EnterAsync(defender).GetAwaiter().GetResult();
        victim.MaxCp = victim.CurCp = targetCp;
        victim.MaxHp = victim.CurHp = 20_000;
        attacker.CurHp = 10;
        attacker.MaxHp = 10_000;

        kit.World.ApplyAcisDrainHeal(attacker, victim, rolledDamage, DrainHealth, skillLevel: 1);

        Assert.Equal(10 + (int)Math.Floor(0.2 * expectedDrainBase), attacker.CurHp);
    }

    [Fact]
    public void ApplyAcisDrainHeal_caps_drain_base_at_target_remaining_hp()
    {
        var (kit, player, mob) = Bench();
        mob.MaxCp = mob.CurCp = 0;
        mob.MaxHp = mob.CurHp = 150;
        player.CurHp = 1;
        player.MaxHp = 10_000;

        kit.World.ApplyAcisDrainHeal(player, mob, rolledDamage: 200, DrainHealth, skillLevel: 1);

        Assert.Equal(1 + (int)Math.Floor(0.2 * 150), player.CurHp);
    }

    [Fact]
    public void ApplyAcisDrainHeal_skill_1343_uses_absorb_part_0_4_without_target_cp()
    {
        var (kit, player, mob) = Bench();
        mob.MaxCp = mob.CurCp = 0;
        mob.MaxHp = mob.CurHp = 20_000;
        player.CurHp = 100;
        player.MaxHp = 10_000;

        kit.World.ApplyAcisDrainHeal(player, mob, rolledDamage: 500, DarkVortex, skillLevel: 1);

        Assert.True(kit.Game.Skills.Require(DarkVortex).TryLevelData(1, out var dark));
        Assert.Equal(0.4, dark.AbsorbPart);
        Assert.Equal(100 + (int)Math.Floor(0.4 * 500), player.CurHp);
    }

    [Fact]
    public void ApplyAcisDrainHeal_skill_70_with_zero_cp_uses_absorb_part_0_2()
    {
        var (kit, player, mob) = Bench();
        mob.MaxCp = mob.CurCp = 0;
        mob.MaxHp = mob.CurHp = 20_000;
        player.CurHp = 50;
        player.MaxHp = 10_000;

        kit.World.ApplyAcisDrainHeal(player, mob, rolledDamage: 300, DrainHealth, skillLevel: 1);

        Assert.Equal(50 + (int)Math.Floor(0.2 * 300), player.CurHp);
    }

    [Fact]
    public void ApplyAcisDrainHeal_includes_absorbAbs_when_absorbPart_is_zero()
    {
        var (kit, player, mob) = Bench();
        mob.MaxCp = mob.CurCp = 0;
        mob.MaxHp = mob.CurHp = 500;
        player.CurHp = 1;
        player.MaxHp = 5000;

        kit.World.ApplyAcisDrainHeal(player, mob, rolledDamage: 999, LifeScavenge, skillLevel: 1);

        Assert.True(kit.Game.Skills.Require(LifeScavenge).TryLevelData(1, out var row));
        Assert.Equal(0, row.AbsorbPart);
        Assert.Equal(105, row.AbsorbAbs);
        Assert.Equal(1 + 105, player.CurHp);
    }

    static (NetTestKit Kit, ZoneEntity Player, ZoneEntity Mob) Bench()
    {
        var npcs = new List<SpawnNpcDefinition>
        {
            new(MobId, 90000 + 1801, "Gremlin",
                NetTestKit.ElfX + 40, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true)
        };
        var kit = new NetTestKit(
            LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["drain"] = new("drain", true, npcs)
            }),
            "drain",
            geo: GeoEngine.Empty,
            combatRandom: new FixedRoll());
        var (_, player) = kit.EnterAsync(classId: 13, race: 0, level: 40).GetAwaiter().GetResult();
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        return (kit, player, mob);
    }

    sealed class FixedRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0d;
    }
}