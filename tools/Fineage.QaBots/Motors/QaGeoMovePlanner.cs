using Fineage.QaBots.Oracle;

namespace Fineage.QaBots.Motors;

/// <summary>GeoEngine path waypoints for QA MoveToMotor (same data as ZoneWorld).</summary>
public static class QaGeoMovePlanner
{
    public static IReadOnlyList<(int X, int Y, int Z)>? TryPlanPath(int ox, int oy, int oz, int tx, int ty, int tz)
    {
        if (!QaGeoEngine.HasPath(ox, oy, oz, tx, ty, tz))
            return null;

        var geo = QaGeoEngine.Instance;
        if (geo is null)
            return null;

        oz = QaGeoEngine.SnapGroundZ(ox, oy, oz);
        tz = QaGeoEngine.SnapGroundZ(tx, ty, tz);
        var path = geo.FindPath(ox, oy, oz, tx, ty, tz);
        if (path is null || path.Count <= 1)
            return null;

        return path;
    }
}