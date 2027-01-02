namespace Fineage.Game.Verification;

public sealed record AccountVerificationSnapshot(
    long? TelegramUserId,
    byte[]? PhoneHash,
    DateTimeOffset? VerifiedAt,
    bool ReverifyRequired,
    bool EconomyFrozen = false)
{
    public static AccountVerificationSnapshot Unverified { get; } = new(null, null, null, false, false);

    public bool IsEffectivelyVerified =>
        VerifiedAt != null && !ReverifyRequired;
}