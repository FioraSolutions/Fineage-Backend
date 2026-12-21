using Fineage.Accounts.Security;

namespace Fineage.Security.Gameplay;

/// <summary>Production sink: structured security events only; no enforcement side effects.</summary>
public sealed class GameplaySecurityEventLogObserver : IGameplaySecurityObserver
{
    public static GameplaySecurityEventLogObserver Instance { get; } = new();

    GameplaySecurityEventLogObserver()
    {
    }

    public void OnGameplaySecurityEvent(in GameplaySecurityEvent securityEvent)
    {
        SecurityEvent securityLogEvent = securityEvent.Kind switch
        {
            GameplaySecurityEventKind.CommandRejected => SecurityEvent.GameplayCommandRejected(
                securityEvent.CharacterObjectId,
                securityEvent.Account,
                securityEvent.Command ?? "unknown",
                securityEvent.ReasonCode,
                securityEvent.Detail),
            GameplaySecurityEventKind.MovementAnomaly => SecurityEvent.MovementAnomaly(
                securityEvent.CharacterObjectId,
                securityEvent.Account,
                securityEvent.ReasonCode,
                securityEvent.Detail),
            GameplaySecurityEventKind.CombatAnomaly => SecurityEvent.CombatAnomaly(
                securityEvent.CharacterObjectId,
                securityEvent.Account,
                securityEvent.ReasonCode,
                securityEvent.Detail),
            _ => throw new InvalidOperationException($"Unknown gameplay security kind {securityEvent.Kind}."),
        };
        SecurityEventLog.Write(securityLogEvent);
    }
}