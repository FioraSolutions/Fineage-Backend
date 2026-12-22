namespace Fineage.Security.Behavior;

/// <summary>
/// Enforcement is intentionally absent from this assembly. This type exists so tests can assert the
/// observe-only surface area does not grow enforcement APIs by accident.
/// </summary>
public static class BehavioralObserveOnlyGuard
{
    public static IReadOnlyList<string> ForbiddenTypeNameFragments { get; } =
    [
        "Enforce",
        "BanPlayer",
        "KickPlayer",
        "ChallengePlayer",
    ];

    public static bool AssemblyIsObserveOnly() =>
        typeof(BehavioralObserveOnlyGuard).Assembly.GetExportedTypes()
            .All(t => ForbiddenTypeNameFragments.All(f => !t.Name.Contains(f, StringComparison.Ordinal)));
}