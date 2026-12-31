namespace Fineage.Accounts.Persistence;

/// <summary>
/// Set by the zone simulation loop so durable Postgres opens on the tick thread are observable (#1576).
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

    /// <summary>Raised from durable Postgres opens while <see cref="Active"/>; the zone wires this to logs/telemetry.</summary>
    public static Action<string>? OnPostgresAccessWhileSimulationActive { get; set; }

    public static void ReportPostgresAccess(string operation)
    {
        if (!Active)
            return;
        OnPostgresAccessWhileSimulationActive?.Invoke(operation);
    }
}