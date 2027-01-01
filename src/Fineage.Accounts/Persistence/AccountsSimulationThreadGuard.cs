using Fineage.Protocol.Telemetry;

namespace Fineage.Accounts.Persistence;

/// <summary>
/// Set by the zone simulation loop so durable Postgres opens on the tick thread are observable (#1576, #1589).
/// </summary>
public static class AccountsSimulationThreadGuard
{
    [ThreadStatic] static int t_depth;

    public static bool Active => t_depth > 0;

    public static void Enter() => t_depth++;

    public static void Exit()
    {
        if (t_depth > 0)
            t_depth--;
    }

    /// <summary>
    /// Optional hook (#1589b) when strict enforcement replaces telemetry-only measurement in #1589a.
    /// </summary>
    public static Action<string>? OnPostgresAccessWhileSimulationActive { get; set; }

    public static void ReportPostgresAccess(string operation)
    {
        if (!Active)
            return;

        string label = string.IsNullOrEmpty(operation) ? "unknown" : operation;
        FineageTelemetry.SimulationThreadPostgresAccess.Add(
            1,
            new KeyValuePair<string, object?>("operation", label));
        OnPostgresAccessWhileSimulationActive?.Invoke(label);
    }

    /// <summary>
    /// Account session lease refresh, release, and active-fence reads must run off the simulation step (#1586).
    /// </summary>
    public static void AssertLeaseIoNotOnSimulationThread(string operation)
    {
        if (!Active)
            return;
        string label = string.IsNullOrEmpty(operation) ? "unknown" : operation;
        ReportPostgresAccess(label);
        throw new InvalidOperationException(
            $"account session lease must not run on the simulation thread ({label})");
    }
}