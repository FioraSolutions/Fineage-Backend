using Fineage.QaBots.Sdk;
using Fineage.QaBots.Tests.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Sdk;

public sealed class QaUnreachableHuntTargetIgnoreTests
{
    [Fact]
    public void Ignores_object_after_two_failed_engagements()
    {
        var time = new FakeTimeProvider();
        var gate = new QaUnreachableHuntTargetIgnore();
        const int mob = 93_110;

        gate.RecordFailedEngagement(mob, time);
        Assert.False(gate.IsIgnored(mob, time));

        gate.RecordFailedEngagement(mob, time);
        Assert.True(gate.IsIgnored(mob, time));
    }

    [Fact]
    public void Hit_clears_failure_counter()
    {
        var time = new FakeTimeProvider();
        var gate = new QaUnreachableHuntTargetIgnore();
        const int mob = 93_110;

        gate.RecordFailedEngagement(mob, time);
        gate.RecordHit(mob);
        gate.RecordFailedEngagement(mob, time);
        Assert.False(gate.IsIgnored(mob, time));
    }
}