namespace Fineage.Zone.World;

/// <summary>
/// When enabled, synchronous <see cref="Fineage.Accounts.IAccountStore"/> calls on the simulation step throw
/// instead of only being recorded. Enabled in CI so regressions fail tests immediately.
/// </summary>
internal static class SimulationSyncIoStrictMode
{
    static readonly Lazy<bool> EnabledLazy = new(DetectCi);

    public static bool Enabled => EnabledLazy.Value;

    static bool DetectCi()
    {
        string? ci = Environment.GetEnvironmentVariable("CI");
        if (string.Equals(ci, "true", StringComparison.OrdinalIgnoreCase) || ci == "1")
            return true;
        return string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase);
    }
}