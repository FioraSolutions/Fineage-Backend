namespace Fineage.QaBots.Motors;

public enum MoveResultKind
{
    Arrived,
    Blocked,
    Interrupted,
    Refused,
    Dead,
}

public sealed record MoveResult(MoveResultKind Kind, string Detail, string? DiagnosticTrace = null)
{
    public static MoveResult Arrived(string detail = "arrived") => new(MoveResultKind.Arrived, detail);
    public static MoveResult Blocked(string detail, string? trace = null) => new(MoveResultKind.Blocked, detail, trace);
    public static MoveResult Interrupted(string detail) => new(MoveResultKind.Interrupted, detail);
    public static MoveResult Refused(string detail) => new(MoveResultKind.Refused, detail);
    public static MoveResult Dead(string detail = "dead") => new(MoveResultKind.Dead, detail);

    public Sdk.QaActionResult ToActionResult() =>
        Kind switch
        {
            MoveResultKind.Arrived => new Sdk.QaActionResult.Ok(Detail),
            MoveResultKind.Blocked => new Sdk.QaActionResult.Timeout(Detail),
            MoveResultKind.Interrupted => new Sdk.QaActionResult.Stopped("motor", Detail),
            MoveResultKind.Refused => new Sdk.QaActionResult.Refused("move", Detail),
            MoveResultKind.Dead => new Sdk.QaActionResult.Refused("dead", Detail),
            _ => new Sdk.QaActionResult.Timeout(Detail),
        };
}