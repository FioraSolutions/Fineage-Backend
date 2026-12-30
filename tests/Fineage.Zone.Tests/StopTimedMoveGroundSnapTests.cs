using System.Reflection;
using Fineage.Game.Services;
using Fineage.Zone;
using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>#1545: authoritative geodata Z when timed movement stops mid-leg.</summary>
public sealed class StopTimedMoveGroundSnapTests
{
    const int Ground = 96;

    internal static GeoEngine BlockGeo(int bx, int by, Func<int, int, (short H, byte Nswe)> cell, short flat = Ground)
    {
        var region = GeoEngine.Region.Flat1(flat);
        region.SetComplexBlock(bx, by, cell);
        var geo = new GeoEngine();
        geo.SetRegion(20, 18, region);
        return geo;
    }

    /// <summary>Hill (cx 0-2), downslope (3-5), flat low ground (6+).</summary>
    internal static GeoEngine SlopeGeo() => BlockGeo(0, 0, (cx, _) =>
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

    internal static GeoEngine MultiGeo()
    {
        static short PackL2j(int h) => (short)(((h << 1) & 0xFFF0) | (GeoEngine.All & 0x0F));
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        for (int bx = 0; bx < 256; bx++)
            for (int by = 0; by < 256; by++)
            {
                if (bx == 0 && by == 0)
                {
                    bw.Write((byte)2);
                    for (int cell = 0; cell < 64; cell++)
                    {
                        if (cell == 8)
                        {
                            bw.Write((byte)2);
                            bw.Write(PackL2j(Ground));
                            bw.Write(PackL2j(296));
                        }
                        else
                        {
                            bw.Write((byte)1);
                            bw.Write(PackL2j(Ground));
                        }
                    }
                }
                else
                {
                    bw.Write((byte)0);
                    bw.Write((short)Ground);
                }
            }

        var geo = new GeoEngine();
        geo.SetRegion(20, 18, GeoEngine.Region.ParseL2j(ms.ToArray()));
        return geo;
    }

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

    static void BroadcastNpcStop(ZoneWorld world, ZoneEntity npc) =>
        typeof(ZoneWorld).GetMethod("BroadcastNpcMove", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(world, [npc, npc.X, npc.Y, npc.Z]);

    static int Coord(object? value) => value switch
    {
        int i => i,
        uint u => (int)u,
        _ => Convert.ToInt32(value)
    };

    [Fact]
    public void Stop_on_downhill_snaps_to_geo_ground()
    {
        var geo = SlopeGeo();
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, geo: geo);
        var (_, player) = kit.EnterAsync().GetAwaiter().GetResult();
        long now = NowMs(kit);
        const int x = 100, y = 40;
        int expected = geo.GetHeight(x, y, 200);
        Assert.Equal(Ground, expected);
        kit.World.SetMoveActive(player, true);
        ArmMidLegMove(player, x, y, wrongZ: 200, 200, 40, Ground, now);
        kit.World.StopTimedMove(player);
        Assert.Equal(expected, player.Z);
    }

    [Fact]
    public void Stop_on_downslope_behind_hill_top_snaps_to_local_ground()
    {
        var geo = SlopeGeo();
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, geo: geo);
        var (_, player) = kit.EnterAsync(25, 1, 0, x: 72, y: 40, z: Ground).GetAwaiter().GetResult();
        long now = NowMs(kit);
        const int x = 72, y = 40;
        int expected = geo.GetHeight(x, y, 200);
        kit.World.SetMoveActive(player, true);
        ArmMidLegMove(player, x, y, wrongZ: 200, 200, 40, Ground, now);
        kit.World.StopTimedMove(player);
        Assert.Equal(expected, player.Z);
    }

