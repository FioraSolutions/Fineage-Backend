namespace Fineage.Security.Behavior;

public readonly record struct BehavioralFeatureSnapshot(
    int ActionCount,
    double MeanIntervalMilliseconds,
    double IntervalStdDevMilliseconds,
    double IntervalCoefficientOfVariation,
    int DistinctPathCells,
    int RouteLoopRepeats,
    long SessionDurationMilliseconds,
    string ActivityContext)
{
    public static BehavioralFeatureSnapshot Empty(long sessionDurationMs) =>
        new(0, 0, 0, double.PositiveInfinity, 0, 0, sessionDurationMs, "idle");
}