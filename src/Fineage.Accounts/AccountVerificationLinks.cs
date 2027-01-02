using Fineage.Game.Punishment;
using Fineage.Game.Verification;

namespace Fineage.Accounts;

/// <summary>Finds accounts that share telegram or salted phone identity for cascade moderation.</summary>
public static class AccountVerificationLinks
{
    public static IReadOnlyList<string> FromCandidates(
        string seedAccount,
        AccountVerificationSnapshot seedVerification,
        IReadOnlyList<(string Account, AccountVerificationSnapshot Verification)> candidates)
    {
        string seed = AccountLoginNames.Require(seedAccount);
        long? telegram = seedVerification.TelegramUserId;
        byte[]? phone = seedVerification.PhoneHash;
        if (telegram == null && (phone == null || phone.Length == 0))
            return [seed];

        var matches = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { seed };
        foreach ((string account, AccountVerificationSnapshot verification) in candidates)
        {
            if (matches.Contains(account))
                continue;
            if (telegram != null && verification.TelegramUserId == telegram)
                matches.Add(account);
            else if (phone != null
                     && phone.Length > 0
                     && verification.PhoneHash is { } otherHash
                     && otherHash.Length == phone.Length
                     && CryptographicEquals(phone, otherHash))
                matches.Add(account);
        }

        return matches.OrderBy(static a => a, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    static bool CryptographicEquals(byte[] left, byte[] right) =>
        System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(left, right);
}