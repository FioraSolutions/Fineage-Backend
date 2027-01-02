using Fineage.QaBots.Navigation;
using Fineage.Zone.Geo;

namespace Fineage.QaBots.Oracle;

/// <summary>Optional repo geodata for QA path reachability (same files as ZoneWorld).</summary>
public static class QaGeoEngine
{
    static readonly object LoadGate = new();
    static GeoEngine? _engine;
    static bool _loadAttempted;

    public static bool InstanceHasGeo(GeoEngine geo, int worldX, int worldY) => geo.HasGeo(worldX, worldY);

    public static GeoEngine? Instance
    {
        get
        {
            lock (LoadGate)
            {
                if (_loadAttempted)
                    return _engine;
                _loadAttempted = true;
                string? dir = FindGeoDir();
                if (dir == null)
                    return null;
                _engine = GeoEngine.LoadDirectory(dir);
                return _engine;
            }
        }
    }

    public static int SnapGroundZ(int x, int y, int hintZ)
    {
        GeoEngine? geo = Instance;
        if (geo is null || !geo.HasGeo(x, y))
            return hintZ;
        return geo.GetHeight(x, y, hintZ);
    }

    public static bool IsStraightMoveReachable(int ox, int oy, int oz, int tx, int ty, int tz)
    {
        GeoEngine? geo = Instance;
        if (geo is null)
            return true;
        if (!geo.HasGeo(ox, oy) || !geo.HasGeo(tx, ty))
            return false;
        oz = SnapGroundZ(ox, oy, oz);
        tz = SnapGroundZ(tx, ty, tz);
        geo.MoveCheck(ox, oy, oz, tx, ty, tz, out bool blocked);
        return !blocked;
    }

    public static bool HasPath(int ox, int oy, int oz, int tx, int ty, int tz)
    {
        GeoEngine? geo = Instance;
        if (geo is null)
            return false;
        oz = SnapGroundZ(ox, oy, oz);
        tz = SnapGroundZ(tx, ty, tz);
        return QaGeoNavigation.HasRoute(ox, oy, oz, PathGoal.Point(tx, ty, tz));
    }

    static string? FindGeoDir()
    {
        string? env = Environment.GetEnvironmentVariable("FINEAGE_GEODATA_DIR");
        if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env))
            return env;

        string root = AcisClassSkillOracle.FindRepoRoot();
        string repoGeo = Path.Combine(root, "data", "geodata");
        if (Directory.Exists(repoGeo))
            return repoGeo;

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
}