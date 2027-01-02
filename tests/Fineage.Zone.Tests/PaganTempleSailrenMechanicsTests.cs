using Fineage.Protocol;
using Fineage.Zone.Geo;
using Fineage.Zone.PaganTemple;
using Fineage.Zone.PrimevalIsle;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis Interlude C6 Pagan Temple gates and Sailren nest (#1734 PR8).</summary>
public sealed class PaganTempleSailrenMechanicsTests
{
    const int Gremlin = 20_001;

    static DoorTable PaganDoorTable() => new([
        new DoorInstance
        {
            Id = PaganTempleMechanicsCatalog.RoseGateDoorId,
            Name = "temple_gate",
            X = -16363,
            Y = -36798,
            Z = -10535,
            Nodes = [(-16647, -36862), (-16088, -36860), (-16081, -36733), (-16649, -36733)],
            MinZ = -10790,
            MaxZ = -10534,
            MinX = -16647,
            MaxX = -16081,
            MinY = -36862,
            MaxY = -36733,
            CloseTimeSec = 10
        },
        new DoorInstance
        {
            Id = PaganTempleMechanicsCatalog.InnerGateDoorId1,
            Name = "sanctuary_gate01",
            X = -16118,
            Y = -44160,
            Z = -10384,
            Nodes = [(-16652, -44231), (-16080, -44235), (-16080, -44081), (-16654, -44082)],
            MinZ = -10877,
            MaxZ = -10365,
            MinX = -16654,
            MaxX = -16080,
            MinY = -44235,
            MaxY = -44081,
            CloseTimeSec = 10
        },
        new DoorInstance
        {
            Id = PaganTempleMechanicsCatalog.InnerGateDoorId2,
            Name = "sanctuary_gate02",
            X = -16631,
            Y = -44160,
            Z = -10381,
            Nodes = [(-16652, -44232), (-16079, -44235), (-16080, -44082), (-16653, -44083)],
            MinZ = -10877,
            MaxZ = -10365,
            MinX = -16653,
            MaxX = -16079,
            MinY = -44235,
            MaxY = -44082,
            CloseTimeSec = 10
        }
    ]);

    static string LastPage(NetBridgeRecorder rec) => Assert.IsType<NpcHtmlMsg>(rec.LastHtml()).Html;

    static SpawnCatalog SailrenTestSpawns() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            [SpawnCatalog.DefaultMapId] = new(SpawnCatalog.DefaultMapId, Enabled: true, Npcs: [])
        });

    static async Task<(WorldBench Bench, BenchPlayer Leader, BenchPlayer Mate)> PartyWithGazkhAsync()
    {
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            geo: GeoEngine.Empty,
            spawns: SailrenTestSpawns(),
            mapId: SpawnCatalog.DefaultMapId);
        var leader = await bench.EnterAsync("saillead", "SailLead");
        var mate = await bench.EnterAsync("sailmate", "SailMate");
        Assert.Null(await leader.World.TryPartyInviteAsync(leader.Session, mate.ObjectId, 0, default));
        Assert.Null(await mate.World.TryPartyAnswerAsync(mate.Session, leader.ObjectId, 1, default));
        leader.MoveTo(26_000, -7600, -2000);
        mate.MoveTo(26_010, -7600, -2000);
        Assert.Null(await leader.World.TryGiveItemAsync(leader.Session, SailrenMechanicsCatalog.GazkhItemId, 1, default));
        return (bench, leader, mate);
    }

    [Fact]
    public async Task Pagan_chapel_entrance_rejects_without_any_mark()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty);
        bench.World.LoadCastleDoorsFromTable(PaganDoorTable());
        var kit = await bench.EnterAsync();
        Assert.Null(kit.World.NpcScriptBypass(kit.Session, PaganTempleMechanicsCatalog.ChapelEntranceNpcId, "PaganTeleporters", ""));
        Assert.Contains("noItem", LastPage(bench.Rec), StringComparison.OrdinalIgnoreCase);
        Assert.False(bench.World.IsCastleGeoDoorOpen(PaganTempleMechanicsCatalog.RoseGateDoorId));
    }

    [Fact]
    public async Task Pagan_chapel_entrance_converts_visitors_mark_and_opens_rose_gate()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty);
        bench.World.LoadCastleDoorsFromTable(PaganDoorTable());
        var kit = await bench.EnterAsync();
        Assert.Null(await kit.World.TryGiveItemAsync(kit.Session, PaganTempleMechanicsCatalog.VisitorsMarkItemId, 1, default));
        Assert.Null(kit.World.NpcScriptBypass(kit.Session, PaganTempleMechanicsCatalog.ChapelEntranceNpcId, "PaganTeleporters", ""));
        Assert.Equal(0, kit.Inventory.CountOf(PaganTempleMechanicsCatalog.VisitorsMarkItemId));
        Assert.Equal(1, kit.Inventory.CountOf(PaganTempleMechanicsCatalog.FadedVisitorsMarkItemId));
        Assert.True(bench.World.IsCastleGeoDoorOpen(PaganTempleMechanicsCatalog.RoseGateDoorId));
    }

    [Fact]
    public async Task Pagan_chapel_entrance_accepts_faded_mark_without_conversion()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty);
        bench.World.LoadCastleDoorsFromTable(PaganDoorTable());
        var kit = await bench.EnterAsync();
        Assert.Null(await kit.World.TryGiveItemAsync(kit.Session, PaganTempleMechanicsCatalog.FadedVisitorsMarkItemId, 1, default));
        Assert.Null(kit.World.NpcScriptBypass(kit.Session, PaganTempleMechanicsCatalog.ChapelEntranceNpcId, "PaganTeleporters", ""));
        Assert.Equal(1, kit.Inventory.CountOf(PaganTempleMechanicsCatalog.FadedVisitorsMarkItemId));
        Assert.True(bench.World.IsCastleGeoDoorOpen(PaganTempleMechanicsCatalog.RoseGateDoorId));
    }

    [Fact]
    public async Task Pagan_chapel_entrance_accepts_pagans_mark_without_conversion()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty);
        bench.World.LoadCastleDoorsFromTable(PaganDoorTable());
        var kit = await bench.EnterAsync();
        Assert.Null(await kit.World.TryGiveItemAsync(kit.Session, PaganTempleMechanicsCatalog.PagansMarkItemId, 1, default));
        Assert.Null(kit.World.NpcScriptBypass(kit.Session, PaganTempleMechanicsCatalog.ChapelEntranceNpcId, "PaganTeleporters", ""));
        Assert.Equal(1, kit.Inventory.CountOf(PaganTempleMechanicsCatalog.PagansMarkItemId));
        Assert.True(bench.World.IsCastleGeoDoorOpen(PaganTempleMechanicsCatalog.RoseGateDoorId));
    }

    [Fact]
    public async Task Pagan_inner_gate_requires_pagans_mark_for_both_doors()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty);
        bench.World.LoadCastleDoorsFromTable(PaganDoorTable());
        var kit = await bench.EnterAsync();
        Assert.Null(kit.World.NpcScriptBypass(kit.Session, PaganTempleMechanicsCatalog.InnerEntranceNpcId, "PaganTeleporters", ""));
        Assert.Contains("noMark", LastPage(bench.Rec), StringComparison.OrdinalIgnoreCase);
        Assert.False(bench.World.IsCastleGeoDoorOpen(PaganTempleMechanicsCatalog.InnerGateDoorId1));

        Assert.Null(await kit.World.TryGiveItemAsync(kit.Session, PaganTempleMechanicsCatalog.PagansMarkItemId, 1, default));
        Assert.Null(kit.World.NpcScriptBypass(kit.Session, PaganTempleMechanicsCatalog.InnerEntranceNpcId, "PaganTeleporters", ""));
        Assert.True(bench.World.IsCastleGeoDoorOpen(PaganTempleMechanicsCatalog.InnerGateDoorId1));
        Assert.True(bench.World.IsCastleGeoDoorOpen(PaganTempleMechanicsCatalog.InnerGateDoorId2));
    }

    [Fact]
    public async Task Sailren_enter_requires_gazkh_and_free_nest()
    {
        var (_, leader, _) = await PartyWithGazkhAsync();
        Assert.Null(leader.World.NpcScriptBypass(leader.Session, SailrenMechanicsCatalog.StatueNpcId, "Sailren", "enter"));
        Assert.Equal(SailrenMechanicsCatalog.NestTeleportX, leader.Player.X);
        Assert.Equal(0, leader.Inventory.CountOf(SailrenMechanicsCatalog.GazkhItemId));
        Assert.True(leader.World.SailrenNestActive);
    }

    [Fact]
    public async Task Sailren_rejects_without_gazkh_or_when_nest_busy()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty);
        var leader = await bench.EnterAsync("nosail", "NoSail");
        var mate = await bench.EnterAsync("nosail2", "NoSail2");
        Assert.Null(await leader.World.TryPartyInviteAsync(leader.Session, mate.ObjectId, 0, default));
        Assert.Null(await mate.World.TryPartyAnswerAsync(mate.Session, leader.ObjectId, 1, default));
        Assert.Null(leader.World.NpcScriptBypass(leader.Session, SailrenMechanicsCatalog.StatueNpcId, "Sailren", "enter"));
        Assert.Contains("Gazkh", LastPage(bench.Rec), StringComparison.OrdinalIgnoreCase);

        Assert.Null(await leader.World.TryGiveItemAsync(leader.Session, SailrenMechanicsCatalog.GazkhItemId, 1, default));
        Assert.Null(leader.World.NpcScriptBypass(leader.Session, SailrenMechanicsCatalog.StatueNpcId, "Sailren", "enter"));
        Assert.True(leader.World.SailrenNestActive);
        Assert.Null(mate.World.NpcScriptBypass(mate.Session, SailrenMechanicsCatalog.StatueNpcId, "Sailren", "enter"));
        Assert.Contains("Another party", LastPage(bench.Rec), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Sailren_wave_progresses_through_22218_22219_22220_to_boss_on_kill()
    {
        var (bench, leader, _) = await PartyWithGazkhAsync();
        long now = bench.Now().ToUnixTimeMilliseconds();
        Assert.Null(leader.World.NpcScriptBypass(leader.Session, SailrenMechanicsCatalog.StatueNpcId, "Sailren", "enter"));

        leader.World.AdvanceSailrenEncounter(now + SailrenMechanicsCatalog.FirstWaveDelayMs);
        Assert.Equal(3, leader.World.SailrenEncounterMobCount);

        for (int i = 0; i < 3; i++)
        {
            var mob = leader.World.LivingAttackableNpc(SailrenMechanicsCatalog.VelociraptorNpcId);
            Assert.NotNull(mob);
            leader.World.KillNpcOnDeathPath(mob, leader.Player);
        }

        var ptero = leader.World.LivingAttackableNpc(SailrenMechanicsCatalog.PterosaurNpcId);
        Assert.NotNull(ptero);
        leader.World.KillNpcOnDeathPath(ptero, leader.Player);
        var trex = leader.World.LivingAttackableNpc(SailrenMechanicsCatalog.TyrannosaurusNpcId);
        Assert.NotNull(trex);
        leader.World.KillNpcOnDeathPath(trex, leader.Player);
        now = bench.Now().ToUnixTimeMilliseconds();
        leader.World.AdvanceSailrenEncounter(now + SailrenMechanicsCatalog.SailrenSpawnDelayMs);

        Assert.NotNull(leader.World.LivingAttackableNpc(SailrenMechanicsCatalog.BossNpcId));
    }
}