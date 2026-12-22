namespace Fineage.Security.Behavior;

public readonly record struct BehavioralRiskScore(
    int ScoreVersion,
    int Total,
    double Confidence,
    IReadOnlyList<BehavioralRiskEvidence> Evidence);