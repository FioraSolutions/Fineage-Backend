namespace Fineage.Game.Verification;

public sealed record AccountVerificationSnapshot(
    long? TelegramUserId,
    byte[]? PhoneHash,
    DateTimeOffset? VerifiedAt,
    bool ReverifyRequired)
{
    public static AccountVerificationSnapshot Unverified { get; } = new(null, null, null, false);

    public bool IsEffectivelyVerified =>
        VerifiedAt != null && !ReverifyRequired;
}