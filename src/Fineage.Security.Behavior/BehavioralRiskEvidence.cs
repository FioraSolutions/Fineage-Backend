namespace Fineage.Security.Behavior;

public readonly record struct BehavioralRiskEvidence(
    string RuleId,
    string Summary,
    int Points,
    double Confidence)
{
    public override string ToString() => $"{RuleId}:{Points}(conf={Confidence:F2}) {Summary}";
}