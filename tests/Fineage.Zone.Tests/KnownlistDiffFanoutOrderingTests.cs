using System.Collections.Concurrent;
using System.Reflection;
using Fineage.Protocol;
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

        Assert.Equal(["char-info", "knownlist-diff"], deliveries.ToArray());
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

        Assert.Equal(["status", "knownlist-diff"], deliveries.ToArray());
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

        Assert.Single(deliveries);
        Assert.Equal("knownlist-diff tick", deliveries.Single());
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
                        string tick = WorldState;
                        return new PreparedFanout(
                            () => Deliveries.Enqueue(string.IsNullOrEmpty(tick) ? "knownlist-diff" : $"knownlist-diff {tick}"),
                            [.. new[] { (int)args[0]! }.Concat((IReadOnlyList<int>)args[1]!).Concat((IReadOnlyList<int>)args[2]!)]);
                    }
                case nameof(IWorldEventPublisher.PrepareCharInfo):
                    return (Action)(() => Deliveries.Enqueue("char-info"));
                case nameof(IWorldEventPublisher.FanoutStatusUpdate):
                    Deliveries.Enqueue("status");
                    return null;
                default:
                    throw new InvalidOperationException($"unexpected call {method?.Name}");
            }
        }
    }
}