namespace Fineage.Game.Punishment;

/// <summary>Login account identifiers on the wire and in <c>world_state</c> punishment keys (#996, SEC-3).</summary>
public static class AccountLoginNames
{
    /// <summary>Untrusted wire account (ZoneAuth). Whitespace-only is rejected without throwing.</summary>
    public static bool TryNormalizeWire(string? account, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(account))
        {
            normalized = "";
            return false;
        }

        normalized = account.Trim();
        return true;
    }

    public static string Require(string account)
    {
        if (!TryNormalizeWire(account, out string normalized))
            throw new ArgumentException("account login name is required.", nameof(account));
        return normalized;
    }

    public static bool Equals(string left, string right) =>
        string.Equals(Require(left), Require(right), StringComparison.OrdinalIgnoreCase);

    public static bool EqualsNormalized(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}