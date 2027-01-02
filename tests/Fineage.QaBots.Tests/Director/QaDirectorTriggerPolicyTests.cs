using Fineage.QaBots.Brain;
using Fineage.QaBots.Director;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests.Director;

public sealed class QaDirectorTriggerPolicyTests
{
    static QaAutonomousBrainConfig Config() => new() { MinShotStack = 5 };

    static BotPerceptionSnapshot MinimalPerception(int shots = 100) =>
        new()
        {
            Id = "t",
            Why = "test",
            Self = new PerceptionSelf(1, 0, 100, 100, "stand", "none", 0, 10, 10, shots),
            Place = new PerceptionPlace("Talking Island", "TI", "outdoor", null),
            Npcs = [],
            Mobs = [],
            Loot = new PerceptionLoot(0, -1),
            Quests = [],
            Grounds = [],
            Places = [],
            Plan = "hunt",
            Last10Min = new PerceptionLast10Min(0, 0, 0, 0),
            Failures = [],
        };

    static QaWorldSnapshot Snap(int level = 1, int bagCount = 0)
    {
        var bag = Enumerable.Range(0, bagCount)
            .Select(i => new QaBagEntry(i, 57, 1, 0, ""))
            .ToList();
        return new QaWorldSnapshot(
            1,
            -71338,
            258271,
            -3104,
            80,
            100,
            40,
            50,
            level,
            0,
            0,
            0,
            false,
            null,
            new QaEquippedSnapshot([], bag, 0, level),
            [],
            DateTimeOffset.UtcNow);
    }

    [Fact]
    public void Cooldown_blocks_calls_within_fifteen_seconds()
    {
        var state = new QaAutonomousBrainPolicyState
        {
            DirectorBaselineRecorded = true,
            DirectorLastCallUtc = DateTimeOffset.UtcNow.AddSeconds(-5),
            DirectorSliceStallSignal = true,
        };
        bool hit = QaDirectorTriggerPolicy.TryBuildTrigger(
            Snap(),
            Config(),
            state,
            MinimalPerception(),
            DateTimeOffset.UtcNow,
            out _,
            out _);
        Assert.False(hit);
    }

    [Fact]
    public void Slice_stall_signal_requests_goal_once()
    {
        var snap = Snap();
        var perception = MinimalPerception();
        var state = new QaAutonomousBrainPolicyState
        {
            DirectorBaselineRecorded = true,
            DirectorObservedLevel = 1,
            DirectorObservedRegionHash = QaDirectorTriggerPolicy.ComputeRegionHash(snap, perception),
            DirectorSliceStallSignal = true,
        };
        bool hit = QaDirectorTriggerPolicy.TryBuildTrigger(
            snap,
            Config(),
            state,
            perception,
            DateTimeOffset.UtcNow,
            out QaDirectorTrigger trigger,
            out _);
        Assert.True(hit);
        Assert.Equal(QaDirectorTrigger.StuckSliceStall, trigger);
        DateTimeOffset first = DateTimeOffset.UtcNow;
        QaDirectorTriggerPolicy.ConsumeTriggerSideEffects(state, trigger, snap, perception, first);
        Assert.False(state.DirectorSliceStallSignal);
        Assert.False(state.DirectorStallLatchConsumed);
        state.DirectorLastCallUtc = first;
        hit = QaDirectorTriggerPolicy.TryBuildTrigger(
            snap,
            Config(),
            state,
            perception,
            first.AddSeconds(20),
            out _,
            out _);
        Assert.False(hit);
    }

    [Fact]
    public void Baseline_snapshot_emits_no_trigger()
    {
        var state = new QaAutonomousBrainPolicyState();
        QaDirectorTriggerPolicy.SyncObservedState(Snap(), Config(), state, MinimalPerception(shots: 0), DateTimeOffset.UtcNow);
        Assert.True(state.DirectorBaselineRecorded);
        bool hit = QaDirectorTriggerPolicy.TryBuildTrigger(
            Snap(),
            Config(),
            state,
            MinimalPerception(shots: 0),
            DateTimeOffset.UtcNow,
            out _,
            out _);
        Assert.False(hit);
    }
}