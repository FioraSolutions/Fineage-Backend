using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;
using Fineage.Testing;
using Fineage.Zone.Interest;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// BE-1 (#1426): knownlist diffs recorded on the simulation batch must stay ordered with other fan-out for each recipient.
/// </summary>
[Collection(nameof(NetOutboundTraceCollection))]
public sealed class KnownlistDiffFanoutOrderingTests
{
    [Fact]
    public void Char_info_recorded_before_knownlist_despawn_stays_in_apply_order_when_dispatcher_lags()
    {
        var deliveries = new ConcurrentQueue<string>();
        using var hold = new ManualResetEventSlim(false);
        using var dispatcher = new FanoutDispatcher(workerLoopPolicy: new ConfigurableFanoutWorkerLoopPolicy { HoldBeforeRead = hold });
        var fanout = new WorldFanoutSequencer(dispatcher);
        var inner = DispatchProxy.Create<IWorldEventPublisher, OrderingFakePublisher>();
        ((OrderingFakePublisher)(object)inner).Deliveries = deliveries;
        IWorldEventPublisher bridge = new OutboxingWorldEventPublisher(inner, fanout);

        fanout.Begin();
        bridge.FanoutCharInfo([2], 9);
        bridge.FanoutKnownlistDiff(1, added: [], removed: [9]);
        fanout.Seal();
        Assert.Empty(deliveries);

        hold.Set();
        fanout.Drain();

        Assert.Equal(["char-info", "despawn", "knownlist-diff"], deliveries.ToArray());
    }

    [Fact]
    public void Status_update_before_knownlist_despawn_stays_in_apply_order_with_lagging_dispatcher()
    {
        var deliveries = new ConcurrentQueue<string>();
        using var hold = new ManualResetEventSlim(false);
        using var dispatcher = new FanoutDispatcher(workerLoopPolicy: new ConfigurableFanoutWorkerLoopPolicy { HoldBeforeRead = hold });
        var fanout = new WorldFanoutSequencer(dispatcher);
        var inner = DispatchProxy.Create<IWorldEventPublisher, OrderingFakePublisher>();
        ((OrderingFakePublisher)(object)inner).Deliveries = deliveries;
        IWorldEventPublisher bridge = new OutboxingWorldEventPublisher(inner, fanout);

        fanout.Begin();
        bridge.FanoutStatusUpdate([2], new StatusUpdateMsg { ObjectId = 9, AttributeIds = [9], Values = [40] });
        bridge.FanoutKnownlistDiff(1, added: [], removed: [9]);
        fanout.Seal();

        hold.Set();
        fanout.Drain();

        Assert.Equal(["status", "despawn", "knownlist-diff"], deliveries.ToArray());
    }

    [Fact]
    public void Prepared_knownlist_diff_is_built_on_record_not_when_dispatcher_sends()
    {
        var deliveries = new ConcurrentQueue<string>();
        var inner = DispatchProxy.Create<IWorldEventPublisher, OrderingFakePublisher>();
        ((OrderingFakePublisher)(object)inner).Deliveries = deliveries;
        var dispatcher = new FanoutDispatcher();
        var fanout = new WorldFanoutSequencer(dispatcher);
        IWorldEventPublisher bridge = new OutboxingWorldEventPublisher(inner, fanout);

        fanout.Begin();
        ((OrderingFakePublisher)(object)inner).SetWorldState("tick");
        bridge.FanoutKnownlistDiff(1, [7], []);
        ((OrderingFakePublisher)(object)inner).SetWorldState("later");
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(["enter", "knownlist-diff tick"], deliveries.ToArray());
    }

