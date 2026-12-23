using System.Diagnostics;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;
using Xunit.Abstractions;

namespace Fineage.Zone.Tests;

/// <summary>
/// Production knownlist diff encoding must match the independent sorted-set oracle.
/// </summary>
[Collection(nameof(KnownlistPlanDiffCollection))]
public sealed class KnownlistPlanDiffTests(ITestOutputHelper output)
{
    const int Adena = 57;
    const int Trials = 40;

    [Fact]
    public async Task PrepareKnownlistDiff_matches_orderby_oracle_on_randomized_watcher_sets()
    {
        var (kit, session, self, ids) = await BuildWorldAsync();
        var map = new EntityIdMap();
        var fanout = new NetKnownlistFanout(kit.World, map, new NetPresenceHub(), _ => 300, _ => 0);
        var random = new Random(867);

        AssertSame(Oracle(kit.World, map, session, [], []), Production(fanout, session, [], []));

        var all = new HashSet<int>(ids);
        var reversed = new HashSet<int>();
        for (int i = ids.Count - 1; i >= 0; i--)
            reversed.Add(ids[i]);
        AssertSame(Oracle(kit.World, map, session, [], all), Production(fanout, session, [], reversed));
        AssertSame(Oracle(kit.World, map, session, all, []), Production(fanout, session, reversed, []));
        AssertSame(Oracle(kit.World, map, session, all, all), Production(fanout, session, reversed, all));

        for (int trial = 0; trial < Trials; trial++)
        {
            var before = Subset(random, ids);
            var after = Subset(random, ids);
            var expected = Oracle(kit.World, map, session, before, after);
            var actual = Production(fanout, session, before, after);
            AssertSame(expected, actual);
        }
    }

    [Fact]
    public async Task PlanDiff_reuses_buffers_and_allocates_less_than_orderby()
    {
        bool trace = Fineage.Zone.Combat.CombatTrace.Enabled;
        Fineage.Zone.Combat.CombatTrace.Enabled = false;
        try
        {
            await PlanDiffAllocationsAsync();
        }
        finally
        {
            Fineage.Zone.Combat.CombatTrace.Enabled = trace;
        }
    }

    async Task PlanDiffAllocationsAsync()
    {
        var (kit, session, self, ids) = await BuildWorldAsync();
        var live = ids.Where(id => kit.World.TryGetEntityById(id, out _)).ToList();
        var map = new EntityIdMap();
        var fanout = new NetKnownlistFanout(kit.World, map, new NetPresenceHub(), _ => 300, _ => 0);
        var selfId = EntityId.FromObjectId(self.ObjectId);
        var same = new HashSet<int>(live);
        var before = new HashSet<int>(live.Take(live.Count * 3 / 4));
        var after = new HashSet<int>(live.Skip(live.Count / 4));

        const int iterations = 2_000;
        Warm(iterations / 10, () => fanout.PlanDiff(session, selfId, same, same));
        Warm(iterations / 10, () => Oracle(kit.World, map, session, same, same));
        Warm(iterations / 10, () => fanout.PlanDiff(session, selfId, before, after));
        Warm(iterations / 10, () => Oracle(kit.World, map, session, before, after));

        var steadyNew = Measure(iterations, () => fanout.PlanDiff(session, selfId, same, same));
        var steadyOld = Measure(iterations, () => Oracle(kit.World, map, session, same, same));
        var churnNew = Measure(iterations, () => fanout.PlanDiff(session, selfId, before, after));
        var churnOld = Measure(iterations, () => Oracle(kit.World, map, session, before, after));

        output.WriteLine(
            $"plandiff n={live.Count} iterations={iterations} " +
            $"steady-new bytes={steadyNew.Bytes} ({Per(steadyNew.Bytes, iterations):F1}/call) ms={steadyNew.Ms:F2} ({Per(steadyNew.Ms, iterations) * 1000:F3} us/call); " +
            $"steady-old bytes={steadyOld.Bytes} ({Per(steadyOld.Bytes, iterations):F1}/call) ms={steadyOld.Ms:F2} ({Per(steadyOld.Ms, iterations) * 1000:F3} us/call); " +
            $"churn-new bytes={churnNew.Bytes} ({Per(churnNew.Bytes, iterations):F1}/call) ms={churnNew.Ms:F2} ({Per(churnNew.Ms, iterations) * 1000:F3} us/call); " +
            $"churn-old bytes={churnOld.Bytes} ({Per(churnOld.Bytes, iterations):F1}/call) ms={churnOld.Ms:F2} ({Per(churnOld.Ms, iterations) * 1000:F3} us/call)");

        Assert.Equal(0, steadyNew.Bytes);
        Assert.True(steadyOld.Bytes > steadyNew.Bytes, $"order-by steady bytes {steadyOld.Bytes} should exceed the pooled diff");
        Assert.True(churnNew.Bytes < churnOld.Bytes, $"churn bytes new={churnNew.Bytes} old={churnOld.Bytes}");
        Assert.Same(fanout.PlanDiff(session, selfId, same, same), fanout.PlanDiff(session, selfId, [], []));
    }

