using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Net;
using Fineage.Zone.Npcs;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis Interlude C6 / Mobius <c>FuncMoveSpeed</c> on servitors only (#1511). Pets keep raw template speed until
/// weight / hunger penalties land in a follow-up.
/// </summary>
public sealed class ServitorRunSpeedTests
{
    const int SummonKat = 1111;

    /// <summary>Mobius <c>statBonus.xml</c> DEX 30.</summary>
    const float Dex30Bonus = 1.1f;

    /// <summary>Mobius DEX 35 (hand check for the DEX gate).</summary>
    const float Dex35Bonus = 1.15f;

    /// <summary>Kat the Cat 14111: <c>data/npcs.json</c> run 120 / walk 80 / dex 30 (raw base, not DEX-folded).</summary>
    const float KatBaseRun = 120f;
    const float KatBaseWalk = 80f;

    static async Task<(NetTestKit Kit, ZoneEntity Player)> SetupOwnerAsync()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync(classId: 18, level: 40);
        player.KnownSkills[SummonKat] = 1;
        return (kit, player);
    }

    [Fact]
    public async Task Kat_the_cat_servitor_folds_dex_and_template_bases_at_spawn()
    {
        var (kit, player) = await SetupOwnerAsync();
        var kat = kit.World.SpawnServitor(player, SummonKat, 1)!;

        Assert.Equal(14111, kat.NpcId);
        Assert.Equal(30, kat.Dex);
        Assert.Equal(KatBaseRun, kat.BaseRunSpeed, 3);
        Assert.Equal(KatBaseWalk, kat.BaseWalkSpeed, 3);
        Assert.Equal(KatBaseRun * Dex30Bonus, kat.RunSpeed, 3);
        Assert.Equal(KatBaseWalk * Dex30Bonus, kat.WalkSpeed, 3);
        Assert.Equal(kat.RunSpeed, ZoneWorld.MoveSpeedOf(kat), 3);
    }

    [Fact]
    public async Task Servitor_wind_walk_and_slow_use_the_same_runSpd_pipeline_as_players()
    {
        var (kit, player) = await SetupOwnerAsync();
        var kat = kit.World.SpawnServitor(player, SummonKat, 1)!;
        float baseRun = KatBaseRun * Dex30Bonus;
        float baseWalk = KatBaseWalk * Dex30Bonus;

        ZoneAbnormals.Apply(kat.Abnormals, 1204, 1, 1200, kit.Now.ToUnixTimeMilliseconds(), 1);
        Assert.True(kit.World.RefreshRunSpeed(kat));
        Assert.Equal(baseRun + 20f, kat.RunSpeed, 3);
        Assert.Equal(baseWalk + 20f, kat.WalkSpeed, 3);

        kat.Abnormals.Clear();
        ZoneAbnormals.Apply(kat.Abnormals, 1160, 3, 120, kit.Now.ToUnixTimeMilliseconds(), 3);
        kit.World.RefreshRunSpeed(kat);
        Assert.Equal(baseRun * 0.7f, kat.RunSpeed, 3);
        Assert.Equal(baseWalk * 0.7f, kat.WalkSpeed, 3);
    }

    [Fact]
    public async Task Servitor_dex_bonus_follows_template_stat_not_owner()
    {
        var (kit, player) = await SetupOwnerAsync();
        var kat = kit.World.SpawnServitor(player, SummonKat, 1)!;
        kat.Dex = 35;
        kit.World.RefreshRunSpeed(kat);
        Assert.Equal(KatBaseRun * Dex35Bonus, kat.RunSpeed, 3);
        Assert.Equal(KatBaseWalk * Dex35Bonus, kat.WalkSpeed, 3);
        Assert.NotEqual(player.RunSpeed, kat.RunSpeed);
    }

    [Fact]
    public async Task Mid_move_speed_buff_updates_client_and_next_tick_distance()
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        kit.World.NetBridge = bridge;
        var (_, player) = await kit.EnterAsync(classId: 18, level: 40);
        player.KnownSkills[SummonKat] = 1;
        var (_, watcher) = await kit.EnterAsync();
        var kat = kit.World.SpawnServitor(player, SummonKat, 1)!;
        kit.World.FanoutSpawnedNpc(kat);
        kit.World.StepSimulationWithoutEconomyWait();
        kat.Summon!.Following = kat.Summon.StartFollow = false;
        float baseRun = kat.RunSpeed;
        int startX = kat.X;

        kat.MoveDestX = kat.X + 600;
        kat.MoveDestY = kat.Y;
        kat.MoveDestZ = kat.Z;
        kit.World.SetMoveActive(kat, true);
        kat.MoveLastTickMs = kit.Now.ToUnixTimeMilliseconds();

        kit.Now = kit.Now.AddSeconds(1);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        int travelledSlow = kat.X - startX;
        Assert.InRange(travelledSlow, (int)(baseRun - 15), (int)(baseRun + 15));

        rec.Calls.Clear();
        var wind = kit.Game.Skills.Require(1204);
        Assert.True(wind.TryLevelData(2, out var windLv));
        Assert.True(kit.World.ApplyAbnormalFromSkill(wind, windLv, kat, force: true, attacker: player));
        float buffed = kat.RunSpeed;
        Assert.Equal(baseRun + 33f, buffed, 3);
        Assert.Contains(rec.Of(nameof(IWorldEventPublisher.FanoutChangeMoveType)),
            m => (int)m[1]! == kat.ObjectId && (float)m[4]! == buffed);

        int xBefore = kat.X;
        kit.Now = kit.Now.AddSeconds(1);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        int travelledFast = kat.X - xBefore;
        Assert.True(travelledFast > travelledSlow + 10, $"buffed leg {travelledFast} should beat unbuffed {travelledSlow}");
        _ = watcher;
    }

    [Fact]
    public async Task Normal_monster_speed_stays_dexless_with_buffs_only()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        await kit.EnterAsync();

        const int SplinterStakatoDrone = 21511;
        var template = NpcCatalog.LoadDefault().Get(SplinterStakatoDrone);
        var mob = new ZoneEntity
        {
            ObjectId = 90_151,
            Kind = ZoneEntityKind.Npc,
            NpcId = SplinterStakatoDrone,
            RunSpeed = template.RunSpeed,
            WalkSpeed = template.WalkSpeed,
            Dex = template.Dex,
            Level = template.Level
        };
        kit.World.RefreshRunSpeed(mob);
        Assert.Equal(185f, mob.RunSpeed, 3);
        Assert.Equal(25f, mob.WalkSpeed, 3);

        ZoneAbnormals.Apply(mob.Abnormals, 1204, 1, 1200, kit.Now.ToUnixTimeMilliseconds(), 1);
        kit.World.RefreshRunSpeed(mob);
        Assert.Equal(205f, mob.RunSpeed, 3);
        Assert.Equal(45f, mob.WalkSpeed, 3);
    }
}