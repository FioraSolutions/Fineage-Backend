namespace Fineage.Game.Punishment;

/// <summary>Shared account-ban check for Login TCP/HTTP and Zone handoff consume (#996, SEC-3).</summary>
public static class AccountLoginBanRules
{
    public static bool IsBanned(PunishmentSnapshot? snapshot, string account, long nowUnixMs, out string message)
    {
        message = "";
        if (snapshot == null || string.IsNullOrWhiteSpace(account))
            return false;
        foreach (var row in snapshot.Rows ?? [])
        {
            if (row.Affect != PunishmentAffect.Account || row.Type != PunishmentType.Ban)
                continue;
            if (!string.Equals(row.Key, account.Trim(), StringComparison.Ordinal))
                continue;
            if (row.ExpirationUnixMs > 0 && nowUnixMs > row.ExpirationUnixMs)
                continue;
            message = AccountBanGate.BanMessage(row);
            return true;
        }

        return false;
    }
}