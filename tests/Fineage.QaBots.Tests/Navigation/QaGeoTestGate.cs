using Fineage.QaBots.Tests.Geo;
using Fineage.Zone.Geo;
using Xunit;

namespace Fineage.QaBots.Tests.Navigation;

static class QaGeoTestGate
{
    public static GeoEngine RequireEngine()
    {
        string? dir = QaGeoPathProbe.FindGeoDir();
        Assert.False(string.IsNullOrEmpty(dir), "FINEAGE_GEODATA_DIR / data/geodata is required for navigation tests (never skip)");
        var geo = GeoEngine.LoadDirectory(dir!);
        Assert.True(geo.RegionCount > 0, "geodata directory has no loaded regions");
        return geo;
    }
}