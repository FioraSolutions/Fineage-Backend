using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Invariants;

public sealed class SoakProgressInvariant : IQaInvariant
{
    readonly TimeProvider _time;

    public SoakProgressInvariant(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public string Name => "SoakProgressInvariant";

    public IEnumerable<QaInvariantFinding> Check(QaBehaviorContext ctx, QaWorldSnapshot snapshot, DateTimeOffset now)
    {
        var stall = TimeSpan.FromSeconds(ctx.Scenario.ProgressStallSeconds);
        return ctx.ActivityTracker.CheckInvariant(
            ctx,
            snapshot,
            stall,
            QaActivityTrackerMode.SoakActivity,
            _time);
    }
}