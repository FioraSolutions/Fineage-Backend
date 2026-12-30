using System.Collections.Concurrent;
using System.Reflection;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Step 4 outbox: per-step batches, coalescing per (kind, subject, audience), and step-ordered sends.</summary>
public sealed class WorldFanoutOutboxTests
{
    [Fact]
    public void Status_updates_for_different_audiences_are_all_delivered()
    {
        var (bridge, rec, fanout) = Outbox();

        fanout.Begin();
        bridge.FanoutStatusUpdate([1, 2], Status(7, (Hp, 50)));
        bridge.FanoutStatusUpdate([1], Status(7, (Exp, 900)));
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(["[1,2] 7 9=50", "[1] 7 2=900"], rec.Sent);
    }

    [Fact]
    public void Absorbed_batches_keep_ordered_status_between_hits()
    {
        var publisher = (IWorldEventPublisher)DispatchProxy.Create<IWorldEventPublisher, FakePublisher>();
        var rec = (FakePublisher)(object)publisher;
        const int watcher = 1;
        const int target = 7;

        WorldFanoutBatch batch1 = OrderedHitThenHp(publisher, watcher, target, hp: 30);
        WorldFanoutBatch batch2 = OrderedHitThenHp(publisher, watcher, target, hp: 10);
        var combined = new WorldFanoutBatch();
        combined.Bind(publisher);
        combined.Absorb(batch1);
        combined.Absorb(batch2);

        rec.Sent.Clear();
        var cursor = combined.OpenCursor();
        while (cursor.MoveNext())
            cursor.Send();

        Assert.Equal(
            ["stance 7", $"[{watcher}] {target} 9=30", "stance 7", $"[{watcher}] {target} 9=10"],
            rec.Sent);
    }

    [Fact]
    public void Status_updates_for_one_audience_merge_attributes_with_the_latest_values_at_the_last_write()
    {
        var (bridge, rec, fanout) = Outbox();
        var first = Status(7, (Hp, 50), (MaxHp, 10));

        fanout.Begin();
        bridge.FanoutStatusUpdate([1], first);
        bridge.FanoutAttackStance([1], 7, 1u, true);
        bridge.FanoutStatusUpdate([1], Status(7, (Hp, 40)));
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(["stance 7", "[1] 7 10=10,9=40"], rec.Sent);
        Assert.Equal([Hp, MaxHp], first.AttributeIds);
        Assert.Equal([50, 10], first.Values);
    }

    [Fact]
    public void A_single_move_keeps_its_place_before_later_ordered_events()
    {
        var (bridge, rec, fanout) = Outbox();

        fanout.Begin();
        bridge.FanoutMoveState([1], 7, 1u, 0, 0, 0, 100, 0, 0, true);
        bridge.FanoutAttackStance([1], 7, 1u, true);
        bridge.FanoutMoveState([1], 8, 1u, 0, 0, 0, 5, 0, 0, true);
        bridge.FanoutMoveState([1], 8, 1u, 0, 0, 0, 6, 0, 0, true);
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(["move 7 to 100", "stance 7", "move 8 to 6"], rec.Sent);
    }

    [Fact]
    public void Status_update_for_moving_player_after_knownlist_enter_does_not_merge_before_enter()
    {
        var (bridge, rec, fanout) = Outbox();

        fanout.Begin();
        bridge.FanoutStatusUpdate([9], Status(1, (Hp, 80)));
        bridge.FanoutKnownlistDiff(1, added: [9], removed: []);
        bridge.FanoutStatusUpdate([9], Status(1, (Hp, 40)));
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(["[9] 1 9=80", "enter", "diff 1 seen ", "[9] 1 9=40"], rec.Sent);
    }

