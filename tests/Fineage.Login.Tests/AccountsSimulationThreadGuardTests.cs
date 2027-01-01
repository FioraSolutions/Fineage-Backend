using Fineage.Accounts.Persistence;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>#1589a: simulation-thread Postgres observability hooks (strict enforcement is #1589b).</summary>
public sealed class AccountsSimulationThreadGuardTests
{
    [Fact]
    public void ReportPostgresAccess_is_noop_when_guard_inactive()
    {
        int invokes = 0;
        var previous = AccountsSimulationThreadGuard.OnPostgresAccessWhileSimulationActive;
        try
        {
            AccountsSimulationThreadGuard.OnPostgresAccessWhileSimulationActive = _ => invokes++;
            AccountsSimulationThreadGuard.ReportPostgresAccess(nameof(ReportPostgresAccess_is_noop_when_guard_inactive));
            Assert.Equal(0, invokes);
        }
        finally
        {
            AccountsSimulationThreadGuard.OnPostgresAccessWhileSimulationActive = previous;
        }
    }

    [Fact]
    public void ReportPostgresAccess_notifies_when_guard_active()
    {
        string? seen = null;
        var previous = AccountsSimulationThreadGuard.OnPostgresAccessWhileSimulationActive;
        try
        {
            AccountsSimulationThreadGuard.OnPostgresAccessWhileSimulationActive = op => seen = op;
            AccountsSimulationThreadGuard.Enter();
            AccountsSimulationThreadGuard.ReportPostgresAccess("TrySaveVitals");
            Assert.Equal("TrySaveVitals", seen);
        }
        finally
        {
            AccountsSimulationThreadGuard.Exit();
            AccountsSimulationThreadGuard.OnPostgresAccessWhileSimulationActive = previous;
        }
    }

    [Fact]
    public void AssertLeaseIo_notifies_and_throws_when_guard_active()
    {
        int invokes = 0;
        var previous = AccountsSimulationThreadGuard.OnPostgresAccessWhileSimulationActive;
        try
        {
            AccountsSimulationThreadGuard.OnPostgresAccessWhileSimulationActive = _ => invokes++;
            AccountsSimulationThreadGuard.Enter();
            var ex = Assert.Throws<InvalidOperationException>(() =>
                AccountsSimulationThreadGuard.AssertLeaseIoNotOnSimulationThread(nameof(AssertLeaseIo_notifies_and_throws_when_guard_active)));
            Assert.Equal(1, invokes);
            Assert.Contains("simulation thread", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            AccountsSimulationThreadGuard.Exit();
            AccountsSimulationThreadGuard.OnPostgresAccessWhileSimulationActive = previous;
        }
    }

    [Fact]
    public void Nested_enter_exit_restores_inactive()
    {
        AccountsSimulationThreadGuard.Enter();
        AccountsSimulationThreadGuard.Enter();
        AccountsSimulationThreadGuard.Exit();
        Assert.True(AccountsSimulationThreadGuard.Active);
        AccountsSimulationThreadGuard.Exit();
        Assert.False(AccountsSimulationThreadGuard.Active);
    }
}