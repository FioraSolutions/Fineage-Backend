using System.Reflection;
using Fineage.Accounts;
using Fineage.Testing;
using Fineage.Game;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class EconomyPersistWorkerTests
{
    [Fact]
    public async Task Commit_runs_on_persist_worker_not_simulation_thread()
    {
        var gate = new BlockingAccountStore();
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: gate.Store);
        bench.World.StartEconomyPersistForTests();
        Assert.Equal(AddAccountStatus.Created, gate.Store.TryAddAccount("loadbot", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, gate.Store.TryAddCharacter("loadbot", "Bot", 0, 0, 0, out var created));
        var session = new ZoneSession();
        ZoneHandoffTestKit.BindSessionWithLease(session, gate.Store, bench.World.SessionOwner, created!.Id, "loadbot", "Bot", 0);
        bench.World.StageDeferredInventoryForTest(session, new PlayerInventory(bench.Game.Items));

        int simThread = Environment.CurrentManagedThreadId;
        var flush = Task.Run(() =>
        {
            Assert.True(bench.World.FlushDirtyInventoriesForTests());
            return bench.World.DrainEconomyPersistForTests();
        });
        Assert.True(gate.Entered.Wait(TimeSpan.FromSeconds(10)));
        Assert.NotEqual(simThread, gate.WorkerThreadId);

        gate.Release.Set();
        Assert.True(await flush);
        Assert.NotEqual(simThread, bench.World.EconomyPersistWriterThreadForTests);
        bench.World.StopEconomyPersistForTests();
    }

    /// <summary>
    /// #990 reconnect storm: a logout commit off the step used to take the world turn and then wait for every batch
    /// in flight, so the simulation froze for the whole Postgres write (up to 30 s while new logouts kept queueing).
    /// The leaver now waits for its own batch and the step keeps running meanwhile.
    /// </summary>
    [Fact]
    public async Task Off_step_logout_commit_does_not_hold_the_world_turn_while_its_batch_is_in_flight()
    {
        var gate = new BlockingAccountStore();
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: gate.Store);
        bench.World.StartEconomyPersistForTests();
        Assert.Equal(AddAccountStatus.Created, gate.Store.TryAddAccount("loadbot", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, gate.Store.TryAddCharacter("loadbot", "Bot", 0, 0, 0, out var created));
        var session = new ZoneSession();
        ZoneHandoffTestKit.BindSessionWithLease(session, gate.Store, bench.World.SessionOwner, created!.Id, "loadbot", "Bot", 0);
        bench.World.StageDeferredInventoryForTest(session, new PlayerInventory(bench.Game.Items));

        var commit = Task.Run(() => bench.World.CommitEconomyOffStepForTests(session.ObjectId));
        Assert.True(gate.Entered.Wait(TimeSpan.FromSeconds(10)));

        var step = Task.Run(() => bench.World.RunStepForTest(() => { }));
        bool stepRan = step.Wait(TimeSpan.FromSeconds(5));
        bool commitWaiting = !commit.IsCompleted;
        gate.Release.Set();
        Assert.True(stepRan, "a world step could not take the turn while a logout commit was in Postgres");
        Assert.True(commitWaiting, "the logout commit returned before its batch was durable");
        Assert.True(await commit.WaitAsync(TimeSpan.FromSeconds(30)));
        await step.WaitAsync(TimeSpan.FromSeconds(30));
        bench.World.StopEconomyPersistForTests();
    }

    /// <summary>
    /// #990 reconnect storm: a step whose commands dirtied no economy left their replies to "some pending batch"
    /// whenever any batch was in flight (a logout's), and no batch ever answered them: the enter never completed.
    /// </summary>
    [Fact]
    public async Task Step_answers_its_own_replies_while_an_unrelated_logout_batch_is_in_flight()
    {
        var gate = new BlockingAccountStore { Armed = false };
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: gate.Store, store: gate.Inner);
        bench.World.StartEconomyPersistForTests();
        var player = await bench.EnterAsync();
        Assert.Equal(AddAccountStatus.Created, gate.Store.TryAddAccount("loadbot", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, gate.Store.TryAddCharacter("loadbot", "Bot", 0, 0, 0, out var created));
        var leaver = new ZoneSession();
        ZoneHandoffTestKit.BindSessionWithLease(leaver, gate.Store, bench.World.SessionOwner, created!.Id, "loadbot", "Bot", 0);
        bench.World.StageDeferredInventoryForTest(leaver, new PlayerInventory(bench.Game.Items));

        gate.Armed = true;
        var logout = Task.Run(() => bench.World.CommitEconomyOffStepForTests(leaver.ObjectId));
        Assert.True(gate.Entered.Wait(TimeSpan.FromSeconds(10)));

        var reply = bench.World.ExecuteAsync(player.Session, new CancelTargetCommand(), CancellationToken.None);
        bench.World.StepSimulationRawForTests();
        bool answered = reply.Wait(TimeSpan.FromSeconds(5));
        gate.Release.Set();
        Assert.True(answered, "a command with no economy write waited on someone else's logout batch");
        Assert.Null(await reply);
        Assert.True(await logout.WaitAsync(TimeSpan.FromSeconds(30)));
        bench.World.StopEconomyPersistForTests();
    }

    [Fact]
    public void Blocking_wait_on_simulation_thread_throws()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        bench.World.StartEconomyPersistForTests();
        bench.World.DriveForTest();
        bench.World.RunStepForTest(() =>
        {
            Assert.Throws<InvalidOperationException>(() =>
                bench.World.EconomyPersistBlockingWaitForTests());
        });
        bench.World.StopEconomyPersistForTests();
    }

    /// <summary>
    /// #1255: LeaveAsync must not block the simulation thread on economy persist.
    /// Deterministic regression test: LeaveAsync waits for durable economy write of the leaving character
    /// on the logout lane, while a simulation step runs concurrently on another thread.
    /// All coordination is event-based (no sleeps/delays).
    /// Assertions:
    /// 1. LeaveAsync does not throw and does not return before the durable write lands.
    /// 2. The leaving player's economy is durably written (the item added during the step is persisted).
    /// 3. Re-entering the character loads the written data (both items present).
    ///
    /// Red-proof: with the old world-wide _stepping flag, the concurrent step makes InSimulationStep true
    /// on the logout lane too, so TryCommitDirtyEconomy skips WaitForBatch, the batch is never drained,
    /// and the re-enter is refused ("economy not durable").
    /// </summary>
    [Fact]
    public async Task LeaveAsync_waits_for_durable_economy_write_on_logout_lane_concurrent_with_step()
    {
        var gate = new BlockingAccountStore(); // Armed by default
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, accounts: gate.Store, store: gate.Inner);
        // Start the logout lane as the hosted loop does, so LeaveAsync's persist phase runs off the calling thread.
        bench.World.StartPersistWorkers();
        try
        {
            // Enter the character with item 1000.
            var player = await bench.EnterAsync("loadbot", "Bot", items: [new StoredItem(1000, 1, -1)]);

            // Dirty the economy by adding item 1001 inside a step body.
            bench.World.RunStepForTest(() =>
            {
                if (bench.World.TryGetLivePlayer(player.Session, out var live))
                    live.Inventory!.AddPieces(1001, 1);
            });

            // Background step: holds the thread marker active while the logout runs.
            // It waits until the economy worker has reached the gate, then returns (releasing the world turn).
            using var stepEntered = new ManualResetEventSlim(false);
            var backgroundStep = Task.Run(() =>
            {
                bench.World.RunStepForTest(() =>
                {
                    stepEntered.Set();
                    Assert.True(gate.Entered.Wait(TimeSpan.FromSeconds(10)), "economy commit never reached the store");
                });
            });

            Assert.True(stepEntered.Wait(TimeSpan.FromSeconds(10)), "background step did not start");

            // Call LeaveAsync while the simulation step runs on the background thread.
            var leaveTask = bench.World.LeaveAsync(player.Session, CancellationToken.None);

            Assert.True(gate.Entered.Wait(TimeSpan.FromSeconds(10)), "economy commit never reached the store during LeaveAsync");

            // The commit is held at the gate (not durable yet): LeaveAsync must still be waiting for it.
            Assert.False(leaveTask.IsCompleted, "LeaveAsync returned before the economy write was durable");

            gate.Release.Set();

            // Assertion 1: leave completes without throwing.
            await leaveTask;
            await backgroundStep;

            // Assertion 2: the leaving player's economy is written to the store.
            var stored = gate.Inner.FindById("loadbot", player.Ticket.CharacterId);
            Assert.NotNull(stored);
            Assert.NotNull(stored!.Items);
            Assert.Contains(stored.Items!, i => i.ItemId == 1000 && i.Count == 1);
            Assert.Contains(stored.Items!, i => i.ItemId == 1001 && i.Count == 1);

            // Assertion 3: re-entering loads the written data.
            var reentered = await bench.EnterAsync("loadbot", "Bot");
            Assert.Contains(reentered.Inventory.Items, i => i.ItemId == 1000 && i.Count == 1);
            Assert.Contains(reentered.Inventory.Items, i => i.ItemId == 1001 && i.Count == 1);
        }
        finally
        {
            gate.Release.Set();
            bench.World.StopEconomyPersistForTests();
        }
    }

    sealed class BlockingAccountStore
    {
        public ManualResetEventSlim Entered { get; } = new(false);
        public ManualResetEventSlim Release { get; } = new(false);
        public int WorkerThreadId { get; private set; }
        public IAccountStore Store { get; }
        public MemoryAccountStore Inner { get; } = MemoryAccountStore.InMemory();

        /// <summary>Only an armed gate holds a commit; a test arms it after its own setup commits.</summary>
        public volatile bool Armed = true;

        public BlockingAccountStore()
        {
            var proxy = DispatchProxy.Create<IAccountStore, Proxy>()!;
            ((Proxy)(object)proxy).Init(Inner, this);
            Store = proxy;
        }

        class Proxy : DispatchProxy
        {
            BlockingAccountStore _owner = null!;
            IAccountStore _inner = null!;

            public void Init(IAccountStore inner, BlockingAccountStore owner)
            {
                _inner = inner;
                _owner = owner;
            }

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                ArgumentNullException.ThrowIfNull(targetMethod);
                if (targetMethod.Name == nameof(IAccountStore.CommitEconomy) && _owner.Armed)
                {
                    _owner.WorkerThreadId = Environment.CurrentManagedThreadId;
                    _owner.Entered.Set();
                    _owner.Release.Wait();
                }

                try
                {
                    return targetMethod.Invoke(_inner, args);
                }
                catch (TargetInvocationException ex) when (ex.InnerException != null)
                {
                    throw ex.InnerException;
                }
            }
        }
    }
}