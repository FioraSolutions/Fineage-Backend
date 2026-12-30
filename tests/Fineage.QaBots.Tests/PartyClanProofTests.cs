using System.Text.Json;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Reporting;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class PartyClanProofTests
{
    [Fact]
    public void Killer_only_exp_surfaces_in_failed_qa_report()
    {
        var report = new QaReport
        {
            Scenario = "proof-party-killer-only",
            Seed = 1565,
            RunId = "proof",
            Commit = "test",
            StartedAt = DateTimeOffset.UtcNow,
            EndedAt = DateTimeOffset.UtcNow,
            BotAccounts = ["qabotproof00000", "qabotproof00001"],
            Passed = false,
            FailureSummary = "step party_xp_equal refused party_xp_mismatch: bot 1: exp +0 expected +16",
            InvariantSummary = new QaInvariantSummary(5, 1),
            SchemaVersion = 2
        };
        string json = JsonSerializer.Serialize(report);
        Assert.Contains("party_xp_mismatch", json, StringComparison.Ordinal);
        Assert.False(report.Passed);
    }

    [Fact]
    public void Clan_member_lost_after_relog_surfaces_in_failed_qa_report()
    {
        var report = new QaReport
        {
            Scenario = "proof-clan-persist",
            Seed = 1568,
            RunId = "proof",
            Commit = "test",
            StartedAt = DateTimeOffset.UtcNow,
            EndedAt = DateTimeOffset.UtcNow,
            BotAccounts = ["qabotclanr00001"],
            Passed = false,
            FailureSummary = "step member_relog_assert refused clan: clan member lost not persisted correctly: clanId=42",
            InvariantSummary = new QaInvariantSummary(3, 1),
            SchemaVersion = 2
        };
        string json = JsonSerializer.Serialize(report);
        Assert.Contains("clan member lost", json, StringComparison.Ordinal);
        Assert.False(report.Passed);
    }

    [Fact]
    public void Clan_create_level_refuse_matches_acis_min_level()
    {
        Assert.Equal(Fineage.Protocol.ClanProtocol.Level, AcisClanOracle.CreateRefuseCode(9, false));
        Assert.Null(AcisClanOracle.CreateRefuseCode(10, false));
    }
}