using System.Diagnostics;
using System.Reflection;
using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Login;
using Fineage.Protocol.Telemetry;
using Fineage.Testing;
using Fineage.Zone;
using Fineage.Zone.World;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Zone.Tests;

public sealed class CharacterPersistWorkerTests
{
    [Fact]
    public void Snapshots_write_off_the_caller_thread_and_coalesce_to_the_latest_version()
    {
        var store = MemoryAccountStore.InMemory();
        var created = Character(store, "alice", "Aria");
        var counting = CountingStore.Wrap(store);
        var warnings = new List<string>();
        var worker = new CharacterPersistWorker(counting.Proxy, warnings.Add, warnings.Add);
        var persist = new ZoneCharacterPersist(counting.Proxy, worker);
        var session = BoundSession(created, store);
        worker.Start();
        worker.Pause();

        persist.SavePresence(session, 1, 2, 3, null);
        persist.SavePresence(session, 4, 5, 6, null);
        persist.SavePresence(session, 7, 8, 9, null);
        Assert.Equal(1, worker.PendingCount);
        Assert.Equal(0, counting.PresenceWrites);
        Assert.NotEqual(7, store.FindById(created.Account, created.Id)!.X);

        worker.Resume();
        worker.Drain(TimeSpan.FromSeconds(5));
        worker.Stop();

        var saved = store.FindById(created.Account, created.Id);
        Assert.Equal(7, saved!.X);
        Assert.Equal(8, saved.Y);
        Assert.Equal(9, saved.Z);
        Assert.Equal(1, counting.PresenceWrites);
        Assert.NotEqual(Environment.CurrentManagedThreadId, worker.LastWriterThreadId);
        Assert.Empty(warnings);
    }

    [Fact]
    public void Different_kinds_stay_in_version_order()
    {
        var store = MemoryAccountStore.InMemory();
        var created = Character(store, "bob", "Bram");
        var worker = new CharacterPersistWorker(store);
        var persist = new ZoneCharacterPersist(store, worker);
        worker.Start();
        worker.Pause();

        ZoneSession session = BoundSession(created, store);
        persist.SaveVitals(session, 11, 22, 33);
        persist.SaveProgress(session, 4, 50, 6, 400, 90, 200, 80, 100, 70);

        worker.Resume();
        worker.Drain(TimeSpan.FromSeconds(5));
        worker.Stop();

        var saved = store.FindById(created.Account, created.Id)!;
        Assert.Equal(4, saved.Level);
        Assert.Equal(90, saved.Hp);
        Assert.Equal(80, saved.Mp);
        Assert.Equal(70, saved.Cp);
    }

    [Fact]
    public void A_failed_snapshot_stays_pending_and_the_recovered_store_matches_the_latest()
    {
        var store = MemoryAccountStore.InMemory();
        var created = Character(store, "cara", "Cara");
        var flaky = FlakyPresenceStore.Wrap(store, failures: int.MaxValue);
        var errors = new List<string>();
        var worker = new CharacterPersistWorker(flaky.Proxy, errors.Add, errors.Add);
        var persist = new ZoneCharacterPersist(flaky.Proxy, worker);
        worker.Start();

        var session = BoundSession(created, store);
        persist.SavePresence(session, 1, 2, 3, null);
        var until = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 2;
        while (flaky.Attempts < 1 && Stopwatch.GetTimestamp() < until)
            Thread.Sleep(5);
        Assert.True(flaky.Attempts >= 1, "the store failure was not attempted");

        persist.SavePresence(session, 7, 8, 9, null);
        flaky.FailuresLeft = 0;
        Assert.True(worker.Drain(TimeSpan.FromSeconds(5)));
        worker.Stop();

        var saved = store.FindById(created.Account, created.Id);
        Assert.Equal(7, saved!.X);
        Assert.Equal(8, saved.Y);
        Assert.Equal(9, saved.Z);
        Assert.Contains(errors, line =>
            line.Contains($"character={created.Id}", StringComparison.Ordinal)
            && line.Contains("kind=SavePresence", StringComparison.Ordinal)
            && line.Contains("attempt=1", StringComparison.Ordinal)
            && line.Contains("IOException: presence update failed: disk full", StringComparison.Ordinal));
        Assert.DoesNotContain(errors, line => line.Contains("dropped", StringComparison.Ordinal));
    }

