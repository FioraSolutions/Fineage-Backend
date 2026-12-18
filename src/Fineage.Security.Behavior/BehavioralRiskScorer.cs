namespace Fineage.Security.Behavior;

/// <summary>Explainable rule-based baseline scorer. Observe-only: no enforcement hooks.</summary>
public static class BehavioralRiskScorer
{
    public const int ScoreVersion = 1;
    public const int MinimumActionSamples = 15;
    public const int ElevatedScoreThreshold = 45;
    public const int ReportCooldownMilliseconds = 5 * 60_000;

    public static BehavioralRiskScore Score(in BehavioralFeatureSnapshot features)
    {
        var evidence = new List<BehavioralRiskEvidence>(4);
        if (features.ActionCount < MinimumActionSamples)
            return new BehavioralRiskScore(ScoreVersion, 0, 0, evidence);

        bool longGrindOnly = features.ActivityContext == "long_session_grind"
            && features.IntervalCoefficientOfVariation > 0.2;

        if (!longGrindOnly
            && features.IntervalCoefficientOfVariation < 0.08
            && features.MeanIntervalMilliseconds is >= 400 and <= 5_000)
        {
            evidence.Add(new BehavioralRiskEvidence(
                "macro_action_interval",
                $"cv={features.IntervalCoefficientOfVariation:F3} meanMs={features.MeanIntervalMilliseconds:F0} n={features.ActionCount}",
                35,
                0.72));
        }

        if (features.RouteLoopRepeats >= 4 && features.DistinctPathCells <= 10)
        {
            evidence.Add(new BehavioralRiskEvidence(
                "route_loop",
                $"loopRepeats={features.RouteLoopRepeats} distinctCells={features.DistinctPathCells}",
                45,
                0.78));
        }

        int total = Math.Min(100, evidence.Sum(e => e.Points));
        double confidence = evidence.Count == 0 ? 0 : evidence.Max(e => e.Confidence);
        if (evidence.Count >= 2)
            confidence = Math.Min(0.95, confidence + 0.1);

        return new BehavioralRiskScore(ScoreVersion, total, confidence, evidence);
    }
}