    [Fact]
    public void Move_state_after_despawn_and_enter_does_not_coalesce_across_knownlist_barriers()
    {
        var (bridge, rec, fanout) = Outbox();

        fanout.Begin();
        bridge.FanoutMoveState([2], 7, 1u, 0, 0, 0, 100, 0, 0, true);
        bridge.FanoutKnownlistDiff(2, added: [], removed: [7]);
        bridge.FanoutKnownlistDiff(2, added: [7], removed: []);
        bridge.FanoutMoveState([2], 7, 1u, 100, 0, 0, 200, 0, 0, true);
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(["move 7 to 100", "despawn", "diff 2 seen ", "enter", "diff 2 seen ", "move 7 to 200"], rec.Sent);
    }

    [Fact]
    public void Status_update_after_fanout_entity_despawn_does_not_merge_across_barrier()
    {
        var (bridge, rec, fanout) = Outbox();

        fanout.Begin();
        bridge.FanoutStatusUpdate([1], Status(7, (Hp, 80)));
        bridge.FanoutEntityDespawn([1], 7, 1u);
        bridge.FanoutStatusUpdate([1], Status(7, (Hp, 40)));
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(["[1] 7 9=80", "despawn 7", "[1] 7 9=40"], rec.Sent);
    }

    [Fact]
    public void Status_update_after_knownlist_despawn_does_not_merge_across_the_presence_barrier()
    {
        var (bridge, rec, fanout) = Outbox();

        fanout.Begin();
        bridge.FanoutStatusUpdate([1], Status(7, (Hp, 80)));
        bridge.FanoutKnownlistDiff(1, added: [], removed: [7]);
        bridge.FanoutStatusUpdate([1], Status(7, (Hp, 40)));
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(["[1] 7 9=80", "despawn", "diff 1 seen ", "[1] 7 9=40"], rec.Sent);
    }

    [Fact]
    public void World_reading_fanout_is_prepared_when_recorded_not_when_sent()
    {
        var (bridge, rec, fanout) = Outbox();

        fanout.Begin();
        rec.WorldState = "before";
        bridge.FanoutKnownlistDiff(1, [7], []);
        rec.WorldState = "after";
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(["enter", "diff 1 seen before"], rec.Sent);
    }

    [Fact]
    public void Watcher_lists_are_copied_when_recorded()
    {
        var (bridge, rec, fanout) = Outbox();
        var watchers = new List<int> { 1 };

        fanout.Begin();
        bridge.FanoutAttackStance(watchers, 7, 1u, true);
        watchers.Add(2);
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(["stance 7"], rec.Sent);
        Assert.Equal([1], rec.LastAudience);
    }

    [Fact]
    public void A_failed_send_is_logged_and_the_rest_of_the_batch_still_goes_out()
    {
        var (bridge, rec, fanout) = Outbox();

        fanout.Begin();
        bridge.FanoutAttackStance([1], 7, 1u, true);
        bridge.FanoutAttackStance([1], FakePublisher.Throws, 1u, true);
        bridge.FanoutAttackStance([1], 8, 1u, true);
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(["stance 7", "stance 8"], rec.Sent);
    }

    [Fact]
    public void A_send_outside_a_step_waits_for_sealed_batches_and_surfaces_its_own_failure()
    {
        var (bridge, rec, fanout) = Outbox(failFast: true);

        fanout.Begin();
        bridge.FanoutAttackStance([1], 7, 1u, true);
        fanout.Seal();
        fanout.Drain();
        bridge.FanoutAttackStance([1], 8, 1u, true);
        fanout.Drain();

        Assert.Equal(["stance 7", "stance 8"], rec.Sent);
        var failed = Assert.Throws<InvalidOperationException>(() =>
        {
            bridge.FanoutAttackStance([1], FakePublisher.Throws, 1u, true);
            fanout.Drain();
        });
        Assert.Contains("fan-out delivery failed", failed.Message);
    }

    [Fact]
    public void Seal_without_begin_is_rejected()
    {
        var fanout = new WorldFanoutSequencer(new FanoutDispatcher());
        Assert.Throws<InvalidOperationException>(() => fanout.Seal());
    }

