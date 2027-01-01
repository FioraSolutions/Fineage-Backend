using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;
using Fineage.Zone.Geo;
using Xunit;

namespace Fineage.QaBots.Tests.Geo;

public sealed class QaPeaceZoneExitWalkTests
{
    const int AggroRange = 600;

    [Fact]
    public void Elven_plaza_hunt_step_is_not_unreachable_44600_46800()
    {
        var hunt = HuntingGroundSelector.ResolveHuntTarget(44595, 47538, -2992, playerLevel: 6, "elven_starting");
        Assert.False(hunt.AnchorX == 44600 && hunt.AnchorY == 46800);

        GeoEngine? geo = QaGeoPathProbe.TryLoadRegion("21_19.l2j");
        if (geo is null)
            return;

        int oz = QaGeoPathProbe.SnapGroundZ(geo, 44595, 47538, -2992);
        int hz = QaGeoPathProbe.SnapGroundZ(geo, hunt.AnchorX, hunt.AnchorY, hunt.AnchorZ);
        Assert.True(QaGeoEngine.IsStraightMoveReachable(44595, 47538, oz, hunt.AnchorX, hunt.AnchorY, hz)
            || QaGeoPathProbe.HasReachablePath(geo, 44595, 47538, oz, hunt.AnchorX, hunt.AnchorY, hz));
    }

    [Fact]
    public void Simulate_cedric_hall_spawn_reaches_reachable_outdoor_gremlin()
    {
        GeoEngine? geo = QaGeoPathProbe.TryLoadRegion("17_25.l2j");
        if (geo is null)
            return;

        SimulatePeaceExit(
            -71_288,
            258_440,
            -3148,
            playerLevel: 7,
            "ti_gremlins",
            (x, y, z) => StarterTempleExits.IsInTalkingIslandCedricTrainingArea(x, y, z),
            geo);
    }

    [Fact]
    public void Mage_at_door_targets_outdoor_leg_not_back_inside_school()
    {
        var peace = new QaPeaceZoneExitProgress();
        peace.SyncFromPosition(-88_576, 248_162, -3568);
        Assert.Equal(QaMageSchoolExitPhase.DoorCleared, peace.MageSchool);

        var hunt = HuntingGroundSelector.ResolveHuntTarget(
            -88_576,
            248_162,
            -3568,
            playerLevel: 1,
            "ti_einhovant_outskirts",
            peaceExit: peace);

        Assert.True(hunt.AnchorY <= 248_162);
        Assert.False(hunt.AnchorY > 249_000);
    }

    [Fact]
    public void Mage_inside_school_targets_southbound_exit_step_not_northeast_wall_hop()
    {
        var hunt = HuntingGroundSelector.ResolveHuntTarget(-88961, 249278, -3568, playerLevel: 1, "ti_einhovant_outskirts");
        Assert.True(hunt.AnchorY < 249278);
        Assert.False(hunt.AnchorX == -86_706 && hunt.AnchorY == 252_106);
    }

    [Fact]
    public void Simulate_mage_peace_exit_reaches_outdoor_mob_spawn()
    {
        GeoEngine? geo = QaGeoPathProbe.TryLoadRegion("17_25.l2j");
        if (geo is null)
            return;

        foreach ((int sx, int sy, int sz) in new[] { (-89_005, 249_980, -3568), (-89_272, 249_752, -3568), (-88_961, 249_278, -3568) })
        {
            SimulatePeaceExit(
                sx,
                sy,
                sz,
                playerLevel: 1,
                "ti_einhovant_outskirts",
                (x, y, z) => StarterTempleExits.IsInsideTalkingIslandMageStarter(x, y, z)
                    || QaTiMageStarterPeace.Contains(x, y, z),
                geo);
        }

        SimulatePeaceExit(
            -88576,
            248162,
            -3568,
            playerLevel: 1,
            "ti_einhovant_outskirts",
            (x, y, z) => StarterTempleExits.IsInsideTalkingIslandMageStarter(x, y, z)
                || QaTiMageStarterPeace.Contains(x, y, z),
            geo);
    }

    [Fact]
    public void Simulate_elven_village_exit_reaches_outdoor_mob_spawn()
    {
        GeoEngine? geo = QaGeoPathProbe.TryLoadRegion("21_19.l2j");
        if (geo is null)
            return;

        foreach ((int x, int y, int z) in new[] { (44595, 47538, -2992), (45331, 47517, -2992) })
        {
            SimulatePeaceExit(
                x,
                y,
                z,
                playerLevel: 6,
                "elven_starting",
                ElvenVillageExits.IsInsideElvenVillagePeace,
                geo);
        }
    }

    static void SimulatePeaceExit(
        int startX,
        int startY,
        int startZ,
        int playerLevel,
        string groundId,
        Func<int, int, int, bool> stillInsidePeace,
        GeoEngine geo)
    {
        int x = startX;
        int y = startY;
        int z = QaGeoPathProbe.SnapGroundZ(geo, startX, startY, startZ);
        HuntingGround ground = HuntingGroundSelector.Require(groundId);
        var peaceProgress = new QaPeaceZoneExitProgress();
        int prevX = x;
        int prevY = y;

        for (int step = 0; step < 32 && stillInsidePeace(x, y, z); step++)
        {
            var hunt = HuntingGroundSelector.ResolveHuntTarget(x, y, z, playerLevel, groundId, peaceExit: peaceProgress);
            int tx = hunt.AnchorX;
            int ty = hunt.AnchorY;
            int tz = QaGeoPathProbe.SnapGroundZ(geo, tx, ty, hunt.AnchorZ);
            Assert.NotEqual((x, y), (tx, ty));

            var path = geo.FindPath(x, y, z, tx, ty, tz);
            Assert.NotNull(path);
            Assert.True(path!.Count > 1, $"no geo path at {x},{y} toward {tx},{ty}");

            var node = path[1];
            int fromZ = z;
            int toZ = QaGeoPathProbe.SnapGroundZ(geo, node.X, node.Y, node.Z);
            Assert.True(ConsecutiveMoveCheck(geo, x, y, fromZ, node.X, node.Y, toZ));
            prevX = x;
            prevY = y;
            x = node.X;
            y = node.Y;
            z = toZ;
            Assert.False((x, y) == (prevX, prevY));
        }

        Assert.False(stillInsidePeace(x, y, z), $"still inside peace at {x},{y},{z} after simulated exit");

        Assert.True(
            QaHuntingSpawnAnchorResolver.TryGetNearestReachableMobSpawn(ground, x, y, z, playerLevel, out _, out int sx, out int sy, out int sz),
            "no outdoor mob spawn resolved after exit");
        int dist = MotorGeometry.Distance2d(x, y, sx, sy);
        Assert.InRange(dist, 0, AggroRange * 4);
    }

    static bool ConsecutiveMoveCheck(GeoEngine geo, int ox, int oy, int oz, int tx, int ty, int tz)
    {
        geo.MoveCheck(ox, oy, oz, tx, ty, tz, out bool blocked);
        if (!blocked)
            return true;
        return QaGeoPathProbe.HasReachablePath(geo, ox, oy, oz, tx, ty, tz);
    }
}