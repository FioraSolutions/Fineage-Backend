using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Interest;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class EntityWireGenerationLifecycleTests
{
    static SessionLifecyclePacketHandler EnterHandler(
        ZoneWorld world,
        MemoryAccountStore store,
        ZoneTicketStore handoff,
        Func<DateTimeOffset> now)
    {
        var map = (EntityIdMap)world.EntityWireGenerations;
        var lobby = ZoneCharacterLobby.Create(world, store, handoff, TimeProvider.System);
        return new SessionLifecyclePacketHandler(
            handoff,
            store,
            lobby,
            world,
            map,
            new NetPresenceHub(),
            now,
            _ => 300,
            (_, _, _, _) => Task.CompletedTask,
            _ => 0,
            ZoneTestAuth.Policy(),
            WorldStatePunishments.Gate(store));
    }

    [Fact]
    public async Task Relog_userinfo_and_enter_spawn_share_auth_generation()
    {
        using var bench = new WorldBench(LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty);
        var handoff = ZoneHandoffTestKit.HandoffStore(bench.Store, bench.World);
        var handler = EnterHandler(bench.World, bench.Store, handoff, bench.Now);
        var player = await bench.EnterAsync();
        Assert.Equal(1u, player.Player.WireGeneration);
        await bench.World.LeaveAsync(player.Session, CancellationToken.None);

        var relog = ZoneHandoffTestKit.NewRelogSession(player, bench.Now());
        var map = (EntityIdMap)bench.World.EntityWireGenerations;
        uint authGen = map.ToEntityId(relog.ObjectId).Generation;
        Assert.Equal(2u, authGen);
        var authDecoded = NetCodec.DecodeZoneAuthResult(NetCodec.EncodeZoneAuthResult(new ZoneAuthResultMsg
        {
            Ok = true,
            EntityValue = map.ToEntityId(relog.ObjectId).Value,
            EntityGeneration = authGen
        }));
        Assert.Equal(2u, authDecoded.EntityGeneration);

        Assert.True(await bench.World.TryEnterAsync(relog, CancellationToken.None));
        Assert.True(bench.World.TryGetLivePlayer(relog, out var relogged));
        Assert.Equal(2u, relogged.WireGeneration);

        var self = EntityId.FromObjectId(relog.ObjectId, authGen);
        var snapshot = handler.CommitEnterSnapshot(relog, self, relogged);
        var frames = EnterEncoder.EncodeAndDispatch(snapshot);

        var userInfo = NetCodec.DecodeUserInfo(frames.Single(f => f.PeerObjectId == 0 && f.Opcode == NetOpcode.UserInfo).Payload);
        var spawn = NetCodec.DecodeEntitySpawn(frames.Single(f => f.PeerObjectId == 0 && f.Opcode == NetOpcode.EntitySpawn).Payload);
        Assert.Equal(2u, userInfo.EntityGeneration);
        Assert.Equal(2u, spawn.EntityGeneration);
    }

    [Fact]
    public async Task Aoi_leave_and_reenter_keeps_same_wire_generation()
    {
        var clock = new SteppedClock(DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000));
        using var bench = new WorldBench(LoadTestCombatSettings.Disabled, clock: () => clock.Now, geo: GeoEngine.Empty);
        var observer = await bench.EnterAsync(clearRecorder: false);
        var mob = bench.World.SpawnMonsterAt(20001, observer.Player.X + 80, observer.Player.Y, observer.Player.Z);
        uint genAtSpawn = mob.WireGeneration;
        Assert.Contains(mob.ObjectId, observer.Player.Knownlist);

        int leaveDist = 1_000 + RangeAoi.ForgetSlack + 200;
        var capturedDespawn = KnownlistRemoval.Capture(bench.World, [mob.ObjectId]);
        Assert.Null(await bench.World.TryMoveAsync(
            observer.Session,
            observer.Player.X - leaveDist,
            observer.Player.Y,
            observer.Player.Z,
            CancellationToken.None));
        await AdvanceUntilAsync(clock, bench, () => !observer.Player.Knownlist.Contains(mob.ObjectId));
        var map = (EntityIdMap)bench.World.EntityWireGenerations;
        var fanout = new NetKnownlistFanout(bench.World, map, new NetPresenceHub(), _ => 300, _ => 0);
        var despawnFrame = fanout.EncodeKnownlistDiffNetFrames(observer.Player.ObjectId, [], capturedDespawn)
            .Single(f => f.Opcode == NetOpcode.EntityDespawn && f.PeerObjectId == 0);
        Assert.Equal(genAtSpawn, NetCodec.DecodeEntityDespawn(despawnFrame.Payload).EntityGeneration);

        Assert.Null(await bench.World.TryMoveAsync(
            observer.Session,
            mob.X + 10,
            mob.Y,
            mob.Z,
            CancellationToken.None));
        await AdvanceUntilAsync(clock, bench, () => observer.Player.Knownlist.Contains(mob.ObjectId));
        var spawnFrame = fanout.EncodeKnownlistDiffNetFrames(observer.Player.ObjectId, [mob.ObjectId], [])
            .Single(f => f.Opcode == NetOpcode.EntitySpawn && f.PeerObjectId == 0);
        Assert.Equal(genAtSpawn, NetCodec.DecodeEntitySpawn(spawnFrame.Payload).EntityGeneration);
        Assert.True(bench.World.TryGetEntityById(mob.ObjectId, out var afterAoi));
        Assert.Equal(genAtSpawn, afterAoi.WireGeneration);
    }

    [Fact]
    public async Task Fast_relog_watcher_sees_despawn_gen1_then_spawn_gen2()
    {
        using var bench = new WorldBench(LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty);
        var watcher = await bench.EnterAsync();
        var subject = await bench.EnterAsync(x: watcher.Player.X + 50, y: watcher.Player.Y);
        Assert.Contains(subject.ObjectId, watcher.Player.Knownlist);
        var removedCapture = KnownlistRemoval.Capture(bench.World, [subject.ObjectId]);
        Assert.Equal(1u, removedCapture[0].WireGeneration);

        await bench.World.LeaveAsync(subject.Session, CancellationToken.None);
        var relog = ZoneHandoffTestKit.NewRelogSession(subject, bench.Now());
        Assert.True(await bench.World.TryEnterAsync(relog, CancellationToken.None));
        Assert.True(bench.World.TryGetLivePlayer(relog, out var relogged));
        Assert.Equal(2u, relogged.WireGeneration);

        var map = (EntityIdMap)bench.World.EntityWireGenerations;
        var fanout = new NetKnownlistFanout(bench.World, map, new NetPresenceHub(), _ => 300, _ => 0);
        var despawn = fanout.EncodeKnownlistDiffNetFrames(watcher.Player.ObjectId, [], removedCapture)
            .Single(f => f.Opcode == NetOpcode.EntityDespawn && f.PeerObjectId == 0);
        Assert.Equal(1u, NetCodec.DecodeEntityDespawn(despawn.Payload).EntityGeneration);

        var spawn = fanout.EncodeKnownlistDiffNetFrames(watcher.Player.ObjectId, [relogged.ObjectId], [])
            .Single(f => f.Opcode == NetOpcode.EntitySpawn && f.PeerObjectId == 0);
        Assert.Equal(2u, NetCodec.DecodeEntitySpawn(spawn.Payload).EntityGeneration);
    }

    static async Task AdvanceUntilAsync(
        SteppedClock clock,
        WorldBench bench,
        Func<bool> done,
        int maxSteps = 8_000)
    {
        for (int i = 0; i < maxSteps && !done(); i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(ZoneSimulationSettings.StepMilliseconds));
            await bench.World.RunCombatTickAsync(CancellationToken.None);
        }

        Assert.True(done(), "timed out waiting for AOI/knownlist condition");
    }

    sealed class SteppedClock(DateTimeOffset start)
    {
        public DateTimeOffset Now { get; private set; } = start;

        public void Advance(TimeSpan delta) => Now += delta;
    }
}