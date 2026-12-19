namespace Fineage.Protocol.Security;

/// <summary>
/// Stable reason codes for high-impact command validation (#1193). Metrics and security logs use
/// <see cref="CommandValidationReasonExtensions.MetricTag"/>; wire replies use the mapped snake_case code.
/// </summary>
public enum CommandValidationReason
{
    InvalidState,
    Ownership,
    Range,
    Cooldown,
    Resource,
    Target,
    RateLimit,
}