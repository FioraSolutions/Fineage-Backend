using System.Collections.Concurrent;
using System.Reflection;
using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Testing;
using Fineage.Zone;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class AccountSessionLeaseWorkerTests
{
    [Fact]
    public async Task Idle_online_player_stays_in_session_when_worker_refreshes_without_movement()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("idle", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter("idle", "Idle", 0, 0, 0, out _));

        var bench = new WorldBench(LoadTestCombatSettings.Disabled, store: store);
        bench.World.StartPersistWorkers();
        BenchPlayer player = await bench.EnterAsync("idle", "Idle", clearRecorder: true);

        DateTimeOffset start = bench.Now();
        store.Clock = () => start.AddMilliseconds(CharacterSessionLease.LengthMs + 5_000);
        InvokeWorkerRefresh(bench.World);

        Assert.True(store.IsCharacterInSession(player.ObjectId));
        Assert.True(player.Session.InWorld);
    }

    /// <summary>PR #1643 test 2: lease takeover in DB detected on refresh kicks the old session.</summary>
    [Fact]
    public async Task Stolen_lease_refresh_ends_live_session_on_sim_drain()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("kick", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter("kick", "Kick", 0, 0, 0, out _));

        var bench = new WorldBench(LoadTestCombatSettings.Disabled, store: store);
        bench.World.StartPersistWorkers();
        BenchPlayer player = await bench.EnterAsync("kick", "Kick", clearRecorder: true);
        AccountSessionFence captured = player.Session.SessionFence;

        AccountSessionLeaseTestKit.AcquireLease(store, "kick", player.ObjectId);
        Assert.True(store.TryGetActiveSessionFence("kick", player.ObjectId, out AccountSessionFence now));
        Assert.NotEqual(captured.Generation, now.Generation);

        InvokeWorkerRefresh(bench.World);
        bench.World.RunOnWorldThread(() =>
        {
            int kicked = DrainStolenSessions(bench.World);
            Assert.Equal(1, kicked);
        });

        Assert.False(player.Session.InWorld);
    }

    /// <summary>PR #1643 test 3: new session survives a late stolen-lease report for an earlier fence.</summary>
    [Fact]
    public async Task Late_stolen_fence_report_does_not_kick_newer_session()
    {
        var bench = new WorldBench(LoadTestCombatSettings.Disabled);
        bench.World.StartPersistWorkers();
        BenchPlayer player = await bench.EnterAsync("late", "Late", clearRecorder: true);
        AccountSessionFence oldFence = player.Session.SessionFence;

        AccountSessionFence newFence = AccountSessionLeaseTestKit.AcquireLease(bench.Store, "late", player.ObjectId);
        InvokeSetSessionFence(player.Session, newFence);
        GetWorker(bench.World).TrackOnline(player.Session);

        bool kicked = false;
        bench.World.RunOnWorldThread(() =>
        {
            kicked = bench.World.EndSessionForStolenLease(
                player.ObjectId,
                new AccountSessionLeaseOnlineSession("late", player.ObjectId, oldFence).Fence);
        });

        Assert.False(kicked);
        Assert.True(player.Session.InWorld);
    }

    /// <summary>PR #1643 test 4: concurrent lease refresh and economy commits for many players avoid deadlock.</summary>
    [Fact]
    public async Task Two_hundred_players_concurrent_refresh_and_item_saves_finish_without_deadlock()
    {
        var store = MemoryAccountStore.InMemory();
        for (int i = 0; i < 200; i++)
        {
            string acct = $"p{i}";
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(acct, "hash", "salt", 1, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(acct, acct, 0, 0, 0, out _));
            AccountSessionLeaseTestKit.AcquireLease(store, acct, store.FindByName(acct, acct)!.Id);
        }

        var sessions = store.ListAllCharacters()
            .Select(c => new AccountSessionLeaseOnlineSession(
                c.Account,
                c.Id,
                store.TryGetActiveSessionFence(c.Account, c.Id, out var f) ? f : default))
            .Where(s => s.Fence.IsValid)
            .ToList();

        using var done = new ManualResetEventSlim(false);
        var refreshTask = Task.Run(() =>
        {
            for (int r = 0; r < 30; r++)
                store.RefreshAccountSessionLeasesOnline(sessions);
            done.Set();
        });

        var economyTask = Task.Run(() =>
        {
            foreach (var s in sessions)
            {
                var bag = new EconomyBagWrite(s.Account, s.CharacterId)
                {
                    SessionFence = s.Fence,
                    Inventory = store.FindById(s.Account, s.CharacterId)!.Items,
                };
                _ = store.CommitEconomy([], [bag]);
            }

            done.Set();
        });

        Assert.True(Task.WaitAll([refreshTask, economyTask], TimeSpan.FromSeconds(60)));
        Assert.True(done.Wait(TimeSpan.FromMilliseconds(100)));
    }

    /// <summary>PR #1643 test 5: hung refresh surfaces a watchdog stall alarm (shutdown drain covered by test 6).</summary>
    [Fact]
    public async Task Hung_refresh_triggers_stall_alarm_from_watchdog_without_db()
    {
        var inner = MemoryAccountStore.InMemory();
        var hanging = HangingRefreshStore.Wrap(inner);
        Assert.Equal(AddAccountStatus.Created, inner.TryAddAccount("alarm", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, inner.TryAddCharacter("alarm", "Alarm", 0, 0, 0, out _));

        var alarms = new List<string>();
        var worker = new AccountSessionLeaseWorker(hanging.Proxy, error: alarms.Add);
        var session = new ZoneSession();
        int objectId = inner.FindByName("alarm", "Alarm")!.Id;
        AccountSessionFence fence = AccountSessionLeaseTestKit.AcquireLease(inner, "alarm", objectId);
        session.BindAuth(objectId, "alarm", "Alarm", 0, fence, 0, 0);
        worker.TrackOnline(session);
        worker.Start();
        Assert.True(hanging.RefreshEntered.WaitOne(TimeSpan.FromSeconds(30)));

        await Task.Delay(TimeSpan.FromMilliseconds(CharacterSessionLease.WorkerStallAlarmAfterMs + 1_500));
        hanging.ReleaseRefresh.Set();
        Assert.Contains(alarms, message => message.Contains("ALARM account session lease worker stalled", StringComparison.Ordinal));
        worker.Dispose();
    }

    [Fact]
    public void Release_fails_twice_still_untracks_online_character()
    {
        var inner = MemoryAccountStore.InMemory();
        var failing = FailingReleaseStore.Wrap(inner);
        Assert.Equal(AddAccountStatus.Created, inner.TryAddAccount("fail", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, inner.TryAddCharacter("fail", "Fail", 0, 0, 0, out var created));
        AccountSessionFence fence = AccountSessionLeaseTestKit.AcquireLease(inner, "fail", created!.Id);

        var worker = new AccountSessionLeaseWorker(failing.Proxy);
        var session = new ZoneSession();
        session.BindAuth(created.Id, "fail", "Fail", 0, fence, 0, 0);
        worker.TrackOnline(session);
        worker.Start();
        worker.ReleaseAndWait("fail", created.Id, fence, TimeSpan.FromSeconds(5));
        worker.Dispose();
        Assert.Equal(2, failing.ReleaseAttempts);
        Assert.True(OnlineSessionCount(worker) == 0);
    }

    /// <summary>PR #1643 test 6: shutdown drains pending releases; failed releases still untrack.</summary>
    [Fact]
    public void Shutdown_drains_pending_releases_within_budget()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("bye", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter("bye", "Bye", 0, 0, 0, out var created));
        AccountSessionFence fence = AccountSessionLeaseTestKit.AcquireLease(store, "bye", created!.Id);

        var worker = new AccountSessionLeaseWorker(store);
        worker.Start();
        using var releaseStarted = new ManualResetEventSlim(false);
        Task releaseTask = Task.Run(() =>
        {
            releaseStarted.Set();
            worker.ReleaseAndWait("bye", created.Id, fence, TimeSpan.FromSeconds(30));
        });
        releaseStarted.Wait(TimeSpan.FromSeconds(5));
        worker.Dispose();
        Assert.True(releaseTask.Wait(TimeSpan.FromSeconds(5)));
        Assert.False(store.TryGetActiveSessionFence("bye", created.Id, out _));
    }

    static AccountSessionLeaseWorker GetWorker(ZoneWorld world) =>
        (AccountSessionLeaseWorker)typeof(ZoneWorld)
            .GetField("_sessionLeases", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(world)!;

    static void InvokeWorkerRefresh(ZoneWorld world)
    {
        MethodInfo? refresh = typeof(AccountSessionLeaseWorker).GetMethod(
            "TryRefreshAllOnline",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(refresh);
        refresh.Invoke(GetWorker(world), null);
    }

    static int DrainStolenSessions(ZoneWorld world) => GetWorker(world).DrainStolenSessions(world);

    static int OnlineSessionCount(AccountSessionLeaseWorker worker)
    {
        var online = (ConcurrentDictionary<int, AccountSessionLeaseOnlineSession>)typeof(AccountSessionLeaseWorker)
            .GetField("_online", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(worker)!;
        return online.Count;
    }

    static void InvokeSetSessionFence(ZoneSession session, AccountSessionFence fence)
    {
        MethodInfo? method = typeof(ZoneSession).GetMethod(
            "SetSessionFence",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        method.Invoke(session, [fence]);
    }

    class FailingReleaseStore : DispatchProxy
    {
        public MemoryAccountStore Inner = null!;
        public int ReleaseAttempts;
        public IAccountStore Proxy => (IAccountStore)(object)this;

        public static FailingReleaseStore Wrap(MemoryAccountStore inner)
        {
            var proxy = DispatchProxy.Create<IAccountStore, FailingReleaseStore>()!;
            var self = (FailingReleaseStore)(object)proxy;
            self.Inner = inner;
            return self;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IAccountStore.TryReleaseAccountSessionLease))
            {
                ReleaseAttempts++;
                if (ReleaseAttempts == 1)
                    throw new IOException("simulated release failure");
                return false;
            }

            return targetMethod.Invoke(Inner, args);
        }
    }

    class HangingRefreshStore : DispatchProxy
    {
        public MemoryAccountStore Inner = null!;
        public ManualResetEvent RefreshEntered = new(false);
        public ManualResetEvent ReleaseRefresh = new(false);
        public IAccountStore Proxy => (IAccountStore)(object)this;

        public static HangingRefreshStore Wrap(MemoryAccountStore inner)
        {
            var proxy = DispatchProxy.Create<IAccountStore, HangingRefreshStore>()!;
            var self = (HangingRefreshStore)(object)proxy;
            self.Inner = inner;
            return self;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IAccountStore.RefreshAccountSessionLeasesOnline))
            {
                RefreshEntered.Set();
                ReleaseRefresh.WaitOne();
                return Array.Empty<AccountSessionLeaseOnlineSession>();
            }

            return targetMethod.Invoke(Inner, args);
        }
    }
}