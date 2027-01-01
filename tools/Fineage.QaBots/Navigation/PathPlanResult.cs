namespace Fineage.QaBots.Navigation;

public sealed class PathPlanResult
{
    public static PathPlanResult MissingGeo() => new(PathPlanStatus.MissingGeodata, []);

    public static PathPlanResult Unreachable() => new(PathPlanStatus.Unreachable, []);

    public static PathPlanResult LimitReached() => new(PathPlanStatus.LimitReached, []);

    public static PathPlanResult Found(IReadOnlyList<(int X, int Y, int Z)> waypoints) =>
        new(PathPlanStatus.Found, waypoints);

    PathPlanResult(PathPlanStatus status, IReadOnlyList<(int X, int Y, int Z)> waypoints)
    {
        Status = status;
        Waypoints = waypoints;
    }

    public PathPlanStatus Status { get; }
    public IReadOnlyList<(int X, int Y, int Z)> Waypoints { get; }
}