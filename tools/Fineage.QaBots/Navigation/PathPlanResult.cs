namespace Fineage.QaBots.Navigation;

public sealed class PathPlanResult
{
    public static PathPlanResult MissingGeo() => new(PathPlanStatus.MissingGeodata, []);

    public static PathPlanResult Unreachable() => new(PathPlanStatus.Unreachable, []);


    public static PathPlanResult Found(IReadOnlyList<(int X, int Y, int Z)> waypoints, int expandedNodes = 0) =>
        new(PathPlanStatus.Found, waypoints, expandedNodes);

    public static PathPlanResult LimitReached(int expandedNodes = 0) =>
        new(PathPlanStatus.LimitReached, [], expandedNodes);

    PathPlanResult(PathPlanStatus status, IReadOnlyList<(int X, int Y, int Z)> waypoints, int expandedNodes = 0)
    {
        Status = status;
        Waypoints = waypoints;
        ExpandedNodes = expandedNodes;
    }

    public PathPlanStatus Status { get; }
    public IReadOnlyList<(int X, int Y, int Z)> Waypoints { get; }
    public int ExpandedNodes { get; }
}