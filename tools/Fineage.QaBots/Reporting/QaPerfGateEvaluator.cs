using Fineage.LoadTest.Metrics;
using Fineage.LoadTest.Reporting;

namespace Fineage.QaBots.Reporting;

public static class QaPerfGateEvaluator
{
    public const string Issue1576Url = "https://github.com/FioraSolutions/Fineage-Backend/issues/1576";

    public static QaPerfSummary Evaluate(
        string gateScenarioName,
        int soakDurationSeconds,
        IReadOnlyList<PrometheusSample> samples,
        string? peakMetricsText,
        int disconnectCount,
        bool requireGates)
    {
        var aggregate = PrometheusAggregate.FromSamples(samples, peakMetricsText);
        double cmdP99 = samples.Count == 0
            ? 0
            : samples.Max(s => s.CommandToMailboxesP99Ms);

        var runReport = new RunReport
        {
            ScenarioName = gateScenarioName,
            Target = "fineage",
            DurationSeconds = soakDurationSeconds,
            StartedAt = samples.FirstOrDefault()?.ScrapedAt ?? DateTimeOffset.UtcNow,
            FinishedAt = samples.LastOrDefault()?.ScrapedAt ?? DateTimeOffset.UtcNow,
            Server = aggregate,
            CommandToMailboxesP99Ms = cmdP99,
            TickTrueMaxMs = aggregate.TickMaxMs,
            BotsDisconnected = disconnectCount
        };

        var verdicts = PerformanceGates.Evaluate(runReport);
        bool gatesPassed = verdicts.All(v => v.Passed);
        if (!requireGates)
            gatesPassed = true;

        bool mayBe1576 = !gatesPassed && Issue1576Symptoms(verdicts, aggregate.TickP99Ms, cmdP99, aggregate.TickMaxMs);
        return new QaPerfSummary
        {
            GateScenarioName = gateScenarioName,
            SoakDurationSeconds = soakDurationSeconds,
            MetricsSamples = samples.Count,
            TickP50Ms = aggregate.TickP50Ms,
            TickP95Ms = aggregate.TickP95Ms,
            TickP99Ms = aggregate.TickP99Ms,
            TickMaxMs = aggregate.TickMaxMs,
            CommandToMailboxesP99Ms = cmdP99,
            PeakZoneOnline = aggregate.ZoneOnlineMax,
            DisconnectCount = disconnectCount,
            GatesPassed = gatesPassed,
            GateVerdicts = verdicts,
            PerfFailureMayBeIssue1576 = mayBe1576,
            Issue1576Note = mayBe1576
                ? "Perf gates failed with tick/command latency symptoms described in #1576 (flush_dirty_inventory / steady tick p99); see docs/qa/phase-2c-evidence.md"
                : null
        };
    }

    static bool Issue1576Symptoms(IReadOnlyList<GateVerdict> verdicts, double tickP99, double cmdP99, double tickMax)
    {
        foreach (var v in verdicts)
        {
            if (v.Passed)
                continue;
            if (v.Gate.Contains("tick p99", StringComparison.OrdinalIgnoreCase) ||
                v.Gate.Contains("command→mailboxes", StringComparison.OrdinalIgnoreCase) ||
                v.Gate.Contains("tick max", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return tickP99 > PerformanceGates.TickP99GateMs ||
               cmdP99 > 150 ||
               tickMax > PerformanceGates.ReleaseSoakTickMaxMs;
    }
}