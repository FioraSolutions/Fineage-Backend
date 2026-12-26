using System.Reflection;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>BE-6 / BE-9.1 (#1426): reliable player-owned combat fan-out and batch accounting.</summary>
public sealed class CombatReliableFanoutTests
{
    [Fact]
    public void Reliable_player_combat_entries_are_not_marked_droppable_visuals()
    {
        var batch = new WorldFanoutBatch(softSendWork: 1);
        batch.AddOrdered(
            FanoutKind.TargetSelected,
            AudienceSnapshots.Capture([7], sort: false),
            new FanoutArgs(A: 3, C: 7),
            reliableDelivery: true);
        batch.AddOrdered(
            FanoutKind.TargetSelected,
            AudienceSnapshots.Capture([9], sort: false),
            new FanoutArgs(A: 3, C: 7),
            reliableDelivery: false);
        batch.AddOrdered(
            FanoutKind.TargetSelected,
            AudienceSnapshots.Capture([10], sort: false),
            new FanoutArgs(A: 3, C: 7),
            reliableDelivery: false);

        Assert.Single(Entries(batch), e => e is { Kind: FanoutKind.TargetSelected, Dropped: false, ReliableDelivery: true });
        Assert.Contains(
            Entries(batch),
            e => e is { Kind: FanoutKind.TargetSelected, Dropped: false, ReliableDelivery: false }
                && AudienceSnapshots.Watchers(e.Audience).SequenceEqual([10]));
        Assert.Contains(
            Entries(batch),
            e => e is { Kind: FanoutKind.TargetSelected, Dropped: true, ReliableDelivery: false }
                && AudienceSnapshots.Watchers(e.Audience).SequenceEqual([9]));
        Assert.Equal(2, batch.Count);
    }

    [Fact]
    public void MagicSkillCanceled_records_as_reliable_and_survives_soft_pressure()
    {
        var batch = new WorldFanoutBatch(softSendWork: 1);
        for (int i = 0; i < 6; i++)
            batch.AddOrdered(
                FanoutKind.SocialAction,
                AudienceSnapshots.Capture([1, 2], sort: false),
                new FanoutArgs(A: 1, B: SocialActionId.Victory.Value));
        batch.AddOrdered(
            FanoutKind.MagicSkillCanceled,
            AudienceSnapshots.Capture([1, 2], sort: false),
            new FanoutArgs(A: 5),
            reliableDelivery: true);

        var cancel = Entries(batch).Single(e => e is { Kind: FanoutKind.MagicSkillCanceled, Dropped: false });
        Assert.True(cancel.ReliableDelivery);
        Assert.Equal(2, batch.Count);
    }

    [Fact]
    public void Player_own_TargetUnselected_survives_soft_pressure()
    {
        var batch = new WorldFanoutBatch(softSendWork: 1);
        for (int i = 0; i < 6; i++)
            batch.AddOrdered(
                FanoutKind.SocialAction,
                AudienceSnapshots.Capture([5], sort: false),
                new FanoutArgs(A: 1, B: SocialActionId.Victory.Value));
        batch.AddOrdered(
            FanoutKind.TargetUnselected,
            AudienceSnapshots.Capture([7], sort: false),
            new FanoutArgs(A: 4, B: 7),
            reliableDelivery: true);

        Assert.Single(Entries(batch), e => e is { Kind: FanoutKind.TargetUnselected, Dropped: false, ReliableDelivery: true });
        Assert.True(batch.DroppedVisuals > 0);
    }

    [Fact]
    public void Absorb_count_matches_cursor_yielded_entries_when_region_shed_visuals()
    {
        var publisher = (IWorldEventPublisher)DispatchProxy.Create<IWorldEventPublisher, WorldFanoutOutboxTests.FakePublisher>();
        var region = new WorldFanoutBatch(softSendWork: 1);
        region.Bind(publisher);
        for (int i = 0; i < 4; i++)
            region.AddOrdered(
                FanoutKind.SocialAction,
                AudienceSnapshots.Capture([1], sort: false),
                new FanoutArgs(A: 9, B: SocialActionId.Victory.Value));
        region.AddOrdered(
            FanoutKind.MagicSkillCanceled,
            AudienceSnapshots.Capture([1], sort: false),
            new FanoutArgs(A: 5),
            reliableDelivery: true);
        Assert.True(region.DroppedVisuals > 0);

        var combined = new WorldFanoutBatch();
        combined.Bind(publisher);
        combined.Absorb(region);

        int yielded = 0;
        var cursor = combined.OpenCursor();
        while (cursor.MoveNext())
            yielded++;

        Assert.True(combined.DroppedVisuals > 0, "absorbed shed visuals stay metrics-only and must not shrink Count");
        Assert.Equal(combined.Count, yielded);
    }

    [Fact]
    public void Attack_send_failure_kind_does_not_require_disconnect()
    {
        Assert.False(FanoutCombatDelivery.DisconnectRecipientsOnSendFailure(FanoutKind.AttackState));
        Assert.False(FanoutCombatDelivery.DisconnectRecipientsOnSendFailure(FanoutKind.MagicSkillCanceled));
        Assert.True(FanoutCombatDelivery.DisconnectRecipientsOnSendFailure(FanoutKind.EntityDespawn));
        Assert.True(FanoutCombatDelivery.DisconnectRecipientsOnSendFailure(FanoutKind.InventoryUpdate));
    }

    [Fact]
    public void Prepared_send_with_empty_audience_runs_without_watchers_lookup()
    {
        var batch = new WorldFanoutBatch();
        int ran = 0;
        batch.AddPrepared(() => ran++);
        var cursor = batch.OpenCursor();
        Assert.True(cursor.MoveNext());
        cursor.Send();
        Assert.Equal(1, ran);
        Assert.Empty(AudienceSnapshots.Watchers(default));
    }

    [Fact]
    public void Attack_state_send_failure_surfaces_from_dispatch_invoke()
    {
        var publisher = (IWorldEventPublisher)DispatchProxy.Create<IWorldEventPublisher, ThrowOnAttackProxy>();
        var args = new FanoutArgs(Payload: new AttackMsg { AttackerObjectId = 7, TargetObjectId = 9 });
        Assert.Throws<InvalidOperationException>(() =>
            FanoutDispatch.Invoke(publisher, FanoutKind.AttackState, AudienceSnapshots.Capture([7], sort: false), args));
    }

    class ThrowOnAttackProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name == nameof(IWorldEventPublisher.FanoutAttackState))
                throw new InvalidOperationException("fanout send failed");
            return null;
        }
    }

    [Fact]
    public void Outboxing_splits_self_and_bystander_combat_fanout()
    {
        var (bridge, _, fanout) = WorldFanoutOutboxTests.Outbox();
        fanout.Begin();
        bridge.FanoutMagicSkillUse([2, 3], new MagicSkillUseMsg
        {
            CasterObjectId = 2,
            TargetObjectId = 4,
            SkillId = 1,
            SkillLevel = 1,
            CastTimeMs = 100,
            CasterPos = new WorldPoint(0, 0, 0),
            TargetPos = new WorldPoint(1, 0, 0)
        });
        var batch = fanout.Recording;
        Assert.NotNull(batch);
        var casts = Entries(batch!).Where(e => e.Kind == FanoutKind.MagicSkillUse).ToList();
        Assert.Equal(2, casts.Count);
        Assert.Contains(casts, e => e.ReliableDelivery && AudienceSnapshots.Watchers(e.Audience).SequenceEqual([2]));
        Assert.Contains(casts, e => !e.ReliableDelivery && AudienceSnapshots.Watchers(e.Audience).SequenceEqual([3]));
        fanout.Seal();
    }

    static IEnumerable<FanoutDescriptor> Entries(WorldFanoutBatch batch)
    {
        var field = typeof(WorldFanoutBatch).GetField("_entries", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (List<FanoutDescriptor>)field.GetValue(batch)!;
    }
}