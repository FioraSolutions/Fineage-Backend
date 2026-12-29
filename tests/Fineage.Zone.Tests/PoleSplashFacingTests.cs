using Fineage.Game;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Pole splash arc (<see cref="ZoneCombat.IsFacing"/>) and #1539 stacked-target parity.</summary>
public sealed class PoleSplashFacingTests
{
    const int Warlord = 3;
    const int GreatSpear = 16;
    const int MobFront = 9_531_001;
    const int MobBehind = 9_531_004;

    static int HeadingDegrees(double degrees) => (int)(degrees * 182.044444444);

    static (int X, int Y) PointAtDegrees(double degrees, int radius = 100)
    {
        double rad = degrees * Math.PI / 180.0;
        return ((int)Math.Round(Math.Cos(rad) * radius), (int)Math.Round(Math.Sin(rad) * radius));
    }

    [Fact]
    public void IsFacing_wraps_350_heading_to_10_target_and_reverse()
    {
        int heading350 = HeadingDegrees(350);
        var (tx, ty) = PointAtDegrees(10);
        Assert.True(ZoneCombat.IsFacing(0, 0, tx, ty, heading350, ZoneCombat.DefaultPowerAttackAngle));

        int heading10 = HeadingDegrees(10);
        var (bx, by) = PointAtDegrees(350);
        Assert.True(ZoneCombat.IsFacing(0, 0, bx, by, heading10, ZoneCombat.DefaultPowerAttackAngle));
    }

    [Fact]
    public void IsFacing_boundary_60_degrees_in_arc_61_out()
    {
        int heading = HeadingDegrees(0);
        var (hitX, hitY) = PointAtDegrees(60, 200);
        var (missX, missY) = PointAtDegrees(61, 200);
        Assert.True(ZoneCombat.IsFacing(0, 0, hitX, hitY, heading, ZoneCombat.DefaultPowerAttackAngle));
        Assert.False(ZoneCombat.IsFacing(0, 0, missX, missY, heading, ZoneCombat.DefaultPowerAttackAngle));
    }

    [Fact]
    public void IsFacing_zero_distance_is_in_arc_even_when_heading_not_east()
    {
        int headingSouth = HeadingDegrees(270);
        Assert.True(ZoneCombat.IsFacing(50, 50, 50, 50, headingSouth, ZoneCombat.DefaultPowerAttackAngle));
        Assert.Equal(0, ZoneCombat.FacingAngleDiffDegrees(50, 50, 50, 50, headingSouth));
    }

    [Fact]
    public void Positional_isBehind_and_isInFrontOf_unchanged_after_facing_helper()
    {
        int h = ZoneCombat.HeadingFrom(0, 0, 0, -100);
        Assert.True(ZoneCombat.IsBehind(0, 100, 0, 0, h));
        Assert.False(ZoneCombat.IsInFrontOf(0, 100, 0, 0, h));
        Assert.True(ZoneCombat.IsBehind(-100, -2, 0, 0, HeadingDegrees(359)));
    }

    [Fact]
    public async Task Player_stats_default_power_attack_angle_is_acis_120()
    {
        var (kit, _, player) = await EnterPoleWarlordAsync();
        Assert.Equal(ZoneCombat.DefaultPowerAttackAngle, kit.World.PlayerStats(player).PowerAttackAngle);
    }

