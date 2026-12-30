using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

[CollectionDefinition(nameof(WorldThreadLifetimeCollection), DisableParallelization = true)]
public sealed class WorldThreadLifetimeCollection;

/// <summary>
/// #1222: a world, a bench and a presence hub own the threads they start and give them back. The testhost used to end
/// with hundreds of "fanout-dispatcher" / "fineage-economy-persist" / "fanout-stripe-N" threads from worlds nobody stopped.
/// The collection runs alone so the live-thread counts below belong to these tests only.
/// </summary>
[Collection(nameof(WorldThreadLifetimeCollection))]
public sealed class WorldThreadLifetimeTests
{
    static int Live(string namePrefix)
    {
        if (!Directory.Exists("/proc/self/task"))
            throw Xunit.Sdk.SkipException.ForSkip("live thread names are read from /proc/self/task (Linux only)");
        int n = 0;
        foreach (string task in Directory.GetDirectories("/proc/self/task"))
        {
            try
            {
                if (File.ReadAllText(Path.Combine(task, "comm")).StartsWith(namePrefix, StringComparison.Ordinal))
                    n++;
            }
            catch (IOException)
            {
                // the thread ended between listing and reading
            }
        }

        return n;
    }

    [Fact]
    public void A_bench_that_is_disposed_leaves_no_world_threads()
    {
        int economyBefore = Live("fineage-economy");
        int dispatchersBefore = Live("fanout-dispatch");
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        Assert.Equal(economyBefore + 1, Live("fineage-economy"));

        bench.Dispose();

        Assert.Equal(economyBefore, Live("fineage-economy"));
        Assert.Equal(dispatchersBefore, Live("fanout-dispatch"));
    }

    [Fact]
    public async Task A_presence_hub_that_has_delivered_nothing_owns_no_stripe_threads()
    {
        int before = Live("fanout-stripe");
        var hub = new NetPresenceHub();
        try
        {
            Assert.Equal(before, Live("fanout-stripe"));
        }
        finally
        {
            await hub.DisposeAsync();
        }
    }

    [Fact]
    public void A_world_nobody_has_fanned_out_through_owns_no_dispatcher_thread()
    {
        int before = Live("fanout-dispatch");
        var world = TestZoneWorld.Own(new ZoneWorld(
            LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        Assert.Equal(before, Live("fanout-dispatch"));
        world.Dispose();
        Assert.Equal(before, Live("fanout-dispatch"));
    }

    [Fact]
    public async Task A_direct_world_that_used_async_fanout_leaves_no_dispatcher_thread_when_disposed()
    {
        int before = Live("fanout-dispatch");
        await using var hub = new NetPresenceHub();
        var world = TestZoneWorld.Own(new ZoneWorld(
            LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        var ids = new EntityIdMap();
        var knownlist = new NetKnownlistFanout(world, ids, hub, _ => 300, _ => 0);
        world.NetBridge = new NetWorldEventPublisher(world, ids, hub, knownlist, _ => 300, _ => 0);
        world.NetBridge.FanoutAttackStance([1], 2, 1u, true);
        Assert.True(Live("fanout-dispatch") > before, "async fan-out should have started the dispatcher worker");
        world.Dispose();
        for (int i = 0; i < 50 && Live("fanout-dispatch") != before; i++)
            await Task.Delay(100);
        Assert.Equal(before, Live("fanout-dispatch"));
    }
}
