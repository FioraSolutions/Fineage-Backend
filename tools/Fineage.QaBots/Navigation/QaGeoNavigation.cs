using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;
using Fineage.Zone.Geo;

namespace Fineage.QaBots.Navigation;

public static class QaGeoNavigation
{
    /// <summary>Next LOS-smoothed leg toward <paramref name="goal"/> from the bot position.</summary>
    public const int MaxClientMoveLeg2d = 3_500;

    public static bool TryPlanNextLeg(int ox, int oy, int oz, PathGoal goal, out int legX, out int legY, out int legZ)
    {
        legX = legY = legZ = 0;
        GeoEngine? geo = QaGeoEngine.Instance;
        if (geo is null)
            return false;

        var planner = new PathPlanner(geo);
        PathPlanResult plan = planner.Plan(ox, oy, oz, goal);
        if (plan.Status != PathPlanStatus.Found || plan.Waypoints.Count < 2)
            return false;

        foreach (var node in plan.Waypoints.Skip(1))
        {
            int nz = QaGeoEngine.SnapGroundZ(node.X, node.Y, node.Z);
            if (MotorGeometry.IsArrived(ox, oy, oz, node.X, node.Y, nz))
                continue;
            int dist = MotorGeometry.Distance2d(ox, oy, node.X, node.Y);
            if (dist <= MaxClientMoveLeg2d)
            {
                legX = node.X;
                legY = node.Y;
                legZ = nz;
                return true;
            }

            break;
        }

        var end = plan.Waypoints[^1];
        int gz = QaGeoEngine.SnapGroundZ(end.X, end.Y, end.Z);
        (int tx, int ty) = StepToward(ox, oy, end.X, end.Y, MaxClientMoveLeg2d);
        geo.MoveCheck(ox, oy, oz, tx, ty, gz, out bool blocked);
        if (blocked)
            return false;
        legX = tx;
        legY = ty;
        legZ = QaGeoEngine.SnapGroundZ(tx, ty, gz);
        return !MotorGeometry.IsArrived(ox, oy, oz, legX, legY, legZ);
    }

    public static bool TryCapMoveStep(int ox, int oy, int oz, int tx, int ty, int tz, out int legX, out int legY, out int legZ)
    {
        legX = legY = legZ = 0;
        GeoEngine? geo = QaGeoEngine.Instance;
        if (geo is null)
            return false;
        tz = QaGeoEngine.SnapGroundZ(tx, ty, tz);
        int dist = MotorGeometry.Distance2d(ox, oy, tx, ty);
        if (dist <= MaxClientMoveLeg2d)
        {
            legX = tx;
            legY = ty;
            legZ = tz;
            return !MotorGeometry.IsArrived(ox, oy, oz, legX, legY, legZ);
        }

        (int stepX, int stepY) = StepToward(ox, oy, tx, ty, MaxClientMoveLeg2d);
        geo.MoveCheck(ox, oy, oz, stepX, stepY, tz, out bool blocked);
        if (blocked)
            return false;
        legX = stepX;
        legY = stepY;
        legZ = QaGeoEngine.SnapGroundZ(stepX, stepY, tz);
        return !MotorGeometry.IsArrived(ox, oy, oz, legX, legY, legZ);
    }

    static (int X, int Y) StepToward(int fromX, int fromY, int toX, int toY, int maxStep2d)
    {
        long dx = toX - fromX;
        long dy = toY - fromY;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist <= maxStep2d)
            return (toX, toY);
        double scale = maxStep2d / dist;
        return (
            fromX + (int)Math.Round(dx * scale),
            fromY + (int)Math.Round(dy * scale));
    }

    public static bool HasRoute(int ox, int oy, int oz, PathGoal goal)
    {
        GeoEngine? geo = QaGeoEngine.Instance;
        if (geo is null)
            return false;
        return new PathPlanner(geo).Plan(ox, oy, oz, goal, allowHeavySearch: false).Status == PathPlanStatus.Found;
    }
}