    [Fact]
    public void Sends_from_steps_and_handlers_on_several_threads_arrive_in_step_order()
    {
        var (bridge, rec, fanout) = Outbox();
        var gate = new object();
        int next = 0;
        const int perThread = 400;

        void Step()
        {
            for (int i = 0; i < perThread; i++)
            {
                lock (gate)
                {
                    fanout.Begin();
                    bridge.FanoutAttackStance([1], ++next, 1u, true);
                    bridge.FanoutAttackStance([1], ++next, 1u, true);
                    fanout.Seal();
                }

                fanout.Drain();
            }
        }

        void Handler()
        {
            for (int i = 0; i < perThread; i++)
            {
                lock (gate)
                    bridge.FanoutAttackStance([1], ++next, 1u, true);
            }
        }

        Task.WaitAll(Task.Run(Step), Task.Run(Step), Task.Run(Handler));
        fanout.Drain();

        Assert.Equal(Enumerable.Range(1, next).Select(n => $"stance {n}"), rec.Sent);
    }

    [Fact]
    public void Move_attack_move_for_attacker_does_not_coalesce_across_attack_state()
    {
        const int watcher = 1;
        const int attacker = 11;
        const int target = 22;
        var (bridge, rec, fanout) = Outbox();

        fanout.Begin();
        bridge.FanoutMoveState([watcher], attacker, 1u, 0, 0, 0, 100, 0, 0, true);
        bridge.FanoutAttackState([watcher], new AttackMsg { AttackerObjectId = attacker, TargetObjectId = target, Damage = 3 });
        bridge.FanoutMoveState([watcher], attacker, 1u, 100, 0, 0, 200, 0, 0, true);
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(["move 11 to 100", "attack 11->22", "move 11 to 200"], rec.Sent);
    }

    [Fact]
    public void Move_attack_move_for_target_does_not_coalesce_across_attack_state()
    {
        const int watcher = 1;
        const int attacker = 11;
        const int target = 22;
        var (bridge, rec, fanout) = Outbox();

        fanout.Begin();
        bridge.FanoutMoveState([watcher], target, 1u, 0, 0, 0, 50, 0, 0, true);
        bridge.FanoutAttackState([watcher], new AttackMsg { AttackerObjectId = attacker, TargetObjectId = target, Damage = 3 });
        bridge.FanoutMoveState([watcher], target, 1u, 50, 0, 0, 60, 0, 0, true);
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(["move 22 to 50", "attack 11->22", "move 22 to 60"], rec.Sent);
    }

    [Fact]
    public void Move_cast_move_for_caster_and_target_stays_ordered()
    {
        const int watcher = 1;
        const int caster = 5;
        const int target = 6;
        var (bridge, rec, fanout) = Outbox();

        fanout.Begin();
        bridge.FanoutMoveState([watcher], caster, 1u, 0, 0, 0, 10, 0, 0, true);
        bridge.FanoutMoveState([watcher], target, 1u, 0, 0, 0, 20, 0, 0, true);
        bridge.FanoutMagicSkillUse([watcher], new MagicSkillUseMsg
        {
            CasterObjectId = caster,
            TargetObjectId = target,
            SkillId = 1,
            SkillLevel = 1,
            HitTimeMs = 1,
            ReuseDelayMs = 1,
            CastTimeMs = 1,
            CasterPos = new WorldPoint(0, 0, 0),
            TargetPos = new WorldPoint(1, 0, 0)
        });
        bridge.FanoutMoveState([watcher], caster, 1u, 10, 0, 0, 11, 0, 0, true);
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(
            ["move 5 to 10", "move 6 to 20", "cast 5->6", "move 5 to 11"],
            rec.Sent);
    }

