namespace Fineage.Security.Gameplay;

/// <summary>Versioned gameplay security evidence handed off asynchronously from the simulation thread (#1192).</summary>
public readonly struct GameplaySecurityEvent
{
    public GameplaySecurityEvent(
        long unixMilliseconds,
        int characterObjectId,
        string? account,
        GameplaySecurityEventKind kind,
        string reasonCode,
        string detail,
        string? command = null)
    {
        if (unixMilliseconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(unixMilliseconds));
        if (characterObjectId <= 0)
            throw new ArgumentOutOfRangeException(nameof(characterObjectId));
        if (string.IsNullOrWhiteSpace(reasonCode))
            throw new ArgumentException("Reason code is required.", nameof(reasonCode));
        if (string.IsNullOrWhiteSpace(detail))
            throw new ArgumentException("Detail is required.", nameof(detail));

        UnixMilliseconds = unixMilliseconds;
        CharacterObjectId = characterObjectId;
        Account = string.IsNullOrWhiteSpace(account) ? null : account.Trim();
        Kind = kind;
        ReasonCode = reasonCode.Trim();
        Detail = detail.Trim();
        Command = string.IsNullOrWhiteSpace(command) ? null : command.Trim();
    }

    public long UnixMilliseconds { get; }
    public int CharacterObjectId { get; }
    public string? Account { get; }
    public GameplaySecurityEventKind Kind { get; }
    public string ReasonCode { get; }
    public string Detail { get; }
    public string? Command { get; }
}