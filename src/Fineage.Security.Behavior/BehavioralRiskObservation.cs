namespace Fineage.Security.Behavior;

public readonly record struct BehavioralRiskObservation(
    int CharacterObjectId,
    int ScoreVersion,
    int FeatureVersion,
    int EventSchemaVersion,
    long ObservedUnixMilliseconds,
    int Score,
    double Confidence,
    IReadOnlyList<BehavioralRiskEvidence> Evidence,
    BehavioralFeatureSnapshot Features)
{
    public string EvidenceDigest()
    {
        if (Evidence.Count == 0)
            return "none";
        return string.Join("; ", Evidence.Select(e => e.ToString()));
    }
}