    [Fact]
    public void Move_splash_attack_move_stays_ordered_for_splash_victim()
    {
        const int watcher = 1;
        const int attacker = 11;
        const int splash = 22;
        var (bridge, rec, fanout) = Outbox();

        fanout.Begin();
        bridge.FanoutMoveState([watcher], splash, 1u, 0, 0, 0, 3, 0, 0, true);
        bridge.FanoutAttackState([watcher], new AttackMsg
        {
            AttackerObjectId = attacker,
            TargetObjectId = 99,
            Damage = 1,
            SplashHits = [new AttackSplashHit(splash, 2, 0)]
        });
        bridge.FanoutMoveState([watcher], splash, 1u, 3, 0, 0, 4, 0, 0, true);
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(["move 22 to 3", "attack 11->99", "move 22 to 4"], rec.Sent);
    }

    [Fact]
    public void Move_attack_move_stays_ordered_when_dispatcher_lags()
    {
        const int watcher = 1;
        const int attacker = 11;
        var deliveries = new ConcurrentQueue<string>();
        using var hold = new ManualResetEventSlim(initialState: false);
        using var dispatcher = new FanoutDispatcher(workerLoopPolicy: new ConfigurableFanoutWorkerLoopPolicy { HoldBeforeRead = hold });
        var fanout = new WorldFanoutSequencer(dispatcher);
        var inner = DispatchProxy.Create<IWorldEventPublisher, FakePublisher>();
        ((FakePublisher)(object)inner).Deliveries = deliveries;
        IWorldEventPublisher bridge = new OutboxingWorldEventPublisher(inner, fanout);

        fanout.Begin();
        bridge.FanoutMoveState([watcher], attacker, 1u, 0, 0, 0, 7, 0, 0, true);
        bridge.FanoutAttackState([watcher], new AttackMsg { AttackerObjectId = attacker, TargetObjectId = 99, Damage = 1 });
        bridge.FanoutMoveState([watcher], attacker, 1u, 7, 0, 0, 8, 0, 0, true);
        fanout.Seal();
        Assert.Empty(deliveries);

        hold.Set();
        fanout.Drain();

        Assert.Equal(["move 11 to 7", "attack 11->99", "move 11 to 8"], deliveries.ToArray());
    }

    [Fact]
    public void Move_launched_move_for_caster_does_not_coalesce_across_visual()
    {
        const int watcher = 1;
        const int caster = 15;
        const int target = 16;
        var (bridge, rec, fanout) = Outbox();

        fanout.Begin();
        bridge.FanoutMoveState([watcher], caster, 1u, 0, 0, 0, 30, 0, 0, true);
        bridge.FanoutMagicSkillLaunched([watcher], caster, skillId: 3, skillLevel: 1, [target], []);
        bridge.FanoutMoveState([watcher], caster, 1u, 30, 0, 0, 31, 0, 0, true);
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(["move 15 to 30", "launched 15", "move 15 to 31"], rec.Sent);
    }

    [Fact]
    public void Move_canceled_move_for_caster_does_not_coalesce_across_visual()
    {
        const int watcher = 1;
        const int caster = 17;
        var (bridge, rec, fanout) = Outbox();

        fanout.Begin();
        bridge.FanoutMoveState([watcher], caster, 1u, 0, 0, 0, 40, 0, 0, true);
        bridge.FanoutMagicSkillCanceled([watcher], caster);
        bridge.FanoutMoveState([watcher], caster, 1u, 40, 0, 0, 41, 0, 0, true);
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(["move 17 to 40", "canceled 17", "move 17 to 41"], rec.Sent);
    }

    [Fact]
    public void Move_stance_move_does_not_coalesce_across_attack_stance()
    {
        const int watcher = 1;
        const int entity = 18;
        var (bridge, rec, fanout) = Outbox();

        fanout.Begin();
        bridge.FanoutMoveState([watcher], entity, 1u, 0, 0, 0, 50, 0, 0, true);
        bridge.FanoutAttackStance([watcher], entity, 1u, true);
        bridge.FanoutMoveState([watcher], entity, 1u, 50, 0, 0, 51, 0, 0, true);
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(["move 18 to 50", "stance 18", "move 18 to 51"], rec.Sent);
    }

