using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Invariants;

public sealed class ProgressInvariant : IQaInvariant
{
    readonly TimeProvider _time;

    public ProgressInvariant(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public string Name => "ProgressInvariant";

    public IEnumerable<QaInvariantFinding> Check(QaBehaviorContext ctx, QaWorldSnapshot snapshot, DateTimeOffset now)
    {
        var stall = TimeSpan.FromSeconds(ctx.Scenario.ProgressStallSeconds);
        return ctx.ActivityTracker.CheckInvariant(
            ctx,
            snapshot,
            stall,
            QaActivityTrackerMode.SmokeProgressOnly,
            _time);
    }
}