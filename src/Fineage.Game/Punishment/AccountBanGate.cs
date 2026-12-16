namespace Fineage.Game.Punishment;

/// <summary>
/// Login's account-ban check. The bans are the zone's punishment state in the shared database (#996): login reads the
/// saved <see cref="PunishmentSnapshot"/> on each check, so a ban the zone committed applies to the next login on any
/// host. Before, login read <c>punishments.json</c> beside the zone and, when that file was absent (another host, a
/// different state directory), logged "bans are not enforced" and let everyone in.
/// </summary>
public sealed class AccountBanGate
{
    readonly Func<PunishmentSnapshot> _load;

    /// <param name="load">
    /// The saved punishments from the shared store. A missing or unreadable state throws rather than skipping the check.
    /// </param>
    public AccountBanGate(Func<PunishmentSnapshot> load) =>
        _load = load ?? throw new ArgumentNullException(nameof(load));

    public bool IsAccountLoginBanned(string account, long nowUnixMs, out string message) =>
        AccountLoginBanRules.IsBanned(_load(), account, nowUnixMs, out message);

    public static string BanMessage(PunishmentRow row) =>
      string.IsNullOrWhiteSpace(row.Reason)
        ? (row.ExpirationUnixMs <= 0 ? "This account is permanently banned from login." : "This account is banned from login.")
        : row.Reason;
}
