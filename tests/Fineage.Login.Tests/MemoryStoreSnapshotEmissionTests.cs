using Fineage.Accounts;
using Fineage.Login;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Login.Tests;

public sealed class MemoryStoreSnapshotEmissionTests
{
    [Fact]
    public void Silent_mutations_skip_the_snapshot_only_on_their_own_thread()
    {
        var store = MemoryAccountStore.InMemory();
        int snapshots = 0;
        store.AfterSaveSnapshot = _ => Interlocked.Increment(ref snapshots);
        var login = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));

        Assert.True(login.Register("loud", "passpass1234").Ok);
        int afterLoud = Volatile.Read(ref snapshots);
        Assert.True(afterLoud >= 1);

        store.EmitSnapshots = false;
        try
        {
            Assert.True(login.Register("quiet", "passpass1234").Ok);
            Assert.Equal(afterLoud, Volatile.Read(ref snapshots));

            // Another thread is not silenced by this thread's flag.
            bool otherOk = false;
            var other = new Thread(() => otherOk = login.Register("other", "passpass1234").Ok);
            other.Start();
            other.Join();
            Assert.True(otherOk);
            Assert.True(Volatile.Read(ref snapshots) > afterLoud);
        }
        finally
        {
            store.EmitSnapshots = true;
        }
    }

    [Fact]
    public void Snapshot_callback_runs_after_the_memory_lock_is_released()
    {
        var store = MemoryAccountStore.InMemory();
        bool callbackHeldStoreLock = true;
        store.AfterSaveSnapshot = _ => callbackHeldStoreLock = Monitor.IsEntered(store.SyncRoot);

        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("loud", "hash", "salt", 1, email: null));

        Assert.False(callbackHeldStoreLock);
    }

    /// <summary>
    /// Register persists the account through <see cref="MemoryAccountStore.AfterSaveSnapshot"/>; first character
    /// creation reserves starter-kit ids with the durable gate held and only then reads the memory counter
    /// (<see cref="PostgresAccountStore.ReserveItemObjectIds"/>). If the callback runs under the memory lock the two
    /// paths close a cycle. This forces the exact interleaving instead of relying on thread scheduling.
    /// <para>
    /// Registration runs on a dedicated thread because <see cref="AfterSaveSnapshot"/> blocks here until release;
    /// scheduling it with <c>Task.Run</c> would pin a thread-pool worker while a second pool task must enter the
    /// synthetic durable gate, which fails under load with «reservation did not take the durable gate».
    /// </para>
    /// </summary>
    [Fact]
    public void Concurrent_register_and_item_id_reservation_do_not_deadlock()
    {
        var store = MemoryAccountStore.InMemory();
        var persistGate = new object();
        using var callbackEntered = new ManualResetEventSlim();
        using var persistGateHeld = new ManualResetEventSlim();
        using var releaseCallback = new ManualResetEventSlim();
        store.AfterSaveSnapshot = _ =>
        {
            callbackEntered.Set();
            releaseCallback.Wait();
            lock (persistGate)
            {
            }
        };
        var login = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));

        LoginResult<string>? registered = null;
        var registerThread = new Thread(() => registered = login.Register("deadlock", "passpass1234"))
        {
            IsBackground = true,
            Name = "concurrent-register"
        };
        Exception? reserveFailure = null;
        using var reserveThreadStarted = new ManualResetEventSlim();
        // Mirrors PostgresAccountStore.ReserveItemObjectIds: durable gate first, memory gate second.
        var reserveThread = new Thread(() =>
        {
            try
            {
                reserveThreadStarted.Set();
                lock (persistGate)
                {
                    persistGateHeld.Set();
                    _ = store.ReserveItemObjectIds(1);
                }
            }
            catch (Exception ex)
            {
                reserveFailure = ex;
            }
        })
        {
            IsBackground = true,
            Name = "concurrent-item-id-reserve"
        };

        registerThread.Start();
        try
        {
            Assert.True(callbackEntered.Wait(TimeSpan.FromSeconds(2)), "snapshot callback did not run");
            reserveThread.Start();
            Assert.True(reserveThreadStarted.Wait(TimeSpan.FromSeconds(2)), "reservation thread did not start");
            Assert.True(persistGateHeld.Wait(TimeSpan.FromSeconds(2)), "reservation did not take the durable gate");
        }
        finally
        {
            // Release on every path so a failed assert above cannot park the callback (and the test host) forever.
            releaseCallback.Set();
        }

        Assert.True(
            registerThread.Join(TimeSpan.FromMilliseconds(5000)),
            "register and item-id reservation deadlocked");
        Assert.True(
            reserveThread.Join(TimeSpan.FromMilliseconds(5000)),
            "register and item-id reservation deadlocked");

        if (reserveFailure is not null)
            throw new Xunit.Sdk.XunitException("item-id reservation failed: " + reserveFailure);
        Assert.NotNull(registered);
        Assert.True(registered.Ok, registered.Message);
    }
}