    [Fact]
    public void Pending_count_and_oldest_age_stay_visible_until_the_snapshot_lands()
    {
        var store = MemoryAccountStore.InMemory();
        var created = Character(store, "dara", "Dara");
        var worker = new CharacterPersistWorker(store);
        var persist = new ZoneCharacterPersist(store, worker);
        worker.Start();
        worker.Pause();
        persist.SavePresence(BoundSession(created, store), 4, 5, 6, null);
        Thread.Sleep(40);

        Assert.Equal(1, worker.PendingCount);
        Assert.True(worker.OldestAgeMilliseconds >= 30);
        using var collector = new MetricsCollector();
        var snapshot = collector.Snapshot();
        Assert.Equal(1, snapshot.PersistPending);
        Assert.True(snapshot.PersistOldestAgeMs >= 30);
        string text = MetricsText.Prometheus(snapshot, 0, 0);
        Assert.Contains("fineage_persist_pending 1\n", text, StringComparison.Ordinal);
        Assert.Contains("fineage_persist_oldest_age_ms ", text, StringComparison.Ordinal);

        worker.Resume();
        worker.Stop();
        Assert.Equal(4, store.FindById(created.Account, created.Id)!.X);
        Assert.Equal(0, worker.PendingCount);
    }

    [Fact]
    public void Request_flush_lands_on_the_persist_thread_not_the_caller()
    {
        var store = MemoryAccountStore.InMemory();
        var created = Character(store, "flush", "Fran");
        var counting = CountingStore.Wrap(store);
        var worker = new CharacterPersistWorker(counting.Proxy);
        var persist = new ZoneCharacterPersist(counting.Proxy, worker);
        var session = BoundSession(created, store);
        worker.Start();
        worker.Pause();
        persist.SavePresence(session, 3, 4, 5, null);
        var flush = worker.RequestFlush(CharacterPersistWorker.CharacterDomain, created.Id);
        worker.Resume();
        Assert.True(worker.WaitFlush(flush, TimeSpan.FromSeconds(5)));
        Assert.NotEqual(Environment.CurrentManagedThreadId, worker.LastWriterThreadId);
        Assert.Equal(1, counting.PresenceWrites);
        worker.Stop();
    }

    [Fact]
    public void Wait_flush_waits_for_the_requested_version_not_a_later_enqueue()
    {
        var store = MemoryAccountStore.InMemory();
        var created = Character(store, "ver", "Vera");
        var worker = new CharacterPersistWorker(store);
        var persist = new ZoneCharacterPersist(store, worker);
        var session = BoundSession(created, store);
        worker.Start();
        worker.Pause();
        persist.SavePresence(session, 1, 2, 3, null);
        var flush = worker.RequestFlush(CharacterPersistWorker.CharacterDomain, created.Id);
        persist.SavePresence(session, 9, 8, 7, null);
        worker.Resume();
        Assert.True(worker.WaitFlush(flush, TimeSpan.FromSeconds(5)));
        worker.Stop();
        var saved = store.FindById(created.Account, created.Id)!;
        Assert.Equal(9, saved.X);
    }

    [Fact]
    public async Task Items_stay_on_the_caller_and_the_client_hears_success_only_after_commit()
    {
        var journal = new FailingFlushJournal();
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, ledgerJournal: journal);
        var player = await bench.EnterAsync(items: [new StoredItem(57, 50, -1)]);
        var other = await bench.EnterAsync();
        bench.World.StartCharacterSnapshots();
        bench.World.PauseCharacterSnapshots();
        journal.FailFlush = true;

        var destroyed = bench.World.ExecuteAsync(
            player.Session, new DestroyItemCommand(player.Slot(57), 1), CancellationToken.None);
        var selected = bench.World.ExecuteAsync(
            other.Session, new SelectTargetCommand(player.ObjectId), CancellationToken.None);
        bench.World.StepSimulation();

