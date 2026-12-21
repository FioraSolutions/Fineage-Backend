using System.Net;

namespace Fineage.Accounts.Security;

/// <summary>One structured security event. Secret field names are rejected at construction time.</summary>
public sealed class SecurityEvent
{
    SecurityEvent(
        string kind,
        string surface,
        string? account,
        int? characterId,
        string? reason,
        EndPoint? clientEndPoint,
        string? detail)
    {
        if (string.IsNullOrWhiteSpace(kind))
            throw new ArgumentException("Security event kind is required.", nameof(kind));
        if (string.IsNullOrWhiteSpace(surface))
            throw new ArgumentException("Security event surface is required.", nameof(surface));

        Kind = kind;
        Surface = surface;
        Account = NormalizeAccount(account);
        CharacterId = characterId is > 0 ? characterId : null;
        Reason = NormalizeOptional(reason);
        ClientEndPoint = clientEndPoint;
        Detail = NormalizeOptional(detail);
    }

    public string Kind { get; }
    public string Surface { get; }
    public string? Account { get; }
    public int? CharacterId { get; }
    public string? Reason { get; }
    public EndPoint? ClientEndPoint { get; }
    public string? Detail { get; }

    public static SecurityEvent AuthSuccess(string surface, EndPoint? client, string account) =>
        new(SecurityEventKinds.AuthSuccess, surface, account, null, null, client, null);

    public static SecurityEvent AuthFailure(string surface, EndPoint? client, string? account, string reason) =>
        new(SecurityEventKinds.AuthFailure, surface, account, null, reason, client, null);

    public static SecurityEvent AuthRefused(string surface, EndPoint? client, string? account, string reason) =>
        new(SecurityEventKinds.AuthRefused, surface, account, null, reason, client, null);

    public static SecurityEvent HandoffIssued(string surface, EndPoint? client, string account, int characterId) =>
        new(SecurityEventKinds.HandoffIssued, surface, account, characterId, null, client, null);

    public static SecurityEvent HandoffConsumed(string surface, EndPoint? client, string account, int characterId) =>
        new(SecurityEventKinds.HandoffConsumed, surface, account, characterId, null, client, null);

    public static SecurityEvent HandoffRejected(string surface, EndPoint? client, string? account, string reason) =>
        new(SecurityEventKinds.HandoffRejected, surface, account, null, reason, client, null);

    public static SecurityEvent ConnectionAdmissionRejected(string surface, EndPoint client, string reason) =>
        new(SecurityEventKinds.ConnectionAdmissionRejected, surface, null, null, reason, client, null);

    public static SecurityEvent PreAuthRejected(string surface, EndPoint? client, string reason) =>
        new(SecurityEventKinds.PreAuthRejected, surface, null, null, reason, client, null);

    public static SecurityEvent MessageRateLimited(string surface, EndPoint? client, string? account) =>
        new(SecurityEventKinds.MessageRateLimited, surface, account, null, "rate_limit", client, null);

    public static SecurityEvent ProtocolRejected(string surface, EndPoint? client, string? account, string reason) =>
        new(SecurityEventKinds.ProtocolRejected, surface, account, null, reason, client, null);

    public static SecurityEvent AdminAction(
        string surface,
        string account,
        int actorObjectId,
        string action,
        string target,
        string outcome) =>
        new(
            SecurityEventKinds.AdminAction,
            surface,
            account,
            actorObjectId,
            outcome,
            clientEndPoint: null,
            detail: $"action={action} target={target}");

    public static SecurityEvent SessionLeaseRefused(string surface, string account, int characterId, string zoneId) =>
        new(
            SecurityEventKinds.SessionLeaseRefused,
            surface,
            account,
            characterId,
            "session_lease_refused",
            clientEndPoint: null,
            detail: $"zone={zoneId}");

    public static SecurityEvent IngressRateLimited(string surface, EndPoint? client, string limiterKey, string reason) =>
        new(SecurityEventKinds.IngressRateLimited, surface, null, null, reason, client, $"limiter={limiterKey}");

