using Fineage.Zone.Geo;

namespace Fineage.QaBots.Tests.Geo;

static class QaGeoPathProbe
{
    public static string? FindGeoDir()
    {
        string? env = Environment.GetEnvironmentVariable("FINEAGE_GEODATA_DIR");
        if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env))
            return env;

        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null)
        {
            string p = Path.Combine(d.FullName, "data", "geodata");
            if (Directory.Exists(p))
                return p;
            d = d.Parent;
        }

        return null;
    }

    public static GeoEngine? TryLoadRegion(string regionFileName)
    {
        string? dir = FindGeoDir();
        if (dir == null)
            return null;
        if (!File.Exists(Path.Combine(dir, regionFileName)))
            return null;
        return GeoEngine.LoadDirectory(dir);
    }

    public static int SnapGroundZ(GeoEngine geo, int x, int y, int hintZ) =>
        geo.HasGeo(x, y) ? geo.GetHeight(x, y, hintZ) : hintZ;

    public static bool HasReachablePath(GeoEngine geo, int ox, int oy, int oz, int tx, int ty, int tz)
    {
        if (!geo.HasGeo(ox, oy) || !geo.HasGeo(tx, ty))
            return false;
        oz = SnapGroundZ(geo, ox, oy, oz);
        tz = SnapGroundZ(geo, tx, ty, tz);
        var path = geo.FindPath(ox, oy, oz, tx, ty, tz);
        return path is { Count: > 0 };
    }
}