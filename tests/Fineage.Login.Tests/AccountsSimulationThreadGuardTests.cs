using Fineage.Accounts.Persistence;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>#1589: simulation-thread Postgres guard on hot <see cref="Fineage.Accounts.PostgresAccountStore"/> paths.</summary>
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
    public void AssertHotPostgres_notifies_and_throws_when_guard_active()
    {
        int invokes = 0;
        var previous = AccountsSimulationThreadGuard.OnPostgresAccessWhileSimulationActive;
        try
        {
            AccountsSimulationThreadGuard.OnPostgresAccessWhileSimulationActive = _ => invokes++;
            AccountsSimulationThreadGuard.Enter();
            var ex = Assert.Throws<InvalidOperationException>(() =>
                AccountsSimulationThreadGuard.AssertHotPostgresNotOnSimulationThread(nameof(AssertHotPostgres_notifies_and_throws_when_guard_active)));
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
    public void Boot_hot_postgres_scope_skips_enforcement_while_simulation_marker_active()
    {
        AccountsSimulationThreadGuard.Enter();
        try
        {
            using (AccountsSimulationThreadGuard.EnterBootHotPostgresScope())
            {
                AccountsSimulationThreadGuard.AssertHotPostgresNotOnSimulationThread("boot-import");
                AccountsSimulationThreadGuard.AssertLeaseIoNotOnSimulationThread("boot-import");
            }

            Assert.Throws<InvalidOperationException>(() =>
                AccountsSimulationThreadGuard.AssertHotPostgresNotOnSimulationThread("runtime"));
        }
        finally
        {
            AccountsSimulationThreadGuard.Exit();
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