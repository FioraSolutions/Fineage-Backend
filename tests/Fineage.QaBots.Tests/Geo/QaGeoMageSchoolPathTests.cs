using Fineage.QaBots.Navigation;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Tests.Navigation;
using Fineage.Zone.Geo;
using Xunit;

namespace Fineage.QaBots.Tests.Geo;

public sealed class QaGeoMageSchoolPathTests
{
    const int SchoolX = -89000;
    const int SchoolY = 249288;
    const int SchoolZ = -3340;

    [Fact]
    public void Mage_school_spawn_has_geo_path_to_outdoor_hunt_anchor()
    {
        GeoEngine geo = QaGeoTestGate.RequireEngine();
        Environment.SetEnvironmentVariable("FINEAGE_GEODATA_DIR", QaGeoPathProbe.FindGeoDir());
        int oz = QaGeoPathProbe.SnapGroundZ(geo, SchoolX, SchoolY, SchoolZ);
        var hunt = HuntingGroundSelector.ResolveHuntTarget(SchoolX, SchoolY, SchoolZ, playerLevel: 1, "ti_einhovant_outskirts");
        Assert.False(QaTiMageStarterPeace.Contains(hunt.AnchorX, hunt.AnchorY, hunt.AnchorZ));
        var plan = new PathPlanner(geo).Plan(
            SchoolX,
            SchoolY,
            oz,
            PathGoal.Point(hunt.AnchorX, hunt.AnchorY, hunt.AnchorZ));
        Assert.Equal(PathPlanStatus.Found, plan.Status);
    }
}