using System.Text.Json;
using Fineage.LoadTest.Reporting;
using Fineage.QaBots.Reporting;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class SoakReportSchemaTests
{
    [Fact]
    public void Schema_v3_serializes_perf_and_baseline()
    {
        var report = new QaReport
        {
            Scenario = "soak-50-2c",
            Seed = 1565,
            RunId = "test",
            Commit = "deadbeef",
            StartedAt = DateTimeOffset.UtcNow,
            EndedAt = DateTimeOffset.UtcNow,
            BotAccounts = ["qabot0"],
            Passed = false,
            FailureSummary = "perf gates failed",
            SchemaVersion = 3,
            InvariantSummary = new QaInvariantSummary(7, 0),
            Perf = new QaPerfSummary
            {
                GateScenarioName = "bots-50-town",
                SoakDurationSeconds = 300,
                MetricsSamples = 10,
                TickP99Ms = 210,
                CommandToMailboxesP99Ms = 160,
                GatesPassed = false,
                PerfFailureMayBeIssue1576 = true,
                Issue1576Note = "see phase-2c-evidence",
                GateVerdicts =
                [
                    new GateVerdict
                    {
                        Gate = "command→mailboxes p99 <= 150 ms (bots-50-town)",
                        Limit = 150,
                        Observed = 160,
                        Unit = "ms",
                        Passed = false
                    }
                ]
            },
            ZoneBaseline = new QaZoneBaselineCheck
            {
                PreSoak = new QaZoneWorkloadGauges { ZoneOnline = 0 },
                PostLogout = new QaZoneWorkloadGauges { ZoneOnline = 0 },
                Passed = true
            },
            RunnerHealth = new QaRunnerHealthSummary { Passed = true, MaxSchedulerLagMs = 12 }
        };

        string json = JsonSerializer.Serialize(report);
        Assert.Contains("\"SchemaVersion\":3", json, StringComparison.Ordinal);
        Assert.Contains("PerfFailureMayBeIssue1576", json, StringComparison.Ordinal);
        Assert.Contains("ZoneBaseline", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Perf_evaluator_flags_issue_1576_on_tick_gate_miss()
    {
        var samples = new[]
        {
            new Fineage.LoadTest.Metrics.PrometheusSample
            {
                TickP99 = 250,
                CommandToMailboxesP99Ms = 180,
                ZoneOnline = 50
            }
        };
        var summary = QaPerfGateEvaluator.Evaluate(
            "bots-50-town",
            300,
            samples,
            null,
            disconnectCount: 0,
            requireGates: true);
        Assert.False(summary.GatesPassed);
        Assert.True(summary.PerfFailureMayBeIssue1576);
    }
}