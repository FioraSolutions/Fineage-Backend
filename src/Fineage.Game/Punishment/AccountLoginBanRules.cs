namespace Fineage.Game.Punishment;

/// <summary>Shared account-ban check for Login TCP/HTTP and Zone handoff consume (#996, SEC-3).</summary>
public static class AccountLoginBanRules
{
    public static bool IsBanned(PunishmentSnapshot snapshot, string account, long nowUnixMs, out string message)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        message = "";
        string loginName = AccountLoginNames.Require(account);
        foreach (var row in snapshot.Rows)
        {
            if (row.Affect != PunishmentAffect.Account || row.Type != PunishmentType.Ban)
                continue;
            if (!AccountLoginNames.Equals(row.Key, loginName))
                continue;
            if (row.ExpirationUnixMs > 0 && nowUnixMs > row.ExpirationUnixMs)
                continue;
            message = AccountBanGate.BanMessage(row);
            return true;
        }

        return false;
    }
}