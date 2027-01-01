using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests.Oracle;

public sealed class QaLocalHuntTargetTests
{
    [Fact]
    public void Cedric_hall_spawn_does_not_target_unreachable_ti_village_road_gremlin()
    {
        var hunt = HuntingGroundSelector.ResolveHuntTarget(-71_288, 258_440, -3148, playerLevel: 7, "ti_gremlins");
        Assert.False(hunt.AnchorX == -71_300 && hunt.AnchorY == 259_500);
    }

    [Fact]
    public void QaLocalTwo_at_mage_exit_door_targets_outdoor_spawn_not_current_tile()
    {
        const int x = -88576;
        const int y = 248162;
        const int z = -3568;
        Assert.True(StarterTempleExits.IsInsideTalkingIslandMageStarter(x, y, z));

        var hunt = HuntingGroundSelector.ResolveHuntTarget(x, y, z, playerLevel: 1, "ti_gremlins");

        Assert.False(StarterTempleExits.IsInsideTalkingIslandMageStarter(hunt.AnchorX, hunt.AnchorY, hunt.AnchorZ));
        Assert.False(x == hunt.AnchorX && y == hunt.AnchorY);
        Assert.Contains(hunt.MobTemplateId, new[] { 20481, 20120, 20544 });
    }

    [Fact]
    public void QaLocalTwo_mage_spawn_resolves_nearby_ti_monster_anchor()
    {
        var peace = new QaPeaceZoneExitProgress();
        var hunt = HuntingGroundSelector.ResolveHuntTarget(
            -89005,
            249980,
            -3340,
            playerLevel: 1,
            "ti_gremlins",
            peaceExit: peace);

        Assert.Equal("ti_einhovant_outskirts", hunt.Ground.Id);
        Assert.Contains(hunt.MobTemplateId, new[] { 20481, 20120, 20544 });
        Assert.True(Fineage.QaBots.Tests.Geo.MageExitWalkAssert.ProgressTowardOutdoorMob(-89005, 249980, -3340, hunt));
        Assert.False(hunt.AnchorX == -86706 && hunt.AnchorY == 252106);
    }

    [Fact]
    public void QaLocalThree_elven_village_uses_forest_spawn_not_talking_island_catalog_anchor()
    {
        var hunt = HuntingGroundSelector.ResolveHuntTarget(42952, 46988, -3480, playerLevel: 6, "ti_gremlins");

        Assert.Equal("elven_starting", hunt.Ground.Id);
        Assert.Contains(hunt.MobTemplateId, new[] { 20469, 20509, 20534, 20537, 20530 });
        int distFromVillage = MotorGeometry.Distance2d(42952, 46988, hunt.AnchorX, hunt.AnchorY);
        int distFromTiAnchor = MotorGeometry.Distance2d(42952, 46988, hunt.Ground.HuntAnchorX, hunt.Ground.HuntAnchorY);
        Assert.True(distFromVillage < distFromTiAnchor);
        Assert.InRange(distFromVillage, 500, 4500);
    }

    [Fact]
    public void QaLocalThree_elf_newbie_start_has_l6_mob_within_aoe()
    {
        var hunt = HuntingGroundSelector.ResolveHuntTarget(39955, 50369, -3560, playerLevel: 6, "ti_gremlins");

        Assert.Equal("elven_starting", hunt.Ground.Id);
        int dist = MotorGeometry.Distance2d(39955, 50369, hunt.AnchorX, hunt.AnchorY);
        Assert.InRange(dist, 0, 1500);
    }

    [Fact]
    public void Elven_village_exit_polyline_when_hunt_anchor_is_outside_village()
    {
        const int x = 42952;
        const int y = 46988;
        const int z = -3480;
        var hunt = HuntingGroundSelector.ResolveHuntTarget(x, y, z, playerLevel: 6, null);
        Assert.Equal("elven_starting", hunt.Ground.Id);

        int destX = hunt.Ground.HuntAnchorX;
        int destY = hunt.Ground.HuntAnchorY;
        int destZ = hunt.Ground.HuntAnchorZ;
        if (QaHuntingSpawnAnchorResolver.TryGetNearestReachableMobSpawn(
                hunt.Ground,
                x,
                y,
                z,
                playerLevel: 6,
                out _,
                out int ax,
                out int ay,
                out int az)
            && !ElvenVillageExits.IsInsideElvenVillagePeace(ax, ay, az))
        {
            destX = ax;
            destY = ay;
            destZ = az;
        }

        var waypoints = ElvenVillageExits.ResolveApproachWaypoints(x, y, z, destX, destY, destZ);

        Assert.NotEmpty(waypoints);
        Assert.Contains(waypoints, w => w.X == 45366 && w.Y == 38626);
    }
}