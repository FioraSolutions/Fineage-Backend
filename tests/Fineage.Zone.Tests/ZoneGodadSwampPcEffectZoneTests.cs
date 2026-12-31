using Fineage.Zone.Geo.ZoneTypes;
using Fineage.Zone.Tests.Support;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Runtime behavior of production <c>godad_swamp_pc*</c> rows (#1606 PR A data). PR B tracks aCis checkCondition gaps in GAP-REPORT.md.</summary>
public sealed class ZoneGodadSwampPcEffectZoneTests
{
    const int Pc1X = 70299, Pc1Y = -59984, Pc1Z = -3175;
    const int Pc1MinZ = -3375, Pc1MaxZ = -2975;

    sealed class AlwaysLowServiceRandom : Random
    {
        public override int Next(int maxValue) => 0;
    }

    static NetTestKit OpenKit() => new(
        loadTestCombat: LoadTestCombatSettings.Disabled,
        combatRandom: new AlwaysLandCombatRandom(),
        serviceRandom: new AlwaysLowServiceRandom(),
        game: GodadSwampPcTestSkills.GameWithGodadAreaSkills());

    static void AdvanceEffects(NetTestKit kit, long unixMs) => kit.World.AdvanceRuleZones(unixMs);

    [Fact]
    public async Task Godad_swamp_pc1_poison_reduces_hp_and_pd_down_reduces_p_def()
    {
        using var kit = OpenKit();
        var (session, player) = await kit.EnterAsync(level: 40);
        kit.World.ZoneRules = ZoneTypeRegistry.SharedDefault;

        int pDefBaseline = kit.World.PlayerStats(player).PDef;
        int hpBaseline = player.CurHp;

        kit.World.TeleportPlayer(session, Pc1X, Pc1Y, Pc1Z);
        Assert.True(kit.World.InDangerArea(player));

        long t0 = kit.Now.ToUnixTimeMilliseconds();
        AdvanceEffects(kit, t0);
        AdvanceEffects(kit, t0 + 1_100);

        Assert.Contains(player.Abnormals, a => a.Id == 4148);
        Assert.Contains(player.Abnormals, a => a.Id == 4146);

        int pDefPoisoned = kit.World.PlayerStats(player).PDef;
        Assert.Equal((int)Math.Round(pDefBaseline * 0.77), pDefPoisoned);

        kit.AdvanceToTickCovering(t0 + 6_000);
        kit.World.StepSimulationWithoutEconomyWait();

        Assert.True(player.CurHp < hpBaseline, "Poison (4148-7) DamOverTime should reduce HP after a tick");
    }

    [Fact]
    public async Task Godad_swamp_pc1_outside_height_band_gets_no_effect_or_danger_icon()
    {
        using var kit = OpenKit();
        var (session, player) = await kit.EnterAsync(level: 40);
        kit.World.ZoneRules = ZoneTypeRegistry.SharedDefault;

        kit.World.TeleportPlayer(session, Pc1X, Pc1Y, Pc1MinZ - 50);
        Assert.False(kit.World.InDangerArea(player));
        AdvanceEffects(kit, kit.Now.ToUnixTimeMilliseconds() + 10_000);
        Assert.DoesNotContain(player.Abnormals, a => a.Id is 4148 or 4146);

        kit.World.TeleportPlayer(session, Pc1X, Pc1Y, Pc1MaxZ + 50);
        Assert.False(kit.World.InDangerArea(player));
        AdvanceEffects(kit, kit.Now.ToUnixTimeMilliseconds() + 20_000);
        Assert.DoesNotContain(player.Abnormals, a => a.Id is 4148 or 4146);
    }

    [Fact]
    public async Task Leaving_godad_swamp_pc1_clears_danger_and_stops_new_applications()
    {
        using var kit = OpenKit();
        var (session, player) = await kit.EnterAsync(level: 40);
        kit.World.ZoneRules = ZoneTypeRegistry.SharedDefault;

        kit.World.TeleportPlayer(session, Pc1X, Pc1Y, Pc1Z);
        long t0 = kit.Now.ToUnixTimeMilliseconds();
        AdvanceEffects(kit, t0);
        AdvanceEffects(kit, t0 + 1_100);
        Assert.True(kit.World.InDangerArea(player));
        int abnormalKinds = player.Abnormals.Count;

        kit.World.TeleportPlayer(session, NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ);
        Assert.False(kit.World.InDangerArea(player));

        AdvanceEffects(kit, t0 + 20_000);
        Assert.Equal(abnormalKinds, player.Abnormals.Count);
        Assert.Equal(1, player.Abnormals.Count(a => a.Id == 4148));
        Assert.Equal(1, player.Abnormals.Count(a => a.Id == 4146));
    }

    [Fact]
    public async Task Dead_player_inside_godad_swamp_pc1_does_not_receive_zone_effects()
    {
        using var kit = OpenKit();
        var (session, player) = await kit.EnterAsync(level: 40);
        kit.World.ZoneRules = ZoneTypeRegistry.SharedDefault;

        kit.World.TeleportPlayer(session, Pc1X, Pc1Y, Pc1Z);
        player.CurHp = 0;
        player.Dead = true;

        AdvanceEffects(kit, kit.Now.ToUnixTimeMilliseconds() + 10_000);
        Assert.DoesNotContain(player.Abnormals, a => a.Id is 4148 or 4146);
    }
}