using Fineage.Protocol.Telemetry;

namespace Fineage.Accounts.Persistence;

/// <summary>
/// Set by the zone simulation loop so durable Postgres opens on the tick thread are observable (#1576, #1589).
/// Zone session lease heartbeats, enter confirmation, and release run on
/// <c>fineage-account-session-lease</c> (#1586); these durable entry points must not be called from the step thread:
/// <see cref="IAccountStore.TryConfirmAccountSessionLeaseAtEnter"/>,
/// <see cref="IAccountStore.RefreshAccountSessionLeasesOnline"/>, and sim-thread
/// <see cref="IAccountStore.TryRefreshAccountSessionLease"/> / <see cref="IAccountStore.TryReleaseAccountSessionLease"/>.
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
}