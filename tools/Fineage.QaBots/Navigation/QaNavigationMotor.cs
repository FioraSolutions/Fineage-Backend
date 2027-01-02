using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;
using Fineage.Zone.Geo;

namespace Fineage.QaBots.Navigation;

/// <summary>PathPlanner + PathFollower session wired for <see cref="MoveToMotor"/>.</summary>
public sealed class QaNavigationMotor
{
    readonly PathCellPenalties _penalties = new();
    readonly PathFollower _follower;
    PathPlanner? _planner;
    bool _doorStateChanged;

    public QaNavigationMotor(PathGoal initialGoal) => _follower = new PathFollower(initialGoal);

    public PathFollower Follower => _follower;

    public PathCellPenalties Penalties => _penalties;

    public event Action<PathStuckReport>? StuckReported;

    public void NotifyDoorStateChanged() => _doorStateChanged = true;

    public async Task<bool> EnsureRouteAsync(int ox, int oy, int oz, PathGoal goal, CancellationToken ct)
    {
        GeoEngine? geo = QaGeoEngine.Instance;
        if (geo is null)
            return false;

        _planner ??= new PathPlanner(geo, penalties: _penalties);
        var leg = _follower.CurrentLegDestination();
        if (_follower.Route.Count > 0
            && !_follower.ShouldReplan(
                goal,
                ox,
                oy,
                oz,
                leg.X,
                leg.Y,
                leg.Z,
                legFailed: false,
                doorStateChanged: _doorStateChanged))
        {
            _doorStateChanged = false;
            return true;
        }

        _doorStateChanged = false;
        PathPlanResult plan = await _planner.PlanAsync(ox, oy, oz, goal, ct);
        if (plan.Status != PathPlanStatus.Found)
            return false;
        _follower.SetRoute(goal, plan.Waypoints);
        return true;
    }

    public bool TryGetNextLeg(int posX, int posY, int posZ, out int legX, out int legY, out int legZ)
    {
        legX = legY = legZ = 0;
        while (_follower.TryAdvanceLeg(posX, posY, posZ))
        {
        }

        if (_follower.IsAtGoal(posX, posY, posZ))
            return false;

        var dest = _follower.CurrentLegDestination();
        legX = dest.X;
        legY = dest.Y;
        legZ = dest.Z;
        return !MotorGeometry.IsArrived(posX, posY, posZ, legX, legY, legZ);
    }

    public void OnLegFailed(int posX, int posY, int posZ, int legX, int legY, int legZ, string? serverDetail, GeoEngine geo, TimeProvider time)
    {
        geo.MoveCheck(posX, posY, posZ, legX, legY, legZ, out bool blocked);
        bool moveCheckClear = !blocked;
        StuckReported?.Invoke(new PathStuckReport(
            posX,
            posY,
            posZ,
            legX,
            legY,
            legZ,
            _follower.WaypointIndex,
            "leg_failed",
            moveCheckClear,
            serverDetail));

        var segment = new List<(int X, int Y, int Z)>
        {
            _follower.CurrentLegStart(),
            (legX, legY, legZ),
        };
        _penalties.MarkSegmentExpensive(segment, geo, PathPlanner.StuckExtraCostDefault, TimeSpan.FromSeconds(60), time);
        _follower.BacktrackOneWaypoint();
    }

    public bool HandleStuck(int posX, int posY, int posZ, TimeProvider time, GeoEngine geo)
    {
        if (_follower.RegisterProgress(posX, posY, time))
            return false;

        var leg = _follower.CurrentLegDestination();
        StuckReported?.Invoke(new PathStuckReport(
            posX,
            posY,
            posZ,
            leg.X,
            leg.Y,
            leg.Z,
            _follower.WaypointIndex,
            "no_polyline_progress",
            false,
            null));

        _penalties.MarkSegmentExpensive(
            [_follower.CurrentLegStart(), leg],
            geo,
            PathPlanner.StuckExtraCostDefault,
            TimeSpan.FromSeconds(60),
            time);
        _follower.BacktrackOneWaypoint();
        return true;
    }
}