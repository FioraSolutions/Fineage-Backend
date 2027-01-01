using Fineage.QaBots.Brain;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests.Brain;

public sealed class AutonomousSliceTests
{
    [Fact]
    public void Slice_budget_is_shorter_than_step_budget_to_avoid_false_timeouts()
    {
        var scenario = new QaScenario { Name = "panel", CommandTimeoutSeconds = 90 };
        TimeSpan step = QaScenarioTiming.StepBudget(scenario);
        TimeSpan slice = QaScenarioTiming.AutonomousSliceBudget(scenario);
        Assert.True(slice < step);
        Assert.True(slice.TotalSeconds >= 15);
    }

    [Fact]
    public void Slice_continuation_marker_is_recognized()
    {
        var ok = new QaActionResult.Ok(AutonomousProgressionExecutor.SliceDetail);
        Assert.True(AutonomousProgressionBehavior.IsSliceContinuation(ok));
        Assert.False(AutonomousProgressionBehavior.IsSliceContinuation(new QaActionResult.Ok("other")));
    }

    [Fact]
    public void Zero_progress_slice_timeout_is_not_continuation()
    {
        var stalled = new QaActionResult.Timeout(AutonomousProgressionExecutor.SliceZeroProgressDetail);
        Assert.True(AutonomousProgressionBehavior.IsSliceZeroProgress(stalled));
        Assert.False(AutonomousProgressionBehavior.IsSliceContinuation(stalled));
    }
}