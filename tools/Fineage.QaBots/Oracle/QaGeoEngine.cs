using Fineage.QaBots.Motors;
using Fineage.Zone.Geo;

namespace Fineage.QaBots.Oracle;

/// <summary>Optional repo geodata for QA path reachability (same files as ZoneWorld).</summary>
public static class QaGeoEngine
{
    static readonly object LoadGate = new();
    static GeoEngine? _engine;
    static bool _loadAttempted;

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
            return true;
        if (!geo.HasGeo(ox, oy) || !geo.HasGeo(tx, ty))
            return false;
        oz = SnapGroundZ(ox, oy, oz);
        tz = SnapGroundZ(tx, ty, tz);
        var path = geo.FindPath(ox, oy, oz, tx, ty, tz);
        return path is { Count: > 0 };
    }

    /// <summary>Next geo path node toward <paramref name="destX"/> that is strictly closer than the bot's current tile.</summary>
    public static bool TryResolveForwardPathStep(
        int fromX,
        int fromY,
        int fromZ,
        int destX,
        int destY,
        int destZ,
        out int stepX,
        out int stepY,
        out int stepZ,
        Sdk.QaFailedMoveCoordinateIgnore? failedMoveCoordinates = null,
        TimeProvider? time = null)
    {
        stepX = stepY = stepZ = 0;
        GeoEngine? geo = Instance;
        if (geo is null || !geo.HasGeo(fromX, fromY) || !geo.HasGeo(destX, destY))
            return false;

        TimeProvider clock = time ?? TimeProvider.System;
        fromZ = SnapGroundZ(fromX, fromY, fromZ);
        destZ = SnapGroundZ(destX, destY, destZ);
        var path = geo.FindPath(fromX, fromY, fromZ, destX, destY, destZ);
        if (path is not { Count: > 1 })
            return false;

        int fromDist = MotorGeometry.Distance2d(fromX, fromY, destX, destY);
        foreach (var node in path.Skip(1))
        {
            stepZ = SnapGroundZ(node.X, node.Y, node.Z);
            if (MotorGeometry.IsArrived(fromX, fromY, fromZ, node.X, node.Y, stepZ))
                continue;
            if (failedMoveCoordinates?.IsIgnored(node.X, node.Y, clock) == true)
                continue;

            int nodeDist = MotorGeometry.Distance2d(node.X, node.Y, destX, destY);
            if (nodeDist + MotorGeometry.GeodataCellUnits >= fromDist)
                continue;

            stepX = node.X;
            stepY = node.Y;
            return true;
        }

        return false;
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