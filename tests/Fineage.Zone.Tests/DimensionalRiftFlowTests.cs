using Fineage.Accounts;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.DimensionalRift;
using Fineage.Zone.Simulation;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class DimensionalRiftFlowTests
{
    const int Fragment = DimensionalRiftSettings.FragmentItemId;
    const int RiftPostRecruit = 31494;
    const int RiftKeeper = 31488;
    static readonly CancellationToken Ct = CancellationToken.None;

    static DimensionalRiftSettings FastSettings => new()
    {
        MinPartySize = 2,
        MaxJumps = 2,
        SpawnDelayMs = 0,
        AutoJumpMinSec = 1,
        AutoJumpMaxSec = 1,
    };

    static ZoneEntity RiftNpc(int npcId) => new()
    {
        Kind = ZoneEntityKind.Npc,
        NpcId = npcId,
        ObjectId = 0,
    };

    static async Task<(WorldBench bench, MutableClock clock, BenchPlayer leader, BenchPlayer mate)> PartyInWaitingRoomAsync()
    {
        var catalog = DimensionalRiftCatalog.LoadDefault();
        var peace = catalog.Room(0, 0);
        var clock = new MutableClock { Now = new DateTimeOffset(2026, 11, 21, 12, 0, 0, TimeSpan.Zero) };
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => clock.Now,
            dimensionalRiftSettings: FastSettings);
        var leader = await bench.EnterAsync(
            name: "RiftLead",
            items: [new StoredItem(Fragment, 36, -1)],
            x: peace.Teleport.X,
            y: peace.Teleport.Y,
            z: peace.Teleport.Z);
        var mate = await bench.EnterAsync(
            name: "RiftMate",
            items: [new StoredItem(Fragment, 36, -1)],
            x: peace.Teleport.X,
            y: peace.Teleport.Y,
            z: peace.Teleport.Z);
        Assert.Null(await bench.World.TryPartyInviteAsync(leader.Session, mate.ObjectId, 0, Ct));
        Assert.Null(await bench.World.TryPartyAnswerAsync(mate.Session, leader.ObjectId, 1, Ct));
        return (bench, clock, leader, mate);
    }

    [Fact]
    public async Task Entry_consumes_fragments_and_teleports_party_into_rift()
    {
        var (bench, _, leader, mate) = await PartyInWaitingRoomAsync();
        int cost = FastSettings.EntryCost(1);
        Assert.Null(bench.World.ApplyNpcService(
            leader.Session,
            RiftNpc(RiftPostRecruit),
            NpcServiceIntent.DimensionalRift,
            serviceId: 1,
            serviceArg: "enter"));
        Assert.Equal(36 - cost, leader.Inventory.CountOf(Fragment));
        Assert.Equal(36 - cost, mate.Inventory.CountOf(Fragment));
        Assert.True(bench.World.PlayerInDimensionalRift(leader.ObjectId));
        Assert.True(bench.World.PlayerInDimensionalRift(mate.ObjectId));
        Assert.False(bench.World.IsInDimensionalRiftPeace(leader.Player.X, leader.Player.Y, leader.Player.Z));
    }

    [Fact]
    public async Task Solo_player_cannot_enter()
    {
        var catalog = DimensionalRiftCatalog.LoadDefault();
        var peace = catalog.Room(0, 0);
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            dimensionalRiftSettings: FastSettings);
        var leader = await bench.EnterAsync(
            items: [new StoredItem(Fragment, 36, -1)],
            x: peace.Teleport.X,
            y: peace.Teleport.Y,
            z: peace.Teleport.Z);
        Assert.Null(bench.World.ApplyNpcService(
            leader.Session,
            RiftNpc(RiftPostRecruit),
            NpcServiceIntent.DimensionalRift,
            serviceId: 1,
            serviceArg: "enter"));
        Assert.Equal(36, leader.Inventory.CountOf(Fragment));
        Assert.False(bench.World.PlayerInDimensionalRift(leader.ObjectId));
    }

    [Fact]
    public async Task Manual_jump_is_allowed_once_per_session()
    {
        var (bench, _, leader, _) = await PartyInWaitingRoomAsync();
        Assert.Null(bench.World.ApplyNpcService(
            leader.Session, RiftNpc(RiftPostRecruit), NpcServiceIntent.DimensionalRift, 1, "enter"));
        var roomBefore = (leader.Player.X, leader.Player.Y, leader.Player.Z);
        Assert.Null(bench.World.ApplyNpcService(
            leader.Session, RiftNpc(RiftKeeper), NpcServiceIntent.DimensionalRift, 0, "change"));
        Assert.NotEqual(roomBefore, (leader.Player.X, leader.Player.Y, leader.Player.Z));
        Assert.Null(bench.World.ApplyNpcService(
            leader.Session, RiftNpc(RiftKeeper), NpcServiceIntent.DimensionalRift, 0, "change"));
    }

    [Fact]
    public async Task Leader_exit_returns_party_to_waiting_room()
    {
        var (bench, _, leader, mate) = await PartyInWaitingRoomAsync();
        var catalog = DimensionalRiftCatalog.LoadDefault();
        var peace = catalog.Room(0, 0);
        Assert.Null(bench.World.ApplyNpcService(
            leader.Session, RiftNpc(RiftPostRecruit), NpcServiceIntent.DimensionalRift, 1, "enter"));
        Assert.Null(bench.World.ApplyNpcService(
            leader.Session, RiftNpc(RiftKeeper), NpcServiceIntent.DimensionalRift, 0, "exit"));
        Assert.False(bench.World.PlayerInDimensionalRift(leader.ObjectId));
        Assert.False(bench.World.PlayerInDimensionalRift(mate.ObjectId));
        Assert.True(bench.World.IsInDimensionalRiftPeace(leader.Player.X, leader.Player.Y, leader.Player.Z));
        Assert.Equal(peace.Teleport.Z, leader.Player.Z);
    }

    [Fact]
    public async Task Party_leave_below_min_size_ends_rift_for_survivors()
    {
        var (bench, _, leader, mate) = await PartyInWaitingRoomAsync();
        Assert.Null(bench.World.ApplyNpcService(
            leader.Session, RiftNpc(RiftPostRecruit), NpcServiceIntent.DimensionalRift, 1, "enter"));
        Assert.Null(await bench.World.TryPartyLeaveAsync(mate.Session, Ct));
        Assert.False(bench.World.PlayerInDimensionalRift(leader.ObjectId));
        Assert.False(bench.World.PlayerInDimensionalRift(mate.ObjectId));
    }

    [Fact]
    public async Task Auto_jump_budget_returns_party_to_waiting_room()
    {
        var (bench, _, leader, mate) = await PartyInWaitingRoomAsync();
        Assert.Null(bench.World.ApplyNpcService(
            leader.Session, RiftNpc(RiftPostRecruit), NpcServiceIntent.DimensionalRift, 1, "enter"));
        int slowPeriod = ZoneSimulationSettings.SlowPeriodTicks;
        for (int i = 0; i < slowPeriod * 25; i++)
            bench.World.RunSimulationStep();

        Assert.False(bench.World.PlayerInDimensionalRift(leader.ObjectId));
        Assert.False(bench.World.PlayerInDimensionalRift(mate.ObjectId));
        Assert.True(bench.World.IsInDimensionalRiftPeace(leader.Player.X, leader.Player.Y, leader.Player.Z));
    }
}