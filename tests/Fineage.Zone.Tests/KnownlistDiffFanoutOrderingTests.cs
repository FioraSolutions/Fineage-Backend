using System.Collections.Concurrent;
using System.Reflection;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;
using Fineage.Zone.Interest;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// BE-1 (#1426): knownlist diffs recorded on the simulation batch must stay ordered with other fan-out for each recipient.
/// </summary>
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
    public void Knownlist_diff_despawn_phase_is_sent_before_enter_phase_when_dispatcher_lags()
    {
        var deliveries = new ConcurrentQueue<string>();
        using var hold = new ManualResetEventSlim(false);
        using var dispatcher = new FanoutDispatcher(workerLoopPolicy: new ConfigurableFanoutWorkerLoopPolicy { HoldBeforeRead = hold });
        var fanout = new WorldFanoutSequencer(dispatcher);
        var inner = DispatchProxy.Create<IWorldEventPublisher, OrderingFakePublisher>();
        ((OrderingFakePublisher)(object)inner).Deliveries = deliveries;
        IWorldEventPublisher bridge = new OutboxingWorldEventPublisher(inner, fanout);

        fanout.Begin();
        bridge.FanoutKnownlistDiff(1, added: [7], removed: [9]);
        fanout.Seal();
        Assert.Empty(deliveries);

        hold.Set();
        fanout.Drain();

        Assert.Equal(["despawn", "enter", "knownlist-diff"], deliveries.ToArray());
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
        bridge.FanoutMoveState([1], moverObjectId: 1, 0, 0, 0, 100, 0, 0, running: true);
        fanout.Seal();

        hold.Set();
        fanout.Drain();

        Assert.Equal(["enter", "knownlist-diff", "move-state"], deliveries.ToArray());
    }

    [Fact]
    public async Task Encoded_knownlist_diff_emits_entity_despawn_before_entity_spawn()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, aoi: new GridAoi(1000));
        var (_, observer) = await kit.EnterAsync();
        int leaving = kit.World.SpawnMonsterAt(20001, observer.X + 120, observer.Y, observer.Z).ObjectId;
        int entering = kit.World.SpawnMonsterAt(20001, observer.X + 5000, observer.Y, observer.Z).ObjectId;

        var fanout = new NetKnownlistFanout(kit.World, new EntityIdMap(), new NetPresenceHub(), _ => 300, _ => 0);
        var frames = fanout.EncodeKnownlistDiffNetFrames(observer.ObjectId, added: [entering], removed: [leaving]);

        int lastDespawn = frames.FindLastIndex(f => f.Opcode == NetOpcode.EntityDespawn);
        int firstSpawn = frames.FindIndex(f => f.Opcode == NetOpcode.EntitySpawn);
        Assert.True(lastDespawn >= 0 && firstSpawn >= 0, "expected both despawn and spawn frames");
        Assert.True(lastDespawn < firstSpawn, "despawn frames must precede spawn frames");
    }

    [Fact]
    public async Task Fanout_active_knownlist_diff_drains_pending_move_state_after_the_diff()
    {
        var m = new MoveVisibilityMailbox(new GridAoi(1000));
        var observer = await m.EnterAsync(MoveVisibilityMailbox.X0, MoveVisibilityMailbox.Y0);
        var mover = await m.EnterAsync(MoveVisibilityMailbox.X0 + 5000, MoveVisibilityMailbox.Y0);

        lock (m.Rec.Calls)
            m.Rec.Calls.Clear();

        var ack = new MoveToMsg
        {
            ObjectId = mover.ObjectId,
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
            m.Bench.World.KnownlistDiffAfter.Add(observer.ObjectId);
            m.Bench.World.CapturePendingPacketMoveFanout([mover.ObjectId], ack, running: true);
            m.Bench.World.FanoutActiveKnownlistDiff(mover.Session);
        }
        finally
        {
            m.Bench.World.EndKnownlistDiff();
        }

        List<string> sent;
        lock (m.Rec.Calls)
            sent = m.Rec.Calls.Select(c => c.Method).ToList();

        int diffAt = sent.IndexOf(nameof(IWorldEventPublisher.FanoutKnownlistDiff));
        int moveAt = sent.FindLastIndex(n => n == nameof(IWorldEventPublisher.FanoutMoveState));
        Assert.True(diffAt >= 0, "expected a knownlist diff fan-out");
        Assert.True(moveAt > diffAt, "MoveState must be recorded after the knownlist diff");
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