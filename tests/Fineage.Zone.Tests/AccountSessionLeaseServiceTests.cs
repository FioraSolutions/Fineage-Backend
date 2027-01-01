using Fineage.Accounts;
using Fineage.Accounts.Persistence;
using Fineage.Game.Economy;
using Fineage.Login;
using Fineage.Testing;
using Fineage.Zone;
using Fineage.Zone.Simulation;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>#1586: session lease refresh/release off the simulation thread.</summary>
public sealed class AccountSessionLeaseServiceTests
{
    [Fact]
    public void Session_lease_store_methods_forbid_simulation_thread_access()
    {
        var store = MemoryAccountStore.InMemory();
        var created = Character(store, "guard", "Hero");
        AccountSessionFence fence = AccountSessionLeaseTestKit.AcquireLease(store, created.Account, created.Id);

        SimulationThreadMarker.Enter();
        try
        {
            Assert.Throws<InvalidOperationException>(() =>
                store.TryRefreshAccountSessionLease(created.Account, fence));
            Assert.Throws<InvalidOperationException>(() =>
                store.TryGetActiveSessionFence(created.Account, created.Id, out _));
            Assert.Throws<InvalidOperationException>(() =>
                store.TryReleaseAccountSessionLease(created.Account, created.Id, fence));
        }
        finally
        {
            SimulationThreadMarker.Exit();
        }
    }

    [Fact]
    public void Lease_service_heartbeat_runs_off_calling_thread()
    {
        var store = MemoryAccountStore.InMemory();
        var created = Character(store, "heartbeat", "Hero");
        AccountSessionFence fence = AccountSessionLeaseTestKit.AcquireLease(store, created.Account, created.Id);
        var service = new AccountSessionLeaseService(store);
        service.Start();
        try
        {
            int callerThread = Environment.CurrentManagedThreadId;
            service.QueueHeartbeat(created.Account, created.Id, fence);
            Assert.True(service.Drain(TimeSpan.FromSeconds(3)));
            Assert.NotEqual(callerThread, service.LastWorkerThreadId);
            Assert.True(service.TryRefresh(created.Account, created.Id, fence));
        }
        finally
        {
            service.Stop();
        }
    }

    [Fact]
    public void Lease_service_release_and_superseded_fence_checks_run_on_worker()
    {
        var store = MemoryAccountStore.InMemory();
        var created = Character(store, "rel", "Hero");
        AccountSessionFence fence = AccountSessionLeaseTestKit.AcquireLease(store, created.Account, created.Id);
        var service = new AccountSessionLeaseService(store);
        service.Start();
        try
        {
            Assert.False(service.IsCapturedLeaseSuperseded(created.Account, created.Id, fence));
            Assert.True(service.Release(created.Account, created.Id, fence));
            Assert.False(store.TryGetActiveSessionFence(created.Account, created.Id, out _));
        }
        finally
        {
            service.Stop();
        }
    }

    static CharacterRecord Character(MemoryAccountStore store, string account, string name)
    {
        var login = new LoginService(
            store,
            ZoneHandoffTestKit.HandoffStore(store, ZoneHandoffTestKit.AllocateZoneId()),
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));
        var played = login.Play(account, "secretsecret1", name, HumanClasses.Fighter);
        Assert.True(played.Ok, played.Message);
        return store.FindById(played.Value!.Account, played.Value.CharacterId)!;
    }
}