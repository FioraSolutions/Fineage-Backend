namespace Fineage.Protocol.Security;

/// <summary>
/// Reusable outcome for server-side command validation before world or economy mutation (#1193).
/// </summary>
public readonly struct CommandValidationResult : IEquatable<CommandValidationResult>
{
    public static CommandValidationResult Ok { get; } = default;

    CommandValidationResult(CommandValidationReason reason, string wireCode, string detail)
    {
        Reason = reason;
        WireCode = wireCode;
        Message = detail;
    }

    public bool IsOk => WireCode == null;

    public CommandValidationReason Reason { get; }

    /// <summary>Client / ingress error token (existing protocol codes, e.g. <c>bad_request</c>, <see cref="InventoryProtocol.NotOwned"/>).</summary>
    public string? WireCode { get; }

    /// <summary>Operator-facing detail without secrets or full payloads.</summary>
    public string? Message { get; }

    public static CommandValidationResult Fail(
        CommandValidationReason reason,
        string wireCode,
        string detail)
    {
        ArgumentException.ThrowIfNullOrEmpty(wireCode);
        ArgumentException.ThrowIfNullOrEmpty(detail);
        return new CommandValidationResult(reason, wireCode, detail);
    }

    /// <summary>Returns the wire code for ingress, or null when validation succeeded.</summary>
    public string? ToIngressError() => WireCode;

    public bool Equals(CommandValidationResult other) =>
        Reason == other.Reason && WireCode == other.WireCode && Message == other.Message;

    public override bool Equals(object? obj) => obj is CommandValidationResult other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Reason, WireCode, Message);
}

public static class CommandValidationReasonExtensions
{
    public static string MetricTag(this CommandValidationReason reason) => reason switch
    {
        CommandValidationReason.InvalidState => "invalid_state",
        CommandValidationReason.Ownership => "ownership",
        CommandValidationReason.Range => "range",
        CommandValidationReason.Cooldown => "cooldown",
        CommandValidationReason.Resource => "resource",
        CommandValidationReason.Target => "target",
        CommandValidationReason.RateLimit => "rate_limit",
        _ => "validation",
    };
}