    sealed class AlwaysRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0d;
    }

    static NetTestKit PoleKit()
    {
        int px = NetTestKit.ElfX;
        int py = NetTestKit.ElfY;
        int pz = NetTestKit.ElfZ;
        var npcs = new List<SpawnNpcDefinition>
        {
            new(MobFront, 90000 + 5311, "Front", px + 50, py, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true)
        };
        return new NetTestKit(
            LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["pole1539"] = new("pole1539", true, npcs)
            }),
            "pole1539",
            geo: GeoEngine.Empty,
            combatRandom: new AlwaysRoll());
    }

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player)> EnterPoleWarlordAsync()
    {
        var kit = PoleKit();
        var (session, player) = await kit.EnterAsync(classId: Warlord, race: 0, level: 60);
        player.Inventory!.Equip(player.Inventory.Add(GreatSpear));
        kit.World.RefreshGearSkills(player);
        if (kit.World.TryGetEntityById(MobFront, out var front))
            front!.MaxHp = front.CurHp = 80_000;
        return (kit, session, player);
    }

    [Fact]
    public async Task Pole_splash_hits_extra_mob_co_located_with_player_tile()
    {
        var (kit, session, player) = await EnterPoleWarlordAsync();
        var onPlayer = kit.World.SpawnMonsterAt(20001, player.X, player.Y, player.Z);
        onPlayer.MaxHp = onPlayer.CurHp = 80_000;
        kit.World.EnterAoi(onPlayer.ObjectId, player.X, player.Y);
        int hpBefore = onPlayer.CurHp;

        session.SelectedTargetId = MobFront;
        Assert.Null(await kit.World.TryAttackAsync(session, MobFront, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(2);
        await kit.World.RunCombatTickAsync(CancellationToken.None);

        Assert.True(onPlayer.CurHp < hpBefore, "co-located splash mob should take damage (#1539)");
    }

    [Fact]
    public async Task Pole_swing_splashes_mobs_stacked_on_primary_tile()
    {
        var (kit, session, _) = await EnterPoleWarlordAsync();
        Assert.True(kit.World.TryGetEntityById(MobFront, out var primary));
        int mx = primary!.X;
        int my = primary.Y;
        int mz = primary.Z;
        var stack2 = kit.World.SpawnMonsterAt(20001, mx, my, mz);
        stack2.MaxHp = stack2.CurHp = 80_000;
        kit.World.EnterAoi(stack2.ObjectId, mx, my);
        int hp2 = stack2.CurHp;

        session.SelectedTargetId = MobFront;
        Assert.Null(await kit.World.TryAttackAsync(session, MobFront, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(2);
        await kit.World.RunCombatTickAsync(CancellationToken.None);

        Assert.True(stack2.CurHp < hp2, "mob on primary tile should still splash");
    }

    [Fact]
    public async Task Pole_splash_respects_atk_count_max_extra_cap()
    {
        var (kit, session, player) = await EnterPoleWarlordAsync();
        int splashCap = kit.World.PlayerStats(player).AtkCountMax - 1;
        Assert.True(splashCap >= 2, "pole gear should grant multi-hit splash");

        Assert.True(kit.World.TryGetEntityById(MobFront, out var primary));
        int mx = primary!.X;
        int py = primary.Y;
        int pz = primary.Z;

        var extras = new List<ZoneEntity>();
        for (int i = 0; i < splashCap + 2; i++)
        {
            var mob = kit.World.SpawnMonsterAt(20001, mx, py, pz);
            mob.MaxHp = mob.CurHp = 80_000;
            kit.World.EnterAoi(mob.ObjectId, mx, py);
            extras.Add(mob);
        }

        var startHp = extras.ToDictionary(m => m.ObjectId, m => m.CurHp);

        session.SelectedTargetId = MobFront;
        Assert.Null(await kit.World.TryAttackAsync(session, MobFront, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(2);
        await kit.World.RunCombatTickAsync(CancellationToken.None);

        int damaged = extras.Count(m => m.CurHp < startHp[m.ObjectId]);
        Assert.Equal(splashCap, damaged);
    }

    [Fact]
    public async Task Pole_swing_skips_mob_behind_attacker_arc()
    {
        int px = NetTestKit.ElfX;
        int py = NetTestKit.ElfY;
        int pz = NetTestKit.ElfZ;
        var npcs = new List<SpawnNpcDefinition>
        {
            new(MobFront, 90000 + 5311, "Front", px + 50, py, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true),
            new(MobBehind, 90000 + 5314, "Behind", px - 50, py, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true)
        };
        var kit = new NetTestKit(
            LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { ["polebehind"] = new("polebehind", true, npcs) }),
            "polebehind",
            geo: GeoEngine.Empty,
            combatRandom: new AlwaysRoll());
        var (session, player) = await kit.EnterAsync(classId: Warlord, race: 0, level: 60);
        player.Inventory!.Equip(player.Inventory.Add(GreatSpear));
        kit.World.RefreshGearSkills(player);
        int hpBehind = kit.World.TryGetEntityById(MobBehind, out var behind) ? behind!.CurHp : 0;

        Assert.Null(await kit.World.TryAttackAsync(session, MobFront, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(2);
        await kit.World.RunCombatTickAsync(CancellationToken.None);

        Assert.Equal(hpBehind, behind!.CurHp);
    }
}