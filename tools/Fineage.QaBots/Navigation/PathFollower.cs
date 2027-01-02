using Fineage.QaBots.Motors;

namespace Fineage.QaBots.Navigation;

/// <summary>Forward-only progression along a precomputed route; replans only on explicit triggers.</summary>
public sealed class PathFollower
{
    PathGoal _goal;
    IReadOnlyList<(int X, int Y, int Z)> _route = [];
    int _waypointIndex;
    float _lastRemaining = float.MaxValue;
    DateTimeOffset _lastProgressAt;
    DateTimeOffset _stuckSince;
    bool _stuckClockRunning;

    public static readonly TimeSpan StuckProgressWindow = TimeSpan.FromSeconds(2.5);

    public PathFollower(PathGoal initialGoal) => _goal = initialGoal;

    public PathGoal Goal => _goal;

    public IReadOnlyList<(int X, int Y, int Z)> Route => _route;

    public int WaypointIndex => _waypointIndex;

    public void SetRoute(PathGoal goal, IReadOnlyList<(int X, int Y, int Z)> route)
    {
        _goal = goal;
        _route = route.Count > 0 ? route : [(goal.X, goal.Y, goal.Z)];
        _waypointIndex = _route.Count > 1 ? 1 : 0;
        ResetProgressClock();
    }

    public bool ShouldReplan(
        PathGoal newGoal,
        int posX,
        int posY,
        int posZ,
        int legDestX,
        int legDestY,
        int legDestZ,
        bool legFailed,
        bool doorStateChanged)
    {
        if (!GoalsEqual(newGoal, _goal))
            return true;
        if (doorStateChanged)
            return true;
        if (legFailed)
            return true;
        if (MotorGeometry.Distance2d(posX, posY, legDestX, legDestY) > 64 + MotorGeometry.Distance2d(legDestX, legDestY, CurrentLegDestination().X, CurrentLegDestination().Y))
        {
            int offLeg = DistancePointToSegment2d(posX, posY, CurrentLegStart(), CurrentLegDestination());
            if (offLeg > 64)
                return true;
        }

        _ = posZ;
        return false;
    }

    public (int X, int Y, int Z) CurrentLegStart()
    {
        if (_route.Count == 0)
            return (_goal.X, _goal.Y, _goal.Z);
        int i = Math.Max(0, _waypointIndex - 1);
        return _route[i];
    }

    public (int X, int Y, int Z) CurrentLegDestination()
    {
        if (_route.Count == 0)
            return (_goal.X, _goal.Y, _goal.Z);
        int i = Math.Min(_waypointIndex, _route.Count - 1);
        return _route[i];
    }

    public bool TryGetNextLeg(int posX, int posY, int posZ, out int legX, out int legY, out int legZ)
    {
        legX = legY = legZ = 0;
        while (TryAdvanceLeg(posX, posY, posZ))
        {
        }

        if (IsAtGoal(posX, posY, posZ))
            return false;

        var dest = CurrentLegDestination();
        legX = dest.X;
        legY = dest.Y;
        legZ = dest.Z;
        return !MotorGeometry.IsArrived(posX, posY, posZ, legX, legY, legZ);
    }

    public bool TryAdvanceLeg(int posX, int posY, int posZ)
    {
        var leg = CurrentLegDestination();
        if (!MotorGeometry.IsArrived(posX, posY, posZ, leg.X, leg.Y, leg.Z))
            return false;
        if (_waypointIndex < _route.Count - 1)
        {
            _waypointIndex++;
            ResetProgressClock();
        }

        return true;
    }

    public bool IsAtGoal(int x, int y, int z) => _goal.Contains(x, y, z);

    public float RemainingPolylineLength(int posX, int posY)
    {
        if (_route.Count == 0)
            return 0f;
        float sum = 0f;
        int startIndex = Math.Max(0, _waypointIndex - 1);
        (int prevX, int prevY) = startIndex == _waypointIndex ? (posX, posY) : (_route[startIndex].X, _route[startIndex].Y);
        for (int i = Math.Max(1, _waypointIndex); i < _route.Count; i++)
        {
            var node = _route[i];
            sum += MotorGeometry.Distance2d(prevX, prevY, node.X, node.Y);
            prevX = node.X;
            prevY = node.Y;
        }

        var leg = CurrentLegDestination();
        sum += MotorGeometry.Distance2d(posX, posY, leg.X, leg.Y);
        return sum;
    }

    public bool RegisterProgress(int posX, int posY, TimeProvider time)
    {
        float remaining = RemainingPolylineLength(posX, posY);
        var now = time.GetUtcNow();
        if (remaining + 8 < _lastRemaining)
        {
            _lastRemaining = remaining;
            _lastProgressAt = now;
            _stuckClockRunning = false;
            return true;
        }

        if (!_stuckClockRunning)
        {
            _stuckClockRunning = true;
            _stuckSince = now;
        }

        return now - _stuckSince < StuckProgressWindow;
    }

    public void BacktrackOneWaypoint()
    {
        if (_waypointIndex > 1)
            _waypointIndex--;
        ResetProgressClock();
    }

    public void ResetProgressClock()
    {
        _lastRemaining = float.MaxValue;
        _stuckClockRunning = false;
    }

    static bool GoalsEqual(PathGoal a, PathGoal b) =>
        a.X == b.X && a.Y == b.Y && a.Z == b.Z && a.Radius2d == b.Radius2d;

    static int DistancePointToSegment2d(int px, int py, (int X, int Y, int Z) a, (int X, int Y, int Z) b)
    {
        long ax = a.X, ay = a.Y, bx = b.X, by = b.Y;
        long dx = bx - ax, dy = by - ay;
        if (dx == 0 && dy == 0)
            return MotorGeometry.Distance2d(px, py, a.X, a.Y);
        double t = ((px - ax) * dx + (py - ay) * dy) / (double)(dx * dx + dy * dy);
        t = Math.Clamp(t, 0, 1);
        int cx = (int)Math.Round(ax + t * dx);
        int cy = (int)Math.Round(ay + t * dy);
        return MotorGeometry.Distance2d(px, py, cx, cy);
    }
}