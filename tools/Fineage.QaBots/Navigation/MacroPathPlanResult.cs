namespace Fineage.QaBots.Navigation;

public sealed class MacroPathPlanResult
{
    MacroPathPlanResult(MacroPathPlanStatus status, IReadOnlyList<MacroPathStep> steps, long adenaSpent, float totalCost)
    {
        Status = status;
        Steps = steps;
        AdenaSpent = adenaSpent;
        TotalCost = totalCost;
    }

    public MacroPathPlanStatus Status { get; }
    public IReadOnlyList<MacroPathStep> Steps { get; }
    public long AdenaSpent { get; }
    public float TotalCost { get; }

    public static MacroPathPlanResult Unreachable() => new(MacroPathPlanStatus.Unreachable, [], 0, float.PositiveInfinity);

    public static MacroPathPlanResult MissingGeo() => new(MacroPathPlanStatus.MissingGeodata, [], 0, float.PositiveInfinity);

    public static MacroPathPlanResult Found(IReadOnlyList<MacroPathStep> steps, long adenaSpent, float totalCost) =>
        new(MacroPathPlanStatus.Found, steps, adenaSpent, totalCost);
}