    [Fact]
    public async Task Production_knownlist_diff_sends_all_despawns_before_spawns_through_lagging_dispatcher()
    {
        var opcodes = new ConcurrentQueue<ushort>();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, aoi: new GridAoi(1000));
        var (_, observer) = await kit.EnterAsync();
        int leaving1 = kit.World.SpawnMonsterAt(20001, observer.X + 120, observer.Y, observer.Z).ObjectId;
        int leaving2 = kit.World.SpawnMonsterAt(20001, observer.X + 130, observer.Y, observer.Z).ObjectId;
        int entering1 = kit.World.SpawnMonsterAt(20001, observer.X + 5000, observer.Y, observer.Z).ObjectId;
        int entering2 = kit.World.SpawnMonsterAt(20001, observer.X + 5100, observer.Y, observer.Z).ObjectId;

        var hub = new NetPresenceHub();
        await using var loopback = await PresenceLoopback.OpenAsync();
        hub.Register(observer.ObjectId, loopback.Connection, EntityId.FromObjectId(observer.ObjectId, 1));

        var ids = new EntityIdMap();
        var knownlist = new NetKnownlistFanout(kit.World, ids, hub, _ => 300, _ => 0);
        var inner = new NetWorldEventPublisher(kit.World, ids, hub, knownlist, _ => 300, _ => 0);

        using var hold = new ManualResetEventSlim(false);
        using var dispatcher = new FanoutDispatcher(workerLoopPolicy: new ConfigurableFanoutWorkerLoopPolicy { HoldBeforeRead = hold });
        var fanout = new WorldFanoutSequencer(dispatcher);
        IWorldEventPublisher bridge = new OutboxingWorldEventPublisher(inner, fanout);

