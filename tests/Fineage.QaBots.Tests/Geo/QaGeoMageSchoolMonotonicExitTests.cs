using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests.Geo;

public sealed class QaGeoMageSchoolMonotonicExitTests
{
    [Fact]
    public void QaLocalTwo_post_school_position_targets_school_exit_door_not_outdoor_leg()
    {
        const int x = -89_005;
        const int y = 249_980;
        const int z = -3568;

        var peace = new QaPeaceZoneExitProgress();
        var hunt = HuntingGroundSelector.ResolveHuntTarget(x, y, z, playerLevel: 1, "ti_einhovant_outskirts", peaceExit: peace);
        Assert.True(MageExitWalkAssert.ProgressTowardOutdoorMob(x, y, z, hunt));
        Assert.False(hunt.AnchorX == -86_706 && hunt.AnchorY == 252_106);
    }

    [Fact]
    public void Mage_at_road_leg_target_targets_outdoor_not_school_door()
    {
        const int roadX = -86_706;
        const int roadY = 252_106;
        const int z = -3716;

        var hunt = HuntingGroundSelector.ResolveHuntTarget(roadX, roadY, z, playerLevel: 1, "ti_einhovant_outskirts");

        Assert.False(StarterTempleExits.IsInsideTalkingIslandMageStarter(hunt.AnchorX, hunt.AnchorY, hunt.AnchorZ));
        Assert.False(hunt.AnchorX == -88_576 && hunt.AnchorY == 248_162);
    }
}