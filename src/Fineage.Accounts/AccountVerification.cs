using Fineage.Game.Verification;

namespace Fineage.Accounts;

public sealed record AccountVerificationState(
    long TotalPlaytimeSeconds,
    AccountVerificationSnapshot Verification);