using Fineage.QaBots.Oracle;
using Fineage.Zone.Geo;
using Xunit;

namespace Fineage.QaBots.Tests.Geo;

public sealed class QaGeoElvenHuntPathTests
{
    [Fact]
    public void Elven_hunt_position_reaches_nearest_red_keltir_spawn()
    {
        GeoEngine? geo = QaGeoPathProbe.TryLoadRegion("21_19.l2j");
        if (geo is null)
            return;

        const int hx = 41980;
        const int hy = 44974;
        int hz = QaGeoPathProbe.SnapGroundZ(geo, hx, hy, -3480);
        var ground = HuntingGroundSelector.Require("elven_starting");
        Assert.True(QaHuntingSpawnAnchorResolver.TryGetNearestReachableMobSpawn(
            ground,
            hx,
            hy,
            hz,
            playerLevel: 6,
            out int mobId,
            out int tx,
            out int ty,
            out int tz));
        Assert.Equal(20534, mobId);
        Assert.True(QaGeoPathProbe.HasReachablePath(geo, hx, hy, hz, tx, ty, tz));
        Assert.InRange(
            Fineage.QaBots.Motors.MotorGeometry.Distance2d(hx, hy, tx, ty),
            1000,
            2000);
    }
}