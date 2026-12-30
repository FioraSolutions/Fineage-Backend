using Fineage.Game.Services;
using Fineage.Protocol;
using Fineage.Zone.Geo;
using Fineage.Zone.Interest;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>#1546: mid-move geodata Z follows 16 u geo cells (not AOI 3000).</summary>
public sealed class AdvanceMoveGeoHeightTests
{
    const int Ground = 96;

    static GeoEngine BlockGeo(int bx, int by, Func<int, int, (short H, byte Nswe)> cell, short flat = Ground) =>
        StopTimedMoveGroundSnapTests.BlockGeo(bx, by, cell, flat);

    static GeoEngine SlopeGeo() => StopTimedMoveGroundSnapTests.SlopeGeo();

    static GeoEngine MultiGeo() => StopTimedMoveGroundSnapTests.MultiGeo();


    static GeoEngine RampToBridgeGeo() => BlockGeo(0, 0, (cx, _) =>
    {
        short h = cx switch
        {
            < 5 => Ground,
            5 => 180,
            6 => 240,
            _ => 296
        };
        return (h, GeoEngine.All);
    });

    static NetTestKit Kit(GeoEngine geo)
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, geo: geo, aoi: new GridAoi(GridAoi.DefaultCellSize));
        kit.Record();
        return kit;
    }

    static void AssertGroundZ(GeoEngine geo, ZoneEntity e)
    {
        Assert.True(geo.HasGeo(e.X, e.Y));
        Assert.Equal(geo.GetHeight(e.X, e.Y, e.Z), e.Z);
    }

    static async Task RunAcrossAsync(NetTestKit kit, ZoneSession session, ZoneEntity player, int destX, int destY, int destZ, int maxSteps = 200)
    {
        player.MoveLastTickMs = kit.Now.ToUnixTimeMilliseconds();
        player.Running = true;
        Assert.Null(await kit.World.TryMoveAsync(session, destX, destY, destZ, CancellationToken.None));
        for (int i = 0; i < maxSteps && player.MoveActive; i++)
            kit.World.StepSimulationWithoutEconomyWait();
    }

    [Fact]
    public async Task Hill_run_start_and_end_same_height_Z_tracks_geo_cells()
    {
        var geo = SlopeGeo();
        var kit = Kit(geo);
        var (session, player) = await kit.EnterAsync(25, 1, 0, x: 32, y: 40, z: Ground);
        int maxZ = player.Z;
        long lastCell = -1;
        player.MoveLastTickMs = kit.Now.ToUnixTimeMilliseconds();
        player.Running = true;
        Assert.Null(await kit.World.TryMoveAsync(session, 112, 40, Ground, CancellationToken.None));
        for (int step = 0; step < 80 && player.MoveActive; step++)
        {
            kit.World.StepSimulationWithoutEconomyWait();
            long cell = Simulation.SpatialCells.KeyAt(player.X, player.Y, GeoEngine.CellSize);
            if (cell != lastCell)
            {
                AssertGroundZ(geo, player);
                lastCell = cell;
            }
            maxZ = Math.Max(maxZ, player.Z);
        }
        Assert.False(player.MoveActive);
        Assert.Equal(Ground, player.Z);
        Assert.True(maxZ >= 160, $"expected to climb the hill, maxZ={maxZ}");
    }

    [Fact]
    public async Task Under_bridge_stays_on_lower_floor_while_dest_is_upper()
    {
        var geo = MultiGeo();
        var kit = Kit(geo);
        var (session, player) = await kit.EnterAsync(25, 1, 0, x: 8, y: 8, z: Ground);
        await RunAcrossAsync(kit, session, player, 24, 8, Ground);
        Assert.Equal(Ground, player.Z);
        Assert.Equal(geo.GetHeight(player.X, player.Y, Ground), player.Z);
    }

    [Fact]
    public async Task Ramp_onto_bridge_reaches_upper_floor()
    {
        var geo = RampToBridgeGeo();
        var kit = Kit(geo);
        var (session, player) = await kit.EnterAsync(25, 1, 0, x: 8, y: 8, z: Ground);
        player.Running = true;
        await RunAcrossAsync(kit, session, player, 120, 8, 296);
        Assert.True(player.Z >= 250, $"expected upper deck, z={player.Z}");
        Assert.Equal(296, geo.GetHeight(player.X, player.Y, player.Z));
    }

    [Fact]
    public async Task Slow_walker_multiple_ticks_in_one_geo_cell_keep_ground_Z()
    {
        var geo = SlopeGeo();
        var kit = Kit(geo);
        var (session, player) = await kit.EnterAsync(25, 1, 0, x: 40, y: 40, z: Ground);
        player.BaseWalkSpeed = player.WalkSpeed = 15;
        player.Running = false;
        int startX = player.X;
        long cell0 = Simulation.SpatialCells.KeyAt(startX, 40, GeoEngine.CellSize);
        player.MoveLastTickMs = kit.Now.ToUnixTimeMilliseconds();
        Assert.Null(await kit.World.TryMoveAsync(session, startX + 6, 40, Ground, CancellationToken.None));
        int ticksInCell = 0;
        int z0 = player.Z;
        for (int i = 0; i < 8 && player.MoveActive; i++)
        {
            int beforeZ = player.Z;
            kit.World.StepSimulationWithoutEconomyWait();
            if (Simulation.SpatialCells.KeyAt(player.X, player.Y, GeoEngine.CellSize) == cell0)
            {
                Assert.Equal(beforeZ, player.Z);
                ticksInCell++;
            }
        }
        Assert.True(ticksInCell >= 2);
        Assert.Equal(z0, player.Z);
    }

    [Fact]
    public async Task Beach_to_water_and_back_transitions_once_each_way()
    {
        var geo = SlopeGeo();
        var kit = Kit(geo);
        kit.World.Water = new WaterZones([(70, 130, 0, 80, -300, 100)]);
        var (session, player) = await kit.EnterAsync(25, 1, 0, x: 40, y: 40, z: 15);
        int waterEntries = 0, waterExits = 0;
        bool wasInWater = kit.World.Water.IsInWater(player.X, player.Y, player.Z);
        player.MoveLastTickMs = kit.Now.ToUnixTimeMilliseconds();
        player.Running = true;
        Assert.Null(await kit.World.TryMoveAsync(session, 110, 40, -60, CancellationToken.None));
        for (int i = 0; i < 60; i++)
        {
            if (player.MoveActive)
                kit.World.StepSimulationWithoutEconomyWait();
            bool inWater = kit.World.Water.IsInWater(player.X, player.Y, player.Z);
            if (inWater && !wasInWater)
                waterEntries++;
            if (!inWater && wasInWater)
                waterExits++;
            wasInWater = inWater;
            if (!player.MoveActive && waterEntries > 0)
                break;
        }
        player.MoveLastTickMs = kit.Now.ToUnixTimeMilliseconds();
        Assert.Null(await kit.World.TryMoveAsync(session, 40, 40, 15, CancellationToken.None));
        for (int i = 0; i < 60 && (player.MoveActive || waterExits == 0); i++)
        {
            if (player.MoveActive)
                kit.World.StepSimulationWithoutEconomyWait();
            bool inWater = kit.World.Water.IsInWater(player.X, player.Y, player.Z);
            if (inWater && !wasInWater)
                waterEntries++;
            if (!inWater && wasInWater)
                waterExits++;
            wasInWater = inWater;
        }
        Assert.Equal(1, waterEntries);
        Assert.Equal(1, waterExits);
    }

    [Fact]
    public async Task Steep_downslope_no_hp_loss_and_validate_position_ok()
    {
        var geo = SlopeGeo();
        var kit = Kit(geo);
        var (session, player) = await kit.EnterAsync(25, 1, 0, x: 72, y: 40, z: Ground);
        int hp0 = player.CurHp;
        await RunAcrossAsync(kit, session, player, 200, 40, Ground);
        Assert.Equal(hp0, player.CurHp);
        Assert.False(kit.World.ValidateClientPosition(session, player.X, player.Y, player.Z, out _, out _));
    }

    [Fact]
    public async Task Geo_cell_key_zero_is_valid_height()
    {
        var geo = SlopeGeo();
        var kit = Kit(geo);
        var (session, player) = await kit.EnterAsync(25, 1, 0, x: 8, y: 8, z: Ground);
        Assert.Equal(0L, Simulation.SpatialCells.KeyAt(8, 8, GeoEngine.CellSize));
        await RunAcrossAsync(kit, session, player, 40, 8, Ground, maxSteps: 40);
        AssertGroundZ(geo, player);
        Assert.True(player.MoveGeoHeightCellValid);
    }

    [Fact]
    public async Task Negative_world_coordinates_snap_correctly()
    {
        var geo = SlopeGeo();
        var kit = Kit(geo);
        const int nx = -24;
        if (!geo.HasGeo(nx, 40))
            return;
        var (session, player) = await kit.EnterAsync(25, 1, 0, x: nx, y: 40, z: Ground);
        await RunAcrossAsync(kit, session, player, 40, 40, Ground);
        AssertGroundZ(geo, player);
        Assert.True(player.MoveGeoHeightCellValid);
    }

    [Fact]
    public async Task Swimming_mid_move_skips_ground_snap()
    {
        var geo = SlopeGeo();
        var kit = Kit(geo);
        kit.World.Water = new WaterZones([(0, 200, 0, 80, -500, 500)]);
        const int swimZ = -120;
        var (session, player) = await kit.EnterAsync(25, 1, 0, x: 100, y: 40, z: swimZ);
        player.MoveLastTickMs = kit.Now.ToUnixTimeMilliseconds();
        player.Running = true;
        Assert.Null(await kit.World.TryMoveAsync(session, 200, 40, swimZ, CancellationToken.None));
        for (int i = 0; i < 4 && player.MoveActive; i++)
        {
            kit.World.StepSimulationWithoutEconomyWait();
            Assert.Equal(swimZ, player.Z);
        }
    }

    [Fact]
    public void Wyvern_mid_move_skips_ground_snap()
    {
        var geo = SlopeGeo();
        var kit = Kit(geo);
        var (_, player) = kit.EnterAsync().GetAwaiter().GetResult();
        player.Mount = new MountState { Kind = PetMountKind.Wyvern, NpcId = 12621, WyvernRent = true, RunSpeed = 300 };
        const int airZ = 800;
        player.Z = airZ;
        kit.World.SetMoveActive(player, true);
        player.MoveDestX = 200;
        player.MoveDestY = 40;
        player.MoveDestZ = Ground;
        player.MoveLastTickMs = kit.Now.ToUnixTimeMilliseconds() - 250;
        kit.World.StepSimulationWithoutEconomyWait();
        Assert.InRange(player.Z, airZ - 2, airZ + 2);
    }

    [Fact]
    public void Boat_mid_move_skips_ground_snap()
    {
        var geo = SlopeGeo();
        var kit = Kit(geo);
        var (_, player) = kit.EnterAsync().GetAwaiter().GetResult();
        player.IsBoat = true;
        const int deckZ = 50;
        player.Z = deckZ;
        kit.World.SetMoveActive(player, true);
        player.MoveDestX = 200;
        player.MoveDestY = 40;
        player.MoveDestZ = Ground;
        player.MoveLastTickMs = kit.Now.ToUnixTimeMilliseconds() - 250;
        kit.World.StepSimulationWithoutEconomyWait();
        Assert.Equal(deckZ, player.Z);
    }
}