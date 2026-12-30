using System.Text.Json;
using Fineage.QaBots.Reporting;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests;

/// <summary>
/// Documents the qa-report shape when skill verification fails (no server required).
/// </summary>
public sealed class SkillVerificationProofTests
{
    [Fact]
    public void Skill_with_no_effect_surfaces_in_failed_qa_report()
    {
        var result = new QaActionResult.Timeout(
            "skill 3 had 0 verified effects in 10 casts; last=no MP/effect observation after cast");
        var report = new QaReport
        {
            Scenario = "proof-skill-no-effect",
            Seed = 1565,
            RunId = "proof",
            Commit = "test",
            StartedAt = DateTimeOffset.UtcNow,
            EndedAt = DateTimeOffset.UtcNow,
            BotAccounts = ["qabotproof00000"],
            Passed = false,
            FailureSummary = $"step skill_rotation timeout: {((QaActionResult.Timeout)result).Detail}",
            InvariantSummary = new QaInvariantSummary(5, 1),
            SchemaVersion = 2
        };
        string json = JsonSerializer.Serialize(report);
        Assert.Contains("0 verified effects", json, StringComparison.Ordinal);
        Assert.False(report.Passed);
    }

    [Fact]
    public void Skill_with_wrong_reuse_gate_surfaces_in_failed_qa_report()
    {
        var report = new QaReport
        {
            Scenario = "proof-skill-reuse",
            Seed = 1565,
            RunId = "proof",
            Commit = "test",
            StartedAt = DateTimeOffset.UtcNow,
            EndedAt = DateTimeOffset.UtcNow,
            BotAccounts = ["qabotproof00000"],
            Passed = false,
            FailureSummary = "step skill_rotation refused reuse_gate: second cast before reuse was not refused",
            InvariantSummary = new QaInvariantSummary(5, 1),
            SchemaVersion = 2
        };
        string json = JsonSerializer.Serialize(report);
        Assert.Contains("reuse_gate", json, StringComparison.Ordinal);
        Assert.False(report.Passed);
    }
}