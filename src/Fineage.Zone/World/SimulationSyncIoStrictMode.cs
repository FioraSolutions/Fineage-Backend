namespace Fineage.Zone.World;

/// <summary>
/// When enabled, synchronous <see cref="Fineage.Accounts.IAccountStore"/> calls on the simulation step throw
/// instead of only being recorded. Tests enable this explicitly; production and live zones leave it off.
/// </summary>
internal static class SimulationSyncIoStrictMode
{
    static volatile bool _enabledForTests;

    public static bool Enabled => _enabledForTests;

    internal static void SetEnabledForTests(bool enabled) => _enabledForTests = enabled;
}