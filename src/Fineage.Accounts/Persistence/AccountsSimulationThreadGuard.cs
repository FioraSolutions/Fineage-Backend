using Fineage.Protocol.Telemetry;

namespace Fineage.Accounts.Persistence;

/// <summary>
/// Set by the zone simulation loop so durable Postgres opens on the tick thread are observable (#1576, #1589).
/// </summary>
public static class AccountsSimulationThreadGuard
{
    [ThreadStatic] static int t_depth;
    [ThreadStatic] static int t_bootHotPostgresDepth;

    public static bool Active => t_depth > 0;

    /// <summary>True while <see cref="EnterBootHotPostgresScope"/> is held on this thread.</summary>
    public static bool BootHotPostgresScopeActive => t_bootHotPostgresDepth > 0;

    public static void Enter() => t_depth++;

    public static void Exit()
    {
        if (t_depth > 0)
            t_depth--;
    }

    /// <summary>
    /// Narrow allowlist: Postgres opens during store construction/import before the zone simulation loop runs.
    /// Call only from <see cref="PostgresAccountStore"/> boot paths, not from gameplay handlers.
    /// </summary>
    public static IDisposable EnterBootHotPostgresScope()
    {
        t_bootHotPostgresDepth++;
        return new BootHotPostgresScope();
    }

    sealed class BootHotPostgresScope : IDisposable
    {
        public void Dispose()
        {
            if (t_bootHotPostgresDepth > 0)
                t_bootHotPostgresDepth--;
        }
    }

    /// <summary>When set, invoked after telemetry when hot Postgres I/O runs under the simulation marker.</summary>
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
    /// Every <see cref="PostgresAccountStore"/> pool open outside the boot allowlist must run off the simulation step (#1589).
    /// </summary>
    public static void AssertHotPostgresNotOnSimulationThread(string operation)
    {
        if (!Active || BootHotPostgresScopeActive)
            return;
        string label = string.IsNullOrEmpty(operation) ? "unknown" : operation;
        ReportPostgresAccess(label);
        throw new InvalidOperationException(
            $"Postgres account store I/O must not run on the simulation thread ({label})");
    }

    /// <summary>
    /// Account session lease refresh, release, and active-fence reads must run off the simulation step (#1586).
    /// </summary>
    public static void AssertLeaseIoNotOnSimulationThread(string operation)
    {
        if (!Active || BootHotPostgresScopeActive)
            return;
        string label = string.IsNullOrEmpty(operation) ? "unknown" : operation;
        ReportPostgresAccess(label);
        throw new InvalidOperationException(
            $"account session lease must not run on the simulation thread ({label})");
    }
}