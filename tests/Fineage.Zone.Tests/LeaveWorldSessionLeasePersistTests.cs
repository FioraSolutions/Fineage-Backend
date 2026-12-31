using System.Diagnostics;
using System.Reflection;
using Fineage.Accounts;
using Fineage.Login;
using Fineage.Testing;
using Fineage.Zone;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>SEC-4: logout must flush fenced snapshots before lease release; stale fences must not retry forever.</summary>
public sealed class LeaveWorldSessionLeasePersistTests
{
    [Fact]
    public async Task Failed_logout_flush_still_releases_the_session_lease()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var player = await bench.EnterAsync();
        Assert.True(bench.Store.TryGetActiveSessionFence(player.Session.Account, player.ObjectId, out _));

        bench.World.FailNextLogoutFlush = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            bench.World.LeaveAsync(player.Session, CancellationToken.None));

        Assert.False(bench.Store.TryGetActiveSessionFence(player.Session.Account, player.ObjectId, out _));
    }

    [Fact]
    public async Task Leave_with_background_persist_relogin_same_account_without_retry_loop()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        bench.World.StartCharacterSnapshots();
        try
        {
            var player = await bench.EnterAsync();
            int destX = player.Player.X + 120;
            Assert.Null(await bench.World.TryMoveAsync(player.Session, destX, player.Player.Y, player.Player.Z,
                CancellationToken.None));
            bench.World.StepSimulation();
            int expectedX = player.Player.X;

            await bench.World.LeaveAsync(player.Session, CancellationToken.None);

            Assert.Equal(expectedX, bench.Store.FindById(player.Session.Account, player.ObjectId)!.X);
            var relog = ZoneHandoffTestKit.NewRelogSession(player, bench.Store.Clock());
            Assert.True(await bench.World.TryEnterAsync(relog, CancellationToken.None), relog.EnterRefusal);
            Assert.Equal(expectedX, relog.X);
        }
        finally
        {
            bench.World.StopCharacterSnapshots();
        }
    }

    [Fact]
    public void Rejecting_store_makes_worker_flush_fail_when_snapshots_are_queued()
    {
        var inner = MemoryAccountStore.InMemory();
        var accounts = LeaveWorldFenceTestStores.RejectAllCharacterSaves(inner);
        var created = Character(inner, "reject", "Hero");
        var session = BoundSession(created, inner, out _);
        var worker = new CharacterPersistWorker(accounts);
        var persist = new ZoneCharacterPersist(accounts, worker);
        worker.Start();

        persist.SavePresence(session, 1, 2, 3, null);
        var flush = worker.RequestFlush(CharacterPersistWorker.CharacterDomain, created.Id);
        Assert.False(worker.WaitFlush(flush, TimeSpan.FromSeconds(5)));
        worker.Stop();
    }

    [Fact]
    public void Stale_fence_snapshots_are_dropped_instead_of_retrying_after_lease_release()
    {
        var store = MemoryAccountStore.InMemory();
        var created = Character(store, "leasedrop", "Hero");
        var session = BoundSession(created, store, out AccountSessionFence fence);
        var alwaysReject = LeaveWorldFenceTestStores.AlwaysRejectPresence(store);
        var errors = new List<string>();
        var warnings = new List<string>();
        var worker = new CharacterPersistWorker(alwaysReject, warnings.Add, errors.Add);
        var persist = new ZoneCharacterPersist(alwaysReject, worker);
        worker.Start();
        worker.Pause();

        persist.SavePresence(session, 9, 8, 7, null);
        Assert.True(store.TryReleaseAccountSessionLease(created.Account, created.Id, fence));

        worker.Resume();
        Assert.True(worker.Drain(TimeSpan.FromSeconds(3)));
        worker.Stop();

        Assert.DoesNotContain(errors, line => line.Contains("attempt=2", StringComparison.Ordinal));
        Assert.Contains(warnings, line =>
            line.Contains("persist snapshot dropped", StringComparison.Ordinal)
            && line.Contains($"character={created.Id}", StringComparison.Ordinal));
        Assert.DoesNotContain(errors, line =>
            line.Contains("store returned false", StringComparison.Ordinal) && line.Contains("attempt=", StringComparison.Ordinal));
    }

    [Fact]
    public void Released_lease_snapshots_fall_back_to_offline_fence_and_land()
    {
        var store = MemoryAccountStore.InMemory();
        var created = Character(store, "offline", "Mira");
        var session = BoundSession(created, store, out AccountSessionFence fence);
        var rejectValidFence = LeaveWorldFenceTestStores.RejectValidFence(store);
        var worker = new CharacterPersistWorker(rejectValidFence);
        var persist = new ZoneCharacterPersist(rejectValidFence, worker);
        worker.Start();
        worker.Pause();

        persist.SavePresence(session, 11, 22, 33, null);
        Assert.True(store.TryReleaseAccountSessionLease(created.Account, created.Id, fence));
        worker.Resume();
        Assert.True(worker.Drain(TimeSpan.FromSeconds(3)));
        worker.Stop();

        var saved = store.FindById(created.Account, created.Id)!;
        Assert.Equal(11, saved.X);
        Assert.Equal(22, saved.Y);
        Assert.Equal(33, saved.Z);
    }

    static ZoneSession BoundSession(CharacterRecord created, MemoryAccountStore store, out AccountSessionFence fence)
    {
        fence = AccountSessionLeaseTestKit.AcquireLease(store, created.Account, created.Id);
        var session = new ZoneSession();
        session.BindAuth(created.Id, created.Account, created.Name, created.ClassId, fence);
        return session;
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

static class LeaveWorldFenceTestStores
{
    public static IAccountStore RejectValidFence(IAccountStore inner) =>
        RejectValidFenceStore.Wrap(inner).Proxy;

    public static IAccountStore AlwaysRejectPresence(IAccountStore inner) =>
        AlwaysRejectPresenceStore.Wrap(inner).Proxy;

    public static IAccountStore RejectAllCharacterSaves(IAccountStore inner) =>
        RejectAllCharacterSavesStore.Wrap(inner).Proxy;

    class RejectValidFenceStore : DispatchProxy
    {
        public IAccountStore Inner = null!;
        public IAccountStore Proxy => (IAccountStore)(object)this;

        public static RejectValidFenceStore Wrap(IAccountStore inner)
        {
            var proxy = DispatchProxy.Create<IAccountStore, RejectValidFenceStore>()!;
            ((RejectValidFenceStore)(object)proxy).Inner = inner;
            return (RejectValidFenceStore)(object)proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod != null
                && args is { Length: > 2 }
                && targetMethod.Name.StartsWith("TrySave", StringComparison.Ordinal)
                && args[2] is AccountSessionFence fence
                && fence.IsValid)
                return false;
            return targetMethod!.Invoke(Inner, args);
        }
    }

    class RejectAllCharacterSavesStore : DispatchProxy
    {
        public IAccountStore Inner = null!;
        public IAccountStore Proxy => (IAccountStore)(object)this;

        public static RejectAllCharacterSavesStore Wrap(IAccountStore inner)
        {
            var proxy = DispatchProxy.Create<IAccountStore, RejectAllCharacterSavesStore>()!;
            ((RejectAllCharacterSavesStore)(object)proxy).Inner = inner;
            return (RejectAllCharacterSavesStore)(object)proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod != null && targetMethod.Name.StartsWith("TrySave", StringComparison.Ordinal))
                return false;
            return targetMethod!.Invoke(Inner, args);
        }
    }

    class AlwaysRejectPresenceStore : DispatchProxy
    {
        public IAccountStore Inner = null!;
        public IAccountStore Proxy => (IAccountStore)(object)this;

        public static AlwaysRejectPresenceStore Wrap(IAccountStore inner)
        {
            var proxy = DispatchProxy.Create<IAccountStore, AlwaysRejectPresenceStore>()!;
            ((AlwaysRejectPresenceStore)(object)proxy).Inner = inner;
            return (AlwaysRejectPresenceStore)(object)proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IAccountStore.TrySavePresence))
                return false;
            return targetMethod!.Invoke(Inner, args);
        }
    }
}