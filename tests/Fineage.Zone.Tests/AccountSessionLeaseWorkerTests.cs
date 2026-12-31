using System.Reflection;
using Fineage.Accounts;
using Fineage.Testing;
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

    [Fact]
    public async Task Worker_logs_stall_alarm_when_refresh_stops_while_players_are_online()
    {
        var inner = MemoryAccountStore.InMemory();
        var failing = RefreshFailingStore.Wrap(inner);
        Assert.Equal(AddAccountStatus.Created, inner.TryAddAccount("alarm", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, inner.TryAddCharacter("alarm", "Alarm", 0, 0, 0, out _));

        var alarms = new List<string>();
        var worker = new AccountSessionLeaseWorker(failing.Proxy, error: alarms.Add);
        var session = new ZoneSession();
        int objectId = inner.FindByName("alarm", "Alarm")!.Id;
        AccountSessionFence fence = AccountSessionLeaseTestKit.AcquireLease(inner, "alarm", objectId);
        session.BindAuth(objectId, "alarm", "Alarm", 0, fence, 0, 0);
        worker.TrackOnline(session);
        worker.Start();

        failing.RefreshFault = new InvalidOperationException("refresh blocked for test");
        await Task.Delay(TimeSpan.FromMilliseconds(CharacterSessionLease.WorkerStallAlarmAfterMs + 1_000));
        Assert.Contains(alarms, message => message.Contains("ALARM account session lease worker stalled", StringComparison.Ordinal));
        worker.Dispose();
    }

    static void InvokeWorkerRefresh(ZoneWorld world)
    {
        object worker = typeof(ZoneWorld).GetField("_sessionLeases", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(world)!;
        MethodInfo? refresh = worker.GetType().GetMethod("RefreshAllOnline", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(refresh);
        refresh.Invoke(worker, null);
    }

    static int DrainStolenSessions(ZoneWorld world)
    {
        object worker = typeof(ZoneWorld).GetField("_sessionLeases", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(world)!;
        return (int)worker.GetType().GetMethod("DrainStolenSessions", BindingFlags.Instance | BindingFlags.Public)!
            .Invoke(worker, [world])!;
    }

    class RefreshFailingStore : DispatchProxy
    {
        public MemoryAccountStore Inner = null!;
        public Exception RefreshFault { get; set; } = new InvalidOperationException("refresh fault");
        public IAccountStore Proxy => (IAccountStore)(object)this;

        public static RefreshFailingStore Wrap(MemoryAccountStore inner)
        {
            var proxy = DispatchProxy.Create<IAccountStore, RefreshFailingStore>()!;
            var self = (RefreshFailingStore)(object)proxy;
            self.Inner = inner;
            return self;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IAccountStore.RefreshAccountSessionLeasesOnline))
                throw RefreshFault;
            return targetMethod.Invoke(Inner, args);
        }
    }
}