    [Fact]
    public void Mass_fight_bystander_moves_coalesce_while_attacks_stay_separate()
    {
        const int watcher = 1;
        const int attacker = 50;
        const int bystander = 60;
        var (bridge, rec, fanout) = Outbox();
        WorldFanoutBatch? recorded = null;

        fanout.Begin();
        for (int i = 0; i < 10; i++)
        {
            bridge.FanoutMoveState([watcher], bystander, 1u, 0, 0, 0, 100 + i, 0, 0, true);
            bridge.FanoutAttackState([watcher], new AttackMsg { AttackerObjectId = attacker, TargetObjectId = 70 + i, Damage = 1 });
        }

        recorded = fanout.Recording;
        Assert.NotNull(recorded);
        fanout.Seal();
        fanout.Drain();

        int bystanderMoves = rec.Sent.Count(line => line.StartsWith($"move {bystander} ", StringComparison.Ordinal));
        Assert.Equal(1, bystanderMoves);
        Assert.Equal(10, rec.Sent.Count(line => line.StartsWith("attack ", StringComparison.Ordinal)));
        Assert.Equal(9, recorded.Coalesced);
    }

    [Fact]
    public void Permuted_audiences_of_a_replaceable_write_coalesce()
    {
        var (bridge, rec, fanout) = Outbox();

        fanout.Begin();
        bridge.FanoutMoveState([2, 1], 7, 1u, 0, 0, 0, 4, 0, 0, true);
        bridge.FanoutMoveState([1, 2], 7, 1u, 0, 0, 0, 9, 0, 0, true);
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(["move 7 to 9"], rec.Sent);
    }

    [Fact]
    public void Repeated_sends_to_one_audience_allocate_under_half_the_closure_shape()
    {
        const int n = 200;
        var (bridge, _, fanout) = Outbox();
        int[] watchers = [1];
        fanout.Begin();
        for (int i = 0; i < 300; i++)
            bridge.FanoutAttackStance(watchers, i, 1u, true);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < n; i++)
            bridge.FanoutAttackStance(watchers, i, 1u, true);
        long recorded = GC.GetAllocatedBytesForCurrentThread() - before;
        fanout.Seal();
        fanout.Drain();