    [Fact]
    public void Stop_while_swimming_leaves_z_unchanged()
    {
        var geo = SlopeGeo();
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, geo: geo);
        kit.World.Water = new WaterZones([(0, 10_000, 0, 10_000, -500, 500)]);
        var (_, player) = kit.EnterAsync(25, 1, 0, x: 100, y: 40, z: -200).GetAwaiter().GetResult();
        player.InWater = true;
        const int swimZ = -180;
        long now = NowMs(kit);
        kit.World.SetMoveActive(player, true);
        ArmMidLegMove(player, 100, 40, swimZ, 200, 40, Ground, now);
        kit.World.StopTimedMove(player);
        Assert.Equal(swimZ, player.Z);
    }

    [Fact]
    public void Wyvern_stop_in_the_air_leaves_z_unchanged()
    {
        var geo = SlopeGeo();
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, geo: geo);
        var (_, player) = kit.EnterAsync().GetAwaiter().GetResult();
        player.Mount = new MountState
        {
            Kind = PetMountKind.Wyvern,
            NpcId = 12621,
            WyvernRent = true,
            RunSpeed = 300,
            WalkSpeed = 100
        };
        const int airZ = 800;
        long now = NowMs(kit);
        kit.World.SetMoveActive(player, true);
        ArmMidLegMove(player, 100, 40, airZ, 200, 40, Ground, now);
        kit.World.StopTimedMove(player);
        Assert.Equal(airZ, player.Z);
    }

    [Fact]
    public void Stop_on_standing_npc_leaves_spawn_z_unchanged()
    {
        const int objectId = 9_000_042;
        var geo = SlopeGeo();
        var mob = new SpawnNpcDefinition(objectId, 20001, "Gremlin", 40, 40, 5000, 0,
            true, 1000, 120, 40, 60, 0, "", "Monster", 5);
        var map = SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["snap"] = new("snap", true, [mob])
        });
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, spawns: map, map: "snap", geo: geo);
        kit.EnterAsync(25, 1, 0, x: 40, y: 40, z: Ground).GetAwaiter().GetResult();
        Assert.True(kit.World.TryGetEntityById(objectId, out var npc));
        Assert.False(npc.MoveActive);
        const int datapackZ = 5000;
        npc.Z = datapackZ;
        kit.World.StopTimedMove(npc);
        Assert.Equal(datapackZ, npc.Z);
    }

    [Fact]
    public void Multilayer_under_bridge_stays_on_lower_floor()
    {
        var geo = MultiGeo();
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, geo: geo);
        var (_, player) = kit.EnterAsync(25, 1, 0, x: 8, y: 8, z: Ground).GetAwaiter().GetResult();
        long now = NowMs(kit);
        const int x = 24, y = 8;
        int floor = geo.GetHeight(x, y, Ground);
        Assert.Equal(Ground, floor);
        kit.World.SetMoveActive(player, true);
        ArmMidLegMove(player, x, y, wrongZ: 110, 8, 8, Ground, now);
        kit.World.StopTimedMove(player);
        Assert.Equal(floor, player.Z);
    }

    [Fact]
    public void Multilayer_on_bridge_stays_on_upper_floor()
    {
        var geo = MultiGeo();
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, geo: geo);
        var (_, player) = kit.EnterAsync(25, 1, 0, x: 24, y: 8, z: 296).GetAwaiter().GetResult();
        long now = NowMs(kit);
        const int x = 24, y = 8;
        int floor = geo.GetHeight(x, y, 296);
        Assert.Equal(296, floor);
        kit.World.SetMoveActive(player, true);
        ArmMidLegMove(player, x, y, wrongZ: 280, 8, 8, Ground, now);
        kit.World.StopTimedMove(player);
        Assert.Equal(floor, player.Z);
    }

    [Fact]
    public async Task Stop_then_resume_move_has_no_position_jump()
    {
        var geo = SlopeGeo();
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, geo: geo);
        var (bridge, _) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(25, 1, 0, x: 40, y: 40, z: Ground, level: 40);
        player.MoveLastTickMs = NowMs(kit);
        player.Running = true;
        Assert.Null(await kit.World.TryMoveAsync(session, 200, 40, Ground, CancellationToken.None));
        Assert.True(player.MoveActive);
        int sx = player.X, sy = player.Y, sz = player.Z;
        kit.World.StopMove(session);
        Assert.False(player.MoveActive);
        int afterStopX = player.X, afterStopY = player.Y, afterStopZ = player.Z;
        Assert.Equal(geo.GetHeight(afterStopX, afterStopY, sz), afterStopZ);
        Assert.Null(await kit.World.TryMoveAsync(session, 200, 40, Ground, CancellationToken.None));
        Assert.Equal(afterStopX, player.X);
        Assert.Equal(afterStopY, player.Y);
        Assert.Equal(afterStopZ, player.Z);
    }

    [Fact]
    public void GeoEngine_empty_stop_leaves_z_unchanged()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty);
        var (_, player) = kit.EnterAsync().GetAwaiter().GetResult();
        const int z = -3400;
        long now = NowMs(kit);
        kit.World.SetMoveActive(player, true);
        ArmMidLegMove(player, NetTestKit.ElfX, NetTestKit.ElfY, z, NetTestKit.ElfX + 500, NetTestKit.ElfY, z, now);
        kit.World.StopTimedMove(player);
        Assert.Equal(z, player.Z);
    }

    [Fact]
    public async Task StopMove_fanout_uses_snapped_z_for_owner_and_peer()
    {
        var geo = SlopeGeo();
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, geo: geo);
        var (session, player) = await kit.EnterAsync(25, 1, 0, x: 40, y: 40, z: Ground, level: 40);
        var (_, observer) = await kit.EnterAsync(25, 1, 0, x: 44, y: 40, z: Ground, level: 40);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        player.MoveLastTickMs = NowMs(kit);
        player.Running = true;
        Assert.Null(await kit.World.TryMoveAsync(session, 200, 40, Ground, CancellationToken.None));
        for (int i = 0; i < 4 && player.MoveActive; i++)
            kit.World.StepSimulationWithoutEconomyWait();
        rec.Calls.Clear();
        kit.World.StopMove(session);
        Assert.False(player.MoveActive);
        int snapped = player.Z;
        Assert.Equal(geo.GetHeight(player.X, player.Y, 200), snapped);

        var stops = rec.Of(nameof(IWorldEventPublisher.FanoutMoveState))
            .Where(a => Coord(a[3]) == Coord(a[6]) && Coord(a[4]) == Coord(a[7]))
            .ToList();
        Assert.NotEmpty(stops);
        foreach (var stop in stops)
        {
            Assert.Equal(snapped, Coord(stop[5]));
            Assert.Equal(snapped, Coord(stop[8]));
        }

        Assert.Contains(stops, s => ((IReadOnlyList<int>)s[0]!).Contains(observer.ObjectId));
    }

    [Fact]
    public async Task Npc_stop_broadcast_uses_snapped_z()
    {
        const int objectId = 9_000_043;
        var geo = SlopeGeo();
        var mob = new SpawnNpcDefinition(objectId, 20001, "Gremlin", 40, 40, Ground, 0,
            true, 1000, 120, 40, 60, 0, "", "Monster", 5);
        var map = SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["snap"] = new("snap", true, [mob])
        });
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, spawns: map, map: "snap", geo: geo);
        var (_, player) = await kit.EnterAsync(25, 1, 0, x: 40, y: 40, z: Ground);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.True(kit.World.TryGetEntityById(objectId, out var npc));
        const int x = 100, y = 40;
        long now = NowMs(kit);
        kit.World.SetMoveActive(npc, true);
        ArmMidLegMove(npc, x, y, wrongZ: 200, 200, 40, Ground, now);
        TrackWatcher(kit.World, player.ObjectId, npc.ObjectId);
        rec.Calls.Clear();
        kit.World.StopTimedMove(npc);
        int snapped = npc.Z;
        Assert.Equal(geo.GetHeight(x, y, 200), snapped);
        BroadcastNpcStop(kit.World, npc);
        var move = Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutMoveState)));
        Assert.Equal(snapped, Coord(move[5]));
        Assert.Equal(snapped, Coord(move[8]));
        Assert.Contains(player.ObjectId, (IReadOnlyList<int>)move[0]!);
    }
}