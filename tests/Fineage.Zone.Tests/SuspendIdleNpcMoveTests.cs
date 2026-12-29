using System.Reflection;
using Fineage.Game.Services;
using Fineage.Zone;
using Fineage.Zone.Geo;
using Fineage.Zone.Interest;
using Fineage.Zone.Spawns;
using Fineage.Zone.Simulation;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>#1547: idle NPC suspend uses <see cref="ZoneWorld.StopTimedMove"/> at the tick clock.</summary>
public sealed class SuspendIdleNpcMoveTests
{
    const int Ground = 96;
    const int FarMobId = 9_001_547;
    const int FarMobId2 = 9_001_548;
    const int PlayerFarX = 10_000;
    const int PlayerFarY = 10_000;
    const int InactiveMobX = 180_000;
    const int InactiveMobY = 180_000;
    const int SlopeX = 100;
    const int SlopeY = 40;

    static GeoEngine BlockGeo(int bx, int by, Func<int, int, (short H, byte Nswe)> cell, short flat = Ground)
    {
        var region = GeoEngine.Region.Flat1(flat);
        region.SetComplexBlock(bx, by, cell);
        var geo = new GeoEngine();
        geo.SetRegion(20, 18, region);
        return geo;
    }

    static GeoEngine SlopeGeo() => BlockGeo(0, 0, (cx, _) =>
    {
        short h = cx switch
        {
            < 3 => 200,
            3 => 170,
            4 => 140,
            5 => 120,
            _ => Ground
        };
        return (h, GeoEngine.All);
    });

    static void ArmMidLegMove(ZoneEntity e, int x, int y, int wrongZ, int destX, int destY, int destZ, long moveLastTickMs)
    {
        e.X = x;
        e.Y = y;
        e.Z = wrongZ;
        e.MoveDestX = destX;
        e.MoveDestY = destY;
        e.MoveDestZ = destZ;
        e.MoveCarryX = e.MoveCarryY = 0;
        e.MoveLastTickMs = moveLastTickMs;
    }

    static long NowMs(NetTestKit kit) => kit.Now.ToUnixTimeMilliseconds();