        long baseline = ClosureShapedAllocations(n);
        Assert.True(recorded * 2 < baseline, $"fan-out recorded {recorded} bytes, closure shape {baseline}");
    }

    static long ClosureShapedAllocations(int n)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        var entries = new List<Action>(n);
        for (int i = 0; i < n; i++)
        {
            int[] copied = [1];
            int id = i;
            entries.Add(() => _ = copied[0] + id);
        }

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    const int Hp = InterludeStatus.CurHp;
    const int MaxHp = InterludeStatus.MaxHp;
    const int Exp = InterludeStatus.Exp;

    static StatusUpdateMsg Status(int objectId, params (int Id, int Value)[] attributes) => new()
    {
        ObjectId = objectId,
        AttributeIds = [.. attributes.Select(a => a.Id)],
        Values = [.. attributes.Select(a => a.Value)]
    };

    static WorldFanoutBatch OrderedHitThenHp(IWorldEventPublisher publisher, int watcher, int target, int hp)
    {
        var batch = new WorldFanoutBatch();
        batch.Bind(publisher);
        var audience = AudienceSnapshots.Capture([watcher], sort: false);
        batch.AddOrdered(FanoutKind.AttackStance, audience, new FanoutArgs(A: target, SubjectGeneration: 1, Flag: true));
        batch.AddOrdered(FanoutKind.StatusUpdate, audience,
            new FanoutArgs(Payload: Status(target, (Hp, hp))));
        return batch;
    }

    internal static (IWorldEventPublisher Bridge, FakePublisher Rec, WorldFanoutSequencer Fanout) Outbox(bool failFast = false)
    {
        var inner = DispatchProxy.Create<IWorldEventPublisher, FakePublisher>();
        var dispatcher = new FanoutDispatcher { FailFast = failFast };
        var fanout = new WorldFanoutSequencer(dispatcher);
        return (new OutboxingWorldEventPublisher(inner, fanout), (FakePublisher)(object)inner, fanout);
    }

    public class FakePublisher : DispatchProxy
    {
        public const int Throws = -1;

        public List<string> Sent { get; } = [];

        public ConcurrentQueue<string>? Deliveries { get; set; }

        public string WorldState { get; set; } = "";

        public int[] LastAudience { get; private set; } = [];

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            args ??= [];
            switch (method?.Name)
            {
                case nameof(IWorldEventPublisher.PrepareKnownlistDiff):
                    {
                        int self = (int)args[0]!;
                        var added = (IReadOnlyList<int>)args[1]!;
                        var removed = (IReadOnlyList<int>)args[2]!;
                        string seen = WorldState;
                        Action send = () =>
                        {
                            foreach (int _ in removed)
                                Add("despawn");
                            foreach (int _ in added)
                                Add("enter");
                            Add($"diff {self} seen {seen}");
                        };
                        var audience = new HashSet<int> { self };
                        foreach (int id in removed)
                            audience.Add(id);
                        foreach (int id in added)
                            audience.Add(id);
                        return new PreparedFanout(send, [.. audience]);
                    }
                case nameof(IWorldEventPublisher.FanoutAttackStance):
                    if ((int)args[1]! == Throws)
                        throw new InvalidOperationException("send failed");
                    LastAudience = [.. (IReadOnlyList<int>)args[0]!];
                    Add($"stance {args[1]}");
                    return null;
                case nameof(IWorldEventPublisher.FanoutAttackState):
                    {
                        var attack = (AttackMsg)args[1]!;
                        Add($"attack {attack.AttackerObjectId}->{attack.TargetObjectId}");
                        return null;
                    }
                case nameof(IWorldEventPublisher.FanoutMagicSkillUse):
                    {
                        var cast = (MagicSkillUseMsg)args[1]!;
                        Add($"cast {cast.CasterObjectId}->{cast.TargetObjectId}");
                        return null;
                    }
                case nameof(IWorldEventPublisher.FanoutMagicSkillLaunched):
                    Add($"launched {args[1]}");
                    return null;
                case nameof(IWorldEventPublisher.FanoutMagicSkillCanceled):
                    Add($"canceled {args[1]}");
                    return null;
                case nameof(IWorldEventPublisher.FanoutMoveState):
                    Add($"move {args[1]} to {args[6]}");
                    return null;
                case nameof(IWorldEventPublisher.FanoutStatusUpdate):
                    var status = (StatusUpdateMsg)args[1]!;
                    string attributes = string.Join(",", status.AttributeIds.Zip(status.Values, (id, v) => $"{id}={v}"));
                    string skillCost = status.HpIsSkillCost ? " skillcost" : "";
                    Add($"[{string.Join(",", (IReadOnlyList<int>)args[0]!)}] {status.ObjectId} {attributes}{skillCost}".TrimEnd());
                    return null;
                case nameof(IWorldEventPublisher.FanoutEntityDespawn):
                    Add($"despawn {args[1]}");
                    return null;
                case nameof(IWorldEventPublisher.FanoutTargetSelected):
                    Add($"target {args[1]} by {args[3]}");
                    return null;
                case nameof(IWorldEventPublisher.FanoutSocialAction):
                    Add($"social {args[1]}");
                    return null;
                default:
                    throw new InvalidOperationException($"unexpected call {method?.Name}");
            }
        }

        void Add(string line)
        {
            if (Deliveries != null)
            {
                Deliveries.Enqueue(line);
                return;
            }

            lock (Sent)
                Sent.Add(line);
        }
    }
}