    static List<NetFrame> Production(NetKnownlistFanout fanout, ZoneSession session, HashSet<int> before, HashSet<int> after)
    {
        NetKnownlistFanout.DiffSets(before, after, out List<int> added, out List<int> removed);
        if (added.Count == 0 && removed.Count == 0)
            return [];
        return fanout.EncodeKnownlistDiffNetFrames(session.ObjectId, added, removed);
    }

    [Fact]
    public async Task PrepareKnownlistDiff_defers_entity_spawn_encoding_until_send()
    {
        var (kit, session, self, ids) = await BuildWorldAsync();
        int mobId = ids.First(id => id != self.ObjectId && kit.World.TryGetEntityById(id, out var e) && e.Kind == ZoneEntityKind.Npc);
        var fanout = new NetKnownlistFanout(kit.World, new EntityIdMap(), new NetPresenceHub(), _ => 300, _ => 0);

        var prepared = fanout.PrepareKnownlistDiff(session.ObjectId, [mobId], []);
        Assert.Equal(0, fanout.LastSpawnCount);
        prepared.Send();
        Assert.Equal(1, fanout.LastSpawnCount);
    }

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Self, List<int> Ids)> BuildWorldAsync()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, self) = await kit.EnterAsync();
        self.Sitting = true;
        var (otherSession, other) = await kit.EnterAsync(x: NetTestKit.ElfX + 80);
        other.Sitting = true;
        _ = otherSession;

        var ids = new List<int> { self.ObjectId, other.ObjectId };
        for (int i = 0; i < 24; i++)
        {
            var mob = kit.World.SpawnMonsterAt(
                20001,
                NetTestKit.ElfX + 40 + i * 3,
                NetTestKit.ElfY + (i % 5),
                NetTestKit.ElfZ);
            if (i == 0)
            {
                mob.MoveActive = true;
                mob.MoveDestX = mob.X + 150;
                mob.MoveDestY = mob.Y;
                mob.MoveDestZ = mob.Z;
                mob.Running = true;
            }

            ids.Add(mob.ObjectId);
        }

        self.Inventory!.Add(Adena, 100);
        var stack = self.Inventory.FindByItemId(Adena);
        Assert.NotNull(stack);
        Assert.Null(await kit.World.TryDropItemAsync(
            session, stack!.ObjectId, 10, self.X + 30, self.Y, self.Z, CancellationToken.None));
        int groundId = 0;
        foreach (int id in self.Knownlist)
        {
            if (kit.World.TryGetEntityById(id, out var entity) && entity.Kind == ZoneEntityKind.GroundItem)
                groundId = id;
        }

        Assert.NotEqual(0, groundId);
        ids.Add(groundId);
        ids.Add(9_876_543);
        ids.Add(9_876_544);
        return (kit, session, self, ids);
    }

    static HashSet<int> Subset(Random random, List<int> ids)
    {
        var set = new HashSet<int>();
        foreach (int id in ids)
        {
            if (random.Next(2) == 0)
                set.Add(id);
        }

        return set;
    }

    /// <summary>Independent oracle: sort each side, despawn leaves first, then spawn enters (production order).</summary>
    static List<NetFrame> Oracle(
        ZoneWorld world,
        EntityIdMap ids,
        ZoneSession zoneSession,
        HashSet<int> before,
        HashSet<int> after)
    {
        NetKnownlistFanout.DiffSets(before, after, out List<int> added, out List<int> removed);
        if (added.Count == 0 && removed.Count == 0)
            return [];

        var frames = new List<NetFrame>();
        var self = EntityId.FromObjectId(zoneSession.ObjectId);
        var despawnSelf = NetCodec.EncodeEntityDespawn(new EntityDespawnMsg
        {
            EntityValue = self.Value,
            EntityGeneration = self.Generation
        });
        foreach (int id in removed)
        {
            var forgottenId = ids.AllocateOrGet(id);
            frames.Add(NetFrame.ToSelf(
                NetOpcode.EntityDespawn,
                NetCodec.EncodeEntityDespawn(new EntityDespawnMsg
                {
                    EntityValue = forgottenId.Value,
                    EntityGeneration = forgottenId.Generation
                })));
            if (world.TryGetLivePlayerById(id, out _))
                frames.Add(new NetFrame(id, NetOpcode.EntityDespawn, despawnSelf));
        }

        if (!world.TryGetEntityById(zoneSession.ObjectId, out var selfEntity))
            return frames;

        foreach (int id in added)
        {
            if (!world.TryGetEntityById(id, out var newlySeen))
                continue;

            var otherId = ids.AllocateOrGet(id);
            if (newlySeen.Kind == ZoneEntityKind.GroundItem)
            {
                frames.Add(NetFrame.ToSelf(
                    NetOpcode.DropItem,
                    NetCodec.EncodeDropItem(new DropItemNetMsg
                    {
                        DropperObjectId = 0,
                        EntityValue = otherId.Value,
                        EntityGeneration = otherId.Generation,
                        ItemId = newlySeen.GroundItemId,
                        X = newlySeen.X,
                        Y = newlySeen.Y,
                        Z = newlySeen.Z,
                        Stackable = newlySeen.GroundStackable,
                        Count = newlySeen.GroundCount
                    })));
                continue;
            }

            frames.Add(NetFrame.ToSelf(
                NetOpcode.EntitySpawn,
                NetCodec.EncodeEntitySpawn(NetEnterWorldProjector.BuildPresenceSpawn(newlySeen, otherId, 300, 0))));
            foreach (var (opcode, payload) in NetEnterWorldProjector.BuildPresenceFollowUps(newlySeen, otherId, world))
                frames.Add(NetFrame.ToSelf(opcode, payload));
            if (world.SpawnRelationFrame(newlySeen, selfEntity) is { } seenRelation)
                frames.Add(NetFrame.ToSelf(NetOpcode.RelationChanged, seenRelation));
            if (newlySeen.Kind == ZoneEntityKind.Player && newlySeen.Session is { InWorld: true })
            {
                var toPeer = NetCodec.EncodeEntitySpawn(
                    NetEnterWorldProjector.BuildRemoteSpawn(selfEntity, self, 300, 0));
                frames.Add(new NetFrame(id, NetOpcode.EntitySpawn, toPeer));
                foreach (var (opcode, payload) in NetEnterWorldProjector.BuildPresenceFollowUps(selfEntity, self, world))
                    frames.Add(new NetFrame(id, opcode, payload));
                if (world.SpawnRelationFrame(selfEntity, newlySeen) is { } selfRelation)
                    frames.Add(new NetFrame(id, NetOpcode.RelationChanged, selfRelation));
            }
        }

        return frames;
    }

    static void AssertSame(List<NetFrame> expected, List<NetFrame> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].PeerObjectId, actual[i].PeerObjectId);
            Assert.Equal(expected[i].Opcode, actual[i].Opcode);
            Assert.Equal(expected[i].Payload, actual[i].Payload);
        }
    }

    static void Warm(int iterations, Action action)
    {
        for (int i = 0; i < iterations; i++)
            action();
    }

    static (long Bytes, double Ms) Measure(int iterations, Action action)
    {
        var sw = new Stopwatch();
        long start = GC.GetAllocatedBytesForCurrentThread();
        sw.Restart();
        for (int i = 0; i < iterations; i++)
            action();
        sw.Stop();
        return (GC.GetAllocatedBytesForCurrentThread() - start, sw.Elapsed.TotalMilliseconds);
    }

    static double Per(double total, int iterations) => total / iterations;
}