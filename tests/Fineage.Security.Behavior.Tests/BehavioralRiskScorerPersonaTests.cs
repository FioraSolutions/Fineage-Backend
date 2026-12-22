using Fineage.Security.Behavior;
using Xunit;

namespace Fineage.Security.Behavior.Tests;

public sealed class BehavioralRiskScorerPersonaTests
{
    const long EndMs = 20_000_000;

    [Fact]
    public void Macro_like_persona_elevates_score_with_evidence()
    {
        var events = BehavioralSyntheticTraces.MacroLikeBot(EndMs - 60_000);
        var features = BehavioralFeatureExtractor.ExtractFromEvents(events, EndMs, EndMs - 60_000);
        BehavioralRiskScore score = BehavioralRiskScorer.Score(in features);
        Assert.True(score.Total >= BehavioralRiskScorer.ElevatedScoreThreshold);
        Assert.Contains(score.Evidence, e => e.RuleId == "macro_action_interval");
    }

    [Fact]
    public void Route_loop_persona_elevates_score()
    {
        var events = BehavioralSyntheticTraces.RouteLoopBot(EndMs - 120_000);
        var features = BehavioralFeatureExtractor.ExtractFromEvents(events, EndMs, EndMs - 120_000);
        BehavioralRiskScore score = BehavioralRiskScorer.Score(in features);
        Assert.True(score.Total >= BehavioralRiskScorer.ElevatedScoreThreshold);
        Assert.Contains(score.Evidence, e => e.RuleId == "route_loop");
    }

    [Fact]
    public void Casual_persona_stays_below_elevated_threshold()
    {
        var events = BehavioralSyntheticTraces.CasualPlayer(EndMs - 90_000);
        var features = BehavioralFeatureExtractor.ExtractFromEvents(events, EndMs, EndMs - 90_000);
        BehavioralRiskScore score = BehavioralRiskScorer.Score(in features);
        Assert.True(score.Total < BehavioralRiskScorer.ElevatedScoreThreshold);
    }

    [Fact]
    public void Hardcore_grinder_long_session_alone_does_not_macro_flag()
    {
        var events = BehavioralSyntheticTraces.HardcoreGrinder(EndMs);
        long sessionStart = events[0].UnixMilliseconds;
        var features = BehavioralFeatureExtractor.ExtractFromEvents(events, EndMs, sessionStart);
        Assert.Equal("long_session_grind", features.ActivityContext);
        BehavioralRiskScore score = BehavioralRiskScorer.Score(in features);
        Assert.DoesNotContain(score.Evidence, e => e.RuleId == "macro_action_interval");
    }
}