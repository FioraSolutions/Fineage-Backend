using Fineage.Zone.Geo;
using Fineage.Zone.Movement;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>FIN-945 PR B: swim legs clamp to 700 u, skip geo pathfinding, Z interpolates without ground snap.</summary>
public sealed class WaterMovementTests
{
    const int X0 = 100;
    const int Y0 = 40;
    const int Z0 = 0;

    static GeoEngine FlatGeo()
    {
        var geo = new GeoEngine();
        geo.SetRegion(20, 18, GeoEngine.Region.Flat1(96));
        return geo;
    }

    [Fact]
    public async Task Swim_click_2000u_clamps_dest_no_pathfind_and_Z_interpolates()
    {
        var geo = FlatGeo();
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, geo: geo);
        bench.World.Water = new WaterZones([(50, 3000, 0, 80, -300, 300)]);
        var p = await bench.EnterAsync(classId: 0, race: 0, x: X0, y: Y0, z: Z0, clearRecorder: true);

        Assert.True(bench.World.Water.IsInWater(p.Player.X, p.Player.Y, p.Player.Z));
        p.Player.InWater = true;
        p.Player.Running = true;

        int z0 = p.Player.Z;
        int groundAtStart = geo.GetHeight(p.Player.X, p.Player.Y, z0);
        const int farX = X0 + 2000;
        int farZ = z0 - 80;
        p.Player.MoveLastTickMs = bench.Now().ToUnixTimeMilliseconds();
        Assert.Null(await bench.World.TryMoveAsync(p.Session, farX, Y0, farZ, CancellationToken.None));

        Assert.False(p.Player.PathfindPending);
        Assert.True(p.Player.MoveActive);
        Assert.Empty(bench.World.PathfindQueueSnapshot());

        int destX = p.Player.MoveDestX;
        int destZ = p.Player.MoveDestZ;
        double planned = MovementGeoPolicy.PlanarDistance(X0, Y0, destX, p.Player.MoveDestY);
        Assert.InRange(planned, MovementGeoPolicy.WaterMaxMoveLength - 2, MovementGeoPolicy.WaterMaxMoveLength + 1);
        Assert.NotEqual(farX, destX);
        Assert.NotEqual(farZ, destZ);
        Assert.NotEqual(groundAtStart, destZ);

        Assert.True(p.Player.MoveActive);
        bool zChanged = false;
        for (int i = 0; i < 60 && p.Player.MoveActive; i++)
        {
            int priorZ = p.Player.Z;
            bench.World.StepSimulationWithoutEconomyWait();
            if (p.Player.Z != priorZ)
                zChanged = true;
        }

        Assert.True(zChanged);
        Assert.NotEqual(geo.GetHeight(p.Player.X, p.Player.Y, p.Player.Z), p.Player.Z);
    }
}