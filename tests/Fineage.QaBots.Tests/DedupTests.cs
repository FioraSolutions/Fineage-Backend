using Fineage.QaBots.Invariants;
using Fineage.QaBots.Reporting;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class DedupTests
{
    [Fact]
    public void Repeat_increments_count_not_rows()
    {
        var collector = new QaAnomalyCollector();
        var trace = new QaTraceRingBuffer();
        var snap = new QaWorldSnapshot(
            1, 100, 200, -3000, 10, 10, 5, 5, 1, 0, 0, 0, false, null,
            new QaEquippedSnapshot([], [], 0, 1),
            [],
            DateTimeOffset.UtcNow);
        var finding = new QaInvariantFinding(
            "ProgressInvariant",
            "progress_stall",
            "stuck",
            0,
            "kill_gremlin",
            null,
            Stuck: true,
            DateTimeOffset.UtcNow);
        collector.Add(finding, trace, snap);
        collector.Add(finding, trace, snap);
        Assert.Single(collector.Anomalies);
        Assert.Equal(2, collector.Anomalies[0].RepeatCount);
    }
}