    static void TrackWatcher(ZoneWorld world, int watcherId, int subjectId) =>
        typeof(ZoneWorld).GetMethod("TrackWatcher", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(world, [watcherId, subjectId]);

    static bool NpcRegionAwake(ZoneWorld world, ZoneEntity npc) =>
        (bool)typeof(ZoneWorld).GetMethod("NpcRegionAwake", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(world, [npc])!;

    static void TickOneNpcMovement(ZoneWorld world, ZoneEntity npc, long now) =>
        typeof(ZoneWorld).GetMethod("TickOneNpcMovement", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(world, [npc, now]);

    static int Coord(object? value) => value switch
    {
        int i => i,
        uint u => (int)u,
        _ => Convert.ToInt32(value)
    };

    static SpawnCatalog FarMobMap(params SpawnNpcDefinition[] npcs) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["suspend"] = new("suspend", true, npcs)
        });

    static SpawnNpcDefinition FarMobDef(int objectId, int x, int y, int z = Ground) =>
        new(objectId, 20001, "Gremlin", x, y, z, 0,
            true, 1000, 120f, 40f, 60, 0, "", "Monster", 5);

    static async Task<(NetTestKit Kit, ZoneEntity Mob)> EnterFarMobAsync(int objectId, int mobX, int mobY, GeoEngine? geo = null)
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled,
            spawns: FarMobMap(FarMobDef(objectId, mobX, mobY)),
            map: "suspend",
            geo: geo ?? GeoEngine.Empty,
            aoi: new GridAoi(GridAoi.DefaultCellSize));
        await kit.EnterAsync(x: PlayerFarX, y: PlayerFarY, z: Ground);
        Assert.True(kit.World.TryGetEntityById(objectId, out var mob));
        Assert.False(NpcRegionAwake(kit.World, mob!));
        return (kit, mob!);
    }

    static void PinHomeAtCurrent(ZoneEntity mob)
    {
        mob.HomeSet = true;
        mob.HomeX = mob.X;
        mob.HomeY = mob.Y;
        mob.HomeZ = mob.Z;
    }

    [Fact]
    public void Suspend_mid_leg_snaps_z_slope_via_movement_tick()
    {
        var geo = SlopeGeo();
        var (kit, mob) = EnterFarMobAsync(FarMobId, SlopeX, SlopeY, geo).GetAwaiter().GetResult();
        long now = NowMs(kit);
        PinHomeAtCurrent(mob);
        Assert.False(NpcRegionAwake(kit.World, mob));
        const int midX = 130;
        kit.World.SetMoveActive(mob, true);
        ArmMidLegMove(mob, midX, SlopeY, wrongZ: 200, destX: 200, destY: SlopeY, destZ: Ground,
            moveLastTickMs: now - ZoneSimulationSettings.StepMilliseconds);
        PinHomeAtCurrent(mob);
        Assert.False(NpcRegionAwake(kit.World, mob));

        TickOneNpcMovement(kit.World, mob, now);

        Assert.False(mob.MoveActive);
        int snapped = geo.GetHeight(mob.X, mob.Y, 200);
        Assert.Equal(snapped, mob.Z);
        Assert.NotEqual(200, mob.Z);
    }

    [Fact]
    public void Suspend_equals_stop_timed_move_state()
    {
        var geo = SlopeGeo();
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled,
            spawns: FarMobMap(FarMobDef(FarMobId, SlopeX, SlopeY), FarMobDef(FarMobId2, SlopeX + 2, SlopeY)),
            map: "suspend",
            geo: geo,
            aoi: new GridAoi(GridAoi.DefaultCellSize));
        kit.EnterAsync(x: PlayerFarX, y: PlayerFarY, z: Ground).GetAwaiter().GetResult();
        Assert.True(kit.World.TryGetEntityById(FarMobId, out var viaSuspend));
        Assert.True(kit.World.TryGetEntityById(FarMobId2, out var viaStop));
        long now = NowMs(kit);
        foreach (var mob in new[] { viaSuspend!, viaStop! })
        {
            PinHomeAtCurrent(mob);
            kit.World.SetMoveActive(mob, true);
            ArmMidLegMove(mob, 130, SlopeY, 200, 200, SlopeY, Ground, now - ZoneSimulationSettings.StepMilliseconds);
            PinHomeAtCurrent(mob);
        }

        kit.World.SuspendIdleNpcMove(viaSuspend!, now);
        kit.World.StopTimedMove(viaStop!, now);

        Assert.Equal(viaStop!.X, viaSuspend!.X);
        Assert.Equal(viaStop.Y, viaSuspend.Y);
        Assert.Equal(viaStop.Z, viaSuspend.Z);
        Assert.False(viaSuspend.MoveActive);
        Assert.False(viaStop.MoveActive);
        Assert.Empty(viaSuspend.MovePath);
        Assert.Empty(viaStop.MovePath);
    }

    [Fact]
    public void Suspend_clears_pathfind_pending()
    {
        var (kit, mob) = EnterFarMobAsync(FarMobId, InactiveMobX, InactiveMobY).GetAwaiter().GetResult();
        long now = NowMs(kit);
        mob.PathfindPending = true;
        kit.World.SetMoveActive(mob, true);

        kit.World.SuspendIdleNpcMove(mob, now);

        Assert.False(mob.PathfindPending);
        Assert.False(mob.MoveActive);
    }

    [Fact]
    public void Suspend_standing_npc_z_unchanged()
    {
        var (kit, mob) = EnterFarMobAsync(FarMobId, InactiveMobX, InactiveMobY).GetAwaiter().GetResult();
        const int z = 5000;
        mob.Z = z;
        Assert.False(mob.MoveActive);

        kit.World.SuspendIdleNpcMove(mob, NowMs(kit));

        Assert.Equal(z, mob.Z);
        Assert.False(mob.MoveActive);
    }

    [Fact]
    public void Suspend_no_geo_z_unchanged()
    {
        var (kit, mob) = EnterFarMobAsync(FarMobId, InactiveMobX, InactiveMobY, GeoEngine.Empty).GetAwaiter().GetResult();
        const int z = -3400;
        long now = NowMs(kit);
        kit.World.SetMoveActive(mob, true);
        ArmMidLegMove(mob, InactiveMobX, InactiveMobY, z, InactiveMobX + 500, InactiveMobY, z, now);

        TickOneNpcMovement(kit.World, mob, now);

        Assert.Equal(z, mob.Z);
        Assert.False(mob.MoveActive);
    }

    [Fact]
    public async Task After_suspend_player_arrival_resumes_idle_behavior()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled,
            spawns: FarMobMap(FarMobDef(FarMobId, InactiveMobX, InactiveMobY)),
            map: "suspend",
            geo: GeoEngine.Empty,
            aoi: new GridAoi(GridAoi.DefaultCellSize),
            combatRandom: new Random(1547));
        await kit.EnterAsync(x: PlayerFarX, y: PlayerFarY, z: Ground);
        Assert.True(kit.World.TryGetEntityById(FarMobId, out var mob));
        long now = NowMs(kit);
        kit.World.SetMoveActive(mob!, true);
        ArmMidLegMove(mob!, InactiveMobX, InactiveMobY, Ground, InactiveMobX + 400, InactiveMobY, Ground,
            now - ZoneSimulationSettings.StepMilliseconds);
        TickOneNpcMovement(kit.World, mob!, now);
        Assert.False(mob!.MoveActive);

        await kit.EnterAsync(x: InactiveMobX + 40, y: InactiveMobY, z: Ground);
        mob.NextThinkMs = 0;
        for (int i = 0; i < 80 && !mob.MoveActive; i++)
            kit.World.StepSimulationWithoutEconomyWait();

        Assert.True(
            mob.MoveActive || (mob.ActiveSets & ActiveSets.Thinking) != 0,
            "after suspend, a nearby player should re-enable think/move");
    }

    [Fact]
    public async Task Suspend_across_region_border_keeps_valid_ownership()
    {
        const int mobId = 9_001_549;
        int size = ZoneWorld.MicroRegionSize;
        int edgeX = ((ZoneWorld.MicroRegionOffsetX + 88) * size) + size - 120;
        int y = 120_000;
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled,
            spawns: FarMobMap(FarMobDef(mobId, edgeX, y)),
            map: "suspend",
            geo: GeoEngine.Empty,
            aoi: new GridAoi(512),
            regions: GridRegionPartition.MapTiles);
        await kit.EnterAsync(x: PlayerFarX, y: PlayerFarY, z: Ground);
        Assert.True(kit.World.TryGetEntityById(mobId, out var mob));
        Assert.False(NpcRegionAwake(kit.World, mob!));
        long now = NowMs(kit);
        kit.World.SetMoveActive(mob!, true);
        ArmMidLegMove(mob!, edgeX, y, Ground, edgeX + 400, y, Ground, now - ZoneSimulationSettings.StepMilliseconds);

        TickOneNpcMovement(kit.World, mob!, now);
        kit.World.VerifyRegions();

        Assert.False(mob!.MoveActive);
        _ = kit.World.RegionOwnerOf(mob.ObjectId);
    }

    [Fact]
    public void Suspend_on_last_path_leg_does_not_start_next_part()
    {
        var (kit, mob) = EnterFarMobAsync(FarMobId, InactiveMobX, InactiveMobY).GetAwaiter().GetResult();
        long now = NowMs(kit);
        int x0 = InactiveMobX;
        kit.World.SetMoveActive(mob, true);
        mob.X = x0;
        mob.Y = InactiveMobY;
        mob.Z = Ground;
        mob.MoveDestX = x0;
        mob.MoveDestY = InactiveMobY + 5;
        mob.MoveDestZ = Ground;
        mob.MoveLastTickMs = now - ZoneSimulationSettings.StepMilliseconds;
        mob.MovePath.Enqueue((x0, InactiveMobY + 500, Ground));

        TickOneNpcMovement(kit.World, mob, now);

        Assert.False(mob.MoveActive);
        Assert.Empty(mob.MovePath);
        Assert.Equal(x0, mob.X);
        Assert.Equal(InactiveMobY + 5, mob.Y);
    }

    [Fact]
    public async Task Suspend_while_watched_broadcasts_one_stop_at_snapped_z()
    {
        var geo = SlopeGeo();
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled,
            spawns: FarMobMap(FarMobDef(FarMobId, NetTestKit.ElfX + 30, NetTestKit.ElfY)),
            map: "suspend",
            geo: geo);
        var (_, player) = await kit.EnterAsync();
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.True(kit.World.TryGetEntityById(FarMobId, out var mob));
        TrackWatcher(kit.World, player.ObjectId, mob!.ObjectId);
        long now = NowMs(kit);
        const int x = 100, y = 40;
        kit.World.SetMoveActive(mob, true);
        ArmMidLegMove(mob, x, y, 200, 200, y, Ground, now - ZoneSimulationSettings.StepMilliseconds);

        rec.Calls.Clear();
        kit.World.SuspendIdleNpcMove(mob, now);

        int snapped = mob.Z;
        Assert.Equal(geo.GetHeight(mob.X, mob.Y, 200), snapped);
        var stops = rec.Of(nameof(IWorldEventPublisher.FanoutMoveState))
            .Where(a => Coord(a[1]) == mob.ObjectId && Coord(a[3]) == Coord(a[6]) && Coord(a[4]) == Coord(a[7]))
            .ToList();
        var stop = Assert.Single(stops);
        Assert.Equal(snapped, Coord(stop[5]));
        Assert.Equal(snapped, Coord(stop[8]));
    }

    [Fact]
    public void Suspend_inactive_npc_clears_leftover_path_without_moving()
    {
        var (kit, mob) = EnterFarMobAsync(FarMobId, InactiveMobX, InactiveMobY).GetAwaiter().GetResult();
        int x = mob.X, y = mob.Y, z = mob.Z;
        mob.MovePath.Enqueue((x + 100, y, Ground));
        mob.MoveSegmentDirty = true;
        Assert.False(mob.MoveActive);

        kit.World.SuspendIdleNpcMove(mob, NowMs(kit));

        Assert.Empty(mob.MovePath);
        Assert.False(mob.MoveSegmentDirty);
        Assert.Equal(x, mob.X);
        Assert.Equal(y, mob.Y);
        Assert.Equal(z, mob.Z);
    }
}