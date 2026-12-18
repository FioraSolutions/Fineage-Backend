using Fineage.Accounts.Security;

namespace Fineage.Security.Behavior;

/// <summary>Production sink: structured security events only; no gameplay side effects.</summary>
public sealed class BehavioralSecurityEventRiskObserver : IBehavioralRiskObserver
{
    public static BehavioralSecurityEventRiskObserver Instance { get; } = new();

    BehavioralSecurityEventRiskObserver()
    {
    }

    public void OnRiskObserved(BehavioralRiskObservation observation)
    {
        SecurityEventLog.Write(
            SecurityEvent.BehavioralRiskObserved(
                characterId: observation.CharacterObjectId,
                scoreVersion: observation.ScoreVersion,
                featureVersion: observation.FeatureVersion,
                eventSchemaVersion: observation.EventSchemaVersion,
                score: observation.Score,
                confidence: observation.Confidence,
                activityContext: observation.Features.ActivityContext,
                evidence: observation.EvidenceDigest()));
    }
}