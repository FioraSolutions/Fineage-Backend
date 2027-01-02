namespace Fineage.QaBots.Navigation;

public enum WorldRoutePlanStatus
{
    Found,
    Unreachable,
    MissingGeodata,
    NotNeeded,
}

public sealed class WorldRoutePlan
{
    WorldRoutePlan(WorldRoutePlanStatus status, IReadOnlyList<WorldRouteLeg> legs, long adenaBudgetUsed, float macroCost)
    {
        Status = status;
        Legs = legs;
        AdenaBudgetUsed = adenaBudgetUsed;
        MacroCost = macroCost;
    }

    public WorldRoutePlanStatus Status { get; }
    public IReadOnlyList<WorldRouteLeg> Legs { get; }
    public long AdenaBudgetUsed { get; }
    public float MacroCost { get; }

    public static WorldRoutePlan NotNeeded() => new(WorldRoutePlanStatus.NotNeeded, [], 0, 0);

    public static WorldRoutePlan MissingGeo() => new(WorldRoutePlanStatus.MissingGeodata, [], 0, float.PositiveInfinity);

    public static WorldRoutePlan Unreachable() => new(WorldRoutePlanStatus.Unreachable, [], 0, float.PositiveInfinity);

    public static WorldRoutePlan Found(IReadOnlyList<WorldRouteLeg> legs, long adenaUsed, float macroCost) =>
        new(WorldRoutePlanStatus.Found, legs, adenaUsed, macroCost);
}