        Assert.Equal(ZoneWorld.EconomyCommitFailed, await destroyed);
        Assert.Null(await selected);
        Assert.Equal(50, player.Saved().Single(item => item.ItemId == 57).Count);
        bench.World.ResumeCharacterSnapshots();
        bench.World.StopCharacterSnapshots();
    }

    [Fact]
    public async Task Command_stage_records_each_phase()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var player = await bench.EnterAsync();
        using var collector = new MetricsCollector();
        var reply = bench.World.ExecuteAsync(player.Session, new CancelTargetCommand(), CancellationToken.None);
        bench.World.StepSimulation();
        Assert.Null(await reply);

        var stages = collector.Snapshot().Stages.Select(stage => stage.Stage).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("commands.ingress_dequeue", stages);
        Assert.Contains("commands.apply", stages);
        Assert.Contains("commands.flush_dirty_inventory", stages);
        Assert.Contains("commands.fanout_seal", stages);
        Assert.Contains("commands.reply_completion", stages);
    }

    static ZoneSession BoundSession(CharacterRecord created, MemoryAccountStore store)
    {
        AccountSessionFence fence = AccountSessionLeaseTestKit.AcquireLease(store, created.Account, created.Id);
        var session = new ZoneSession();
        session.BindAuth(created.Id, created.Account, created.Name, created.ClassId, fence);
        return session;
    }

    static CharacterRecord Character(MemoryAccountStore store, string account, string name)
    {
        var login = new LoginService(store, ZoneHandoffTestKit.HandoffStore(store, ZoneHandoffTestKit.AllocateZoneId()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        var ticket = login.Play(account, "secretsecret1", name, HumanClasses.Fighter).Value!;
        return store.FindById(ticket.Account, ticket.CharacterId)!;
    }

    sealed class FailingFlushJournal : MemoryLedgerJournal
    {
        int _pending;
        public bool FailFlush { get; set; }

        public override void Append(LedgerEntry entry)
        {
            base.Append(entry);
            _pending++;
        }

        public override int PendingFlushCount => _pending;

        public override void Flush()
        {
            if (FailFlush)
                throw new IOException("ledger insert failed: disk full");
            _pending = 0;
        }
    }

    [Fact]
    public void ReplaceAutoShots_coalesces_to_the_latest_version()
    {
        var store = MemoryAccountStore.InMemory();
        var created = Character(store, "ashots", "Ash");
        var counting = CountingStore.Wrap(store);
        var worker = new CharacterPersistWorker(counting.Proxy);
        var persist = new ZoneCharacterPersist(counting.Proxy, worker);
        var session = BoundSession(created, store);
        worker.Start();
        worker.Pause();

        persist.ReplaceAutoShots(session, [1835]);
        persist.ReplaceAutoShots(session, [1835, 2509]);
        persist.ReplaceAutoShots(session, [2509]);
        Assert.Equal(1, worker.PendingCount);
        Assert.Equal(0, counting.AutoShotWrites);

        worker.Resume();
        worker.Drain(TimeSpan.FromSeconds(5));
        worker.Stop();

        Assert.Equal([2509], store.FindById(created.Account, created.Id)!.AutoShotItemIds!);
        Assert.Equal(1, counting.AutoShotWrites);
    }

    class CountingStore : DispatchProxy
    {
        public IAccountStore Inner = null!;
        public int PresenceWrites;
        public int AutoShotWrites;
        public IAccountStore Proxy => (IAccountStore)(object)this;

        public static CountingStore Wrap(IAccountStore inner)
        {
            var proxy = DispatchProxy.Create<IAccountStore, CountingStore>()!;
            ((CountingStore)(object)proxy).Inner = inner;
            return (CountingStore)(object)proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IAccountStore.TrySavePresence))
                PresenceWrites++;
            if (targetMethod.Name == nameof(IAccountStore.TryReplaceAutoShots))
                AutoShotWrites++;
            return targetMethod.Invoke(Inner, args);
        }
    }

    class FlakyPresenceStore : DispatchProxy
    {
        public IAccountStore Inner = null!;
        public int FailuresLeft;
        public int Attempts;
        public IAccountStore Proxy => (IAccountStore)(object)this;

        public static FlakyPresenceStore Wrap(IAccountStore inner, int failures)
        {
            var proxy = DispatchProxy.Create<IAccountStore, FlakyPresenceStore>()!;
            var self = (FlakyPresenceStore)(object)proxy;
            self.Inner = inner;
            self.FailuresLeft = failures;
            return self;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IAccountStore.TrySavePresence))
            {
                Attempts++;
                if (FailuresLeft > 0)
                {
                    FailuresLeft--;
                    throw new IOException("presence update failed: disk full");
                }
            }

            return targetMethod.Invoke(Inner, args);
        }
    }
}