        NetConnection connection = loopback.Connection;
        var previousTrace = NetConnection.OutboundTrace;
        NetConnection.OutboundTrace = (conn, env) =>
        {
            if (ReferenceEquals(conn, connection))
                opcodes.Enqueue(env.Opcode);
        };
        try
        {
            fanout.Begin();
            bridge.FanoutKnownlistDiff(observer.ObjectId, [entering1, entering2], [leaving1, leaving2]);
            fanout.Seal();
            try
            {
                Assert.Empty(opcodes);
            }
            finally
            {
                hold.Set();
            }

            fanout.Drain();
            Assert.True(
                SpinWait.SpinUntil(() => hub.IsOutboundDrained(observer.ObjectId), TimeSpan.FromSeconds(5)),
                "fan-out did not drain");

            var list = opcodes.ToArray();
            int lastDespawn = Array.FindLastIndex(list, o => o == NetOpcode.EntityDespawn);
            int firstSpawn = Array.FindIndex(list, o => o == NetOpcode.EntitySpawn);
            Assert.True(lastDespawn >= 0 && firstSpawn >= 0, "expected despawn and spawn opcodes on the wire");
            Assert.True(lastDespawn < firstSpawn, "despawn frames must precede spawn frames");
        }
        finally
        {
            NetConnection.OutboundTrace = previousTrace;
        }
    }

    [Fact]
    public void Knownlist_despawn_before_enter_stays_in_apply_order_with_lagging_dispatcher()
    {
        var deliveries = new ConcurrentQueue<string>();
        using var hold = new ManualResetEventSlim(false);
        using var dispatcher = new FanoutDispatcher(workerLoopPolicy: new ConfigurableFanoutWorkerLoopPolicy { HoldBeforeRead = hold });
        var fanout = new WorldFanoutSequencer(dispatcher);
        var inner = DispatchProxy.Create<IWorldEventPublisher, OrderingFakePublisher>();
        ((OrderingFakePublisher)(object)inner).Deliveries = deliveries;
        IWorldEventPublisher bridge = new OutboxingWorldEventPublisher(inner, fanout);

        fanout.Begin();
        bridge.FanoutKnownlistDiff(1, added: [], removed: [9]);
        bridge.FanoutKnownlistDiff(1, added: [9], removed: []);
        fanout.Seal();

        hold.Set();
        fanout.Drain();

        Assert.Equal(["despawn", "knownlist-diff", "enter", "knownlist-diff"], deliveries.ToArray());
    }

    [Fact]
    public void Knownlist_despawn_enter_then_status_update_stays_in_apply_order_with_lagging_dispatcher()
    {
        var deliveries = new ConcurrentQueue<string>();
        using var hold = new ManualResetEventSlim(false);
        using var dispatcher = new FanoutDispatcher(workerLoopPolicy: new ConfigurableFanoutWorkerLoopPolicy { HoldBeforeRead = hold });
        var fanout = new WorldFanoutSequencer(dispatcher);
        var inner = DispatchProxy.Create<IWorldEventPublisher, OrderingFakePublisher>();
        ((OrderingFakePublisher)(object)inner).Deliveries = deliveries;
        IWorldEventPublisher bridge = new OutboxingWorldEventPublisher(inner, fanout);

        fanout.Begin();
        bridge.FanoutKnownlistDiff(1, added: [], removed: [9]);
        bridge.FanoutKnownlistDiff(1, added: [9], removed: []);
        bridge.FanoutStatusUpdate([2], new StatusUpdateMsg { ObjectId = 9, AttributeIds = [9], Values = [12] });
        fanout.Seal();

        hold.Set();
        fanout.Drain();

        Assert.Equal(["despawn", "knownlist-diff", "enter", "knownlist-diff", "status"], deliveries.ToArray());
    }

    [Fact]
    public void Knownlist_diff_recorded_before_move_state_stays_in_apply_order_with_lagging_dispatcher()
    {
        var deliveries = new ConcurrentQueue<string>();
        using var hold = new ManualResetEventSlim(false);
        using var dispatcher = new FanoutDispatcher(workerLoopPolicy: new ConfigurableFanoutWorkerLoopPolicy { HoldBeforeRead = hold });
        var fanout = new WorldFanoutSequencer(dispatcher);
        var inner = DispatchProxy.Create<IWorldEventPublisher, OrderingFakePublisher>();
        ((OrderingFakePublisher)(object)inner).Deliveries = deliveries;
        IWorldEventPublisher bridge = new OutboxingWorldEventPublisher(inner, fanout);

        fanout.Begin();
        bridge.FanoutKnownlistDiff(1, added: [7], removed: []);
        bridge.FanoutMoveState([1], moverObjectId: 7, 1u, 0, 0, 0, 100, 0, 0, running: true);
        fanout.Seal();
        try
        {
            Assert.Empty(deliveries);
        }
        finally
        {
            hold.Set();
        }

        fanout.Drain();

        Assert.Equal(["enter", "knownlist-diff", "move-state"], deliveries.ToArray());
    }

    [Fact]
    public async Task Prepared_knownlist_spawn_payloads_stay_on_recorded_coordinates_when_world_moves_before_send()
    {
        var spawnX = new ConcurrentQueue<int>();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, aoi: new GridAoi(1000));
        var (_, observer) = await kit.EnterAsync();
        int enteringId = kit.World.SpawnMonsterAt(20001, observer.X + 5000, observer.Y, observer.Z).ObjectId;
        Assert.True(kit.World.TryGetEntityById(enteringId, out var entering));
        int capturedX = entering.X;

        var hub = new NetPresenceHub();
        await using var loopback = await PresenceLoopback.OpenAsync();
        hub.Register(observer.ObjectId, loopback.Connection, EntityId.FromObjectId(observer.ObjectId, 1));

        var ids = new EntityIdMap();
        var knownlist = new NetKnownlistFanout(kit.World, ids, hub, _ => 300, _ => 0);
        var inner = new NetWorldEventPublisher(kit.World, ids, hub, knownlist, _ => 300, _ => 0);

        using var hold = new ManualResetEventSlim(false);
        using var dispatcher = new FanoutDispatcher(workerLoopPolicy: new ConfigurableFanoutWorkerLoopPolicy { HoldBeforeRead = hold });
        var fanout = new WorldFanoutSequencer(dispatcher);
        IWorldEventPublisher bridge = new OutboxingWorldEventPublisher(inner, fanout);

        NetConnection connection = loopback.Connection;
        var previousTrace = NetConnection.OutboundTrace;
        NetConnection.OutboundTrace = (conn, env) =>
        {
            if (!ReferenceEquals(conn, connection) || env.Opcode != NetOpcode.EntitySpawn)
                return;
            var decoded = NetCodec.DecodeEntitySpawn(env.Payload);
            spawnX.Enqueue(decoded.X);
        };
        try
        {
            fanout.Begin();
            bridge.FanoutKnownlistDiff(observer.ObjectId, added: [enteringId], removed: []);
            entering.X += 8000;
            fanout.Seal();
            hold.Set();
            fanout.Drain();
            Assert.True(
                SpinWait.SpinUntil(() => hub.IsOutboundDrained(observer.ObjectId), TimeSpan.FromSeconds(5)),
                "fan-out did not drain");

            int wireX = Assert.Single(spawnX);
            Assert.Equal(capturedX, wireX);
            Assert.NotEqual(entering.X, wireX);
        }
        finally
        {
            NetConnection.OutboundTrace = previousTrace;
        }
    }

    [Fact]
    public async Task Encoded_knownlist_diff_emits_entity_despawn_before_entity_spawn()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, aoi: new GridAoi(1000));
        var (_, observer) = await kit.EnterAsync();
        int leaving1 = kit.World.SpawnMonsterAt(20001, observer.X + 120, observer.Y, observer.Z).ObjectId;
        int leaving2 = kit.World.SpawnMonsterAt(20001, observer.X + 130, observer.Y, observer.Z).ObjectId;
        int entering1 = kit.World.SpawnMonsterAt(20001, observer.X + 5000, observer.Y, observer.Z).ObjectId;
        int entering2 = kit.World.SpawnMonsterAt(20001, observer.X + 5100, observer.Y, observer.Z).ObjectId;

        var map = (EntityIdMap)kit.World.EntityWireGenerations;
        var fanout = new NetKnownlistFanout(kit.World, map, new NetPresenceHub(), _ => 300, _ => 0);
        var frames = fanout.EncodeKnownlistDiffNetFrames(
            observer.ObjectId,
            added: [entering1, entering2],
            removed: KnownlistRemoval.Capture(kit.World, [leaving1, leaving2]));

        int lastDespawn = frames.FindLastIndex(f => f.Opcode == NetOpcode.EntityDespawn);
        int firstSpawn = frames.FindIndex(f => f.Opcode == NetOpcode.EntitySpawn);
        Assert.True(lastDespawn >= 0 && firstSpawn >= 0, "expected both despawn and spawn frames");
        Assert.True(lastDespawn < firstSpawn, "despawn frames must precede spawn frames");
    }

    [Fact]
    public async Task Fanout_active_knownlist_diff_drains_pending_move_state_after_the_diff()
    {
        var m = new MoveVisibilityMailbox(new GridAoi(1000));
        var observer = await m.Bench.EnterAsync(x: MoveVisibilityMailbox.X0, y: MoveVisibilityMailbox.Y0);
        var mover = await m.Bench.EnterAsync(
            x: MoveVisibilityMailbox.X0 + 5000,
            y: MoveVisibilityMailbox.Y0,
            clearRecorder: false);

        lock (m.Rec.Calls)
            m.Rec.Calls.Clear();

        var ack = new MoveToMsg
        {
            ObjectId = mover.Player.ObjectId,
            OriginX = mover.Player.X,
            OriginY = mover.Player.Y,
            OriginZ = mover.Player.Z,
            DestX = MoveVisibilityMailbox.X0 + 1500,
            DestY = MoveVisibilityMailbox.Y0,
            DestZ = MoveVisibilityMailbox.Z0
        };

        m.Bench.World.BeginKnownlistDiff(mover.Session);
        try
        {
            m.Bench.World.KnownlistDiffBefore.UnionWith(mover.Player.Knownlist);
            m.Bench.World.KnownlistDiffAfter.UnionWith(mover.Player.Knownlist);
            m.Bench.World.KnownlistDiffAfter.Add(observer.Player.ObjectId);
            m.Bench.World.CapturePendingPacketMoveFanout([mover.Player.ObjectId], ack, running: true);
            m.Bench.World.FanoutActiveKnownlistDiff(mover.Session);
        }
        finally
        {
            m.Bench.World.EndKnownlistDiff();
        }

        List<object?[]> diffCalls;
        List<object?[]> moveCalls;
        List<string> sent;
        lock (m.Rec.Calls)
        {
            Assert.Equal(2, m.Rec.Calls.Count);
            sent = m.Rec.Calls.Select(c => c.Method).ToList();
            diffCalls = m.Rec.Of(nameof(IWorldEventPublisher.FanoutKnownlistDiff));
            moveCalls = m.Rec.Of(nameof(IWorldEventPublisher.FanoutMoveState));
        }

        Assert.Single(diffCalls);
        Assert.Single(moveCalls);
        Assert.Equal(mover.Player.ObjectId, (int)diffCalls[0][0]!);
        Assert.Contains(observer.Player.ObjectId, (IReadOnlyList<int>)diffCalls[0][1]!);
        Assert.Contains(mover.Player.ObjectId, (IReadOnlyList<int>)moveCalls[0][0]!);
        Assert.Equal(mover.Player.ObjectId, (int)moveCalls[0][1]!);

        int lastDiff = sent.LastIndexOf(nameof(IWorldEventPublisher.FanoutKnownlistDiff));
        int firstMove = sent.IndexOf(nameof(IWorldEventPublisher.FanoutMoveState));
        Assert.True(lastDiff >= 0, "expected a knownlist diff fan-out");
        Assert.True(firstMove > lastDiff, "no MoveState may precede a knownlist diff");
    }

    sealed class PresenceLoopback : IAsyncDisposable
    {
        readonly TcpListener _listener;
        readonly TcpClient _client;
        readonly NetServerSession _session;

        PresenceLoopback(TcpListener listener, TcpClient client, NetServerSession session)
        {
            _listener = listener;
            _client = client;
            _session = session;
            Connection = session.Connection;
        }

        public NetConnection Connection { get; }

        public static async Task<PresenceLoopback> OpenAsync()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var client = new TcpClient();
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
            var serverSide = listener.AcceptTcpClient();
            var session = NetServerTestPeer.OpenAuthenticated(serverSide, inboxCapacity: 256);
            return new PresenceLoopback(listener, client, session);
        }

        public async ValueTask DisposeAsync()
        {
            await _session.DisposeAsync();
            _client.Dispose();
            _listener.Stop();
        }
    }

    public class OrderingFakePublisher : DispatchProxy
    {
        public ConcurrentQueue<string> Deliveries { get; set; } = new();

        public string WorldState { get; private set; } = "";

        public void SetWorldState(string state) => WorldState = state;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            args ??= [];
            switch (method?.Name)
            {
                case nameof(IWorldEventPublisher.PrepareKnownlistDiff):
                    {
                        var added = (IReadOnlyList<int>)args[1]!;
                        var removed = (IReadOnlyList<int>)args[2]!;
                        string tick = WorldState;
                        return new PreparedFanout(
                            () =>
                            {
                                foreach (int _ in removed)
                                    Deliveries.Enqueue("despawn");
                                foreach (int _ in added)
                                    Deliveries.Enqueue("enter");
                                Deliveries.Enqueue(string.IsNullOrEmpty(tick) ? "knownlist-diff" : $"knownlist-diff {tick}");
                            },
                            [.. new[] { (int)args[0]! }.Concat(added).Concat(removed)]);
                    }
                case nameof(IWorldEventPublisher.PrepareCharInfo):
                    return (Action)(() => Deliveries.Enqueue("char-info"));
                case nameof(IWorldEventPublisher.FanoutStatusUpdate):
                    Deliveries.Enqueue("status");
                    return null;
                case nameof(IWorldEventPublisher.FanoutMoveState):
                    Deliveries.Enqueue("move-state");
                    return null;
                default:
                    throw new InvalidOperationException($"unexpected call {method?.Name}");
            }
        }
    }
}