    public static SecurityEvent GameplayCommandRejected(
        int characterId,
        string? account,
        string command,
        string reasonCode,
        string detail)
    {
        if (characterId <= 0)
            throw new ArgumentOutOfRangeException(nameof(characterId));
        if (string.IsNullOrWhiteSpace(command))
            throw new ArgumentException("Command is required.", nameof(command));
        if (string.IsNullOrWhiteSpace(reasonCode))
            throw new ArgumentException("Reason code is required.", nameof(reasonCode));
        if (string.IsNullOrWhiteSpace(detail))
            throw new ArgumentException("Detail is required.", nameof(detail));

        return new(
            SecurityEventKinds.GameplayCommandRejected,
            SecurityEventSurfaces.ZoneGameplay,
            account,
            characterId,
            reason: reasonCode.Trim(),
            clientEndPoint: null,
            detail: $"command={command.Trim()} {detail.Trim()}");
    }

    public static SecurityEvent MovementAnomaly(
        int characterId,
        string? account,
        string reasonCode,
        string detail)
    {
        if (characterId <= 0)
            throw new ArgumentOutOfRangeException(nameof(characterId));
        if (string.IsNullOrWhiteSpace(reasonCode))
            throw new ArgumentException("Reason code is required.", nameof(reasonCode));
        if (string.IsNullOrWhiteSpace(detail))
            throw new ArgumentException("Detail is required.", nameof(detail));

        return new(
            SecurityEventKinds.MovementAnomaly,
            SecurityEventSurfaces.ZoneGameplay,
            account,
            characterId,
            reason: reasonCode.Trim(),
            clientEndPoint: null,
            detail: detail.Trim());
    }

    public static SecurityEvent CombatAnomaly(
        int characterId,
        string? account,
        string reasonCode,
        string detail)
    {
        if (characterId <= 0)
            throw new ArgumentOutOfRangeException(nameof(characterId));
        if (string.IsNullOrWhiteSpace(reasonCode))
            throw new ArgumentException("Reason code is required.", nameof(reasonCode));
        if (string.IsNullOrWhiteSpace(detail))
            throw new ArgumentException("Detail is required.", nameof(detail));

        return new(
            SecurityEventKinds.CombatAnomaly,
            SecurityEventSurfaces.ZoneGameplay,
            account,
            characterId,
            reason: reasonCode.Trim(),
            clientEndPoint: null,
            detail: detail.Trim());
    }

    public static SecurityEvent BehavioralRiskObserved(
        int characterId,
        int scoreVersion,
        int featureVersion,
        int eventSchemaVersion,
        int score,
        double confidence,
        string activityContext,
        string evidence)
    {
        if (characterId <= 0)
            throw new ArgumentOutOfRangeException(nameof(characterId));
        if (string.IsNullOrWhiteSpace(activityContext))
            throw new ArgumentException("Activity context is required.", nameof(activityContext));
        if (string.IsNullOrWhiteSpace(evidence))
            throw new ArgumentException("Evidence summary is required.", nameof(evidence));

        return new(
            SecurityEventKinds.BehavioralRiskObserved,
            SecurityEventSurfaces.ZoneGameplay,
            account: null,
            characterId,
            reason: $"score={score} confidence={confidence:F2} context={activityContext.Trim()}",
            clientEndPoint: null,
            detail: $"scoreVersion={scoreVersion} featureVersion={featureVersion} eventSchema={eventSchemaVersion} evidence={evidence.Trim()}");
    }

    public (string Key, object? Value)[] ToLogFields(SecurityClientIpHasher ipHasher)
    {
        ArgumentNullException.ThrowIfNull(ipHasher);
        var fields = new List<(string Key, object? Value)>(8)
        {
            ("surface", Surface),
        };

        if (Account != null)
            fields.Add(("account", Account));
        if (CharacterId != null)
            fields.Add(("characterId", CharacterId.Value));
        if (Reason != null)
            fields.Add(("reason", Reason));
        if (Detail != null)
            fields.Add(("detail", Detail));

        if (ClientEndPoint != null)
            fields.Add(("clientIpHash", ipHasher.HashEndPoint(ClientEndPoint)));

        return fields.ToArray();
    }

    static string? NormalizeAccount(string? account)
    {
        if (string.IsNullOrWhiteSpace(account))
            return null;
        return account.Trim();
    }

    static string? NormalizeOptional(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        return text.Trim();
    }
}