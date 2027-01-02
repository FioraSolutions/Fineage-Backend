namespace Fineage.QaBots.Navigation;

public sealed record PathStuckReport(
    int X,
    int Y,
    int Z,
    int LegDestX,
    int LegDestY,
    int LegDestZ,
    int WaypointIndex,
    string Reason,
    bool MoveCheckClaimedClear,
    string? ServerDetail);