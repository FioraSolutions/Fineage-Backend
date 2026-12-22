namespace Fineage.Accounts.Security;

/// <summary>Stable security event names (SEC-11 / architecture §3.7).</summary>
public static class SecurityEventKinds
{
    public const string AuthSuccess = "auth_success";
    public const string AuthFailure = "auth_failure";
    public const string AuthRefused = "auth_refused";
    public const string HandoffIssued = "handoff_issued";
    public const string HandoffConsumed = "handoff_consumed";
    public const string HandoffRejected = "handoff_rejected";
    public const string ConnectionAdmissionRejected = "connection_admission_rejected";
    public const string PreAuthRejected = "pre_auth_rejected";
    public const string MessageRateLimited = "message_rate_limited";
    public const string ProtocolRejected = "protocol_rejected";
    public const string AdminAction = "admin_action";
    public const string SessionLeaseRefused = "session_lease_refused";
    public const string IngressRateLimited = "ingress_rate_limited";
    public const string BehavioralRiskObserved = "behavioral_risk_observed";
    public const string GameplayCommandRejected = "gameplay_command_rejected";
    public const string MovementAnomaly = "movement_anomaly";
    public const string CombatAnomaly = "combat_anomaly";
}