using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests.Oracle;

public sealed class QaLocalHuntTargetTests
{
    [Fact]
    public void QaLocalTwo_mage_spawn_resolves_nearby_ti_monster_anchor()
    {
        var hunt = HuntingGroundSelector.ResolveHuntTarget(-89005, 249980, -3340, playerLevel: 1, "ti_gremlins");

        Assert.Equal("ti_einhovant_outskirts", hunt.Ground.Id);
        Assert.Contains(hunt.MobTemplateId, new[] { 20481, 20120, 20544 });
        int dist = MotorGeometry.Distance2d(-89005, 249980, hunt.AnchorX, hunt.AnchorY);
        Assert.InRange(dist, 2500, 5500);
        Assert.Equal(-86706, hunt.AnchorX);
        Assert.Equal(252106, hunt.AnchorY);
    }

    [Fact]
    public void QaLocalThree_elven_village_uses_forest_spawn_not_talking_island_catalog_anchor()
    {
        var hunt = HuntingGroundSelector.ResolveHuntTarget(42952, 46988, -3480, playerLevel: 6, "ti_gremlins");

        Assert.Equal("elven_starting", hunt.Ground.Id);
        Assert.Contains(hunt.MobTemplateId, new[] { 20469, 20509 });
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
        var hunt = HuntingGroundSelector.ResolveHuntTarget(42952, 46988, -3480, playerLevel: 6, null);
        var waypoints = ElvenVillageExits.ResolveApproachWaypoints(
            42952,
            46988,
            -3480,
            hunt.AnchorX,
            hunt.AnchorY,
            hunt.AnchorZ);

        Assert.NotEmpty(waypoints);
        Assert.Contains(waypoints, w => w.X == 45366 && w.Y == 38626);
    }
}