namespace Fineage.Game.Punishment;

/// <summary>Login account identifiers on the wire and in <c>world_state</c> punishment keys (#996, SEC-3).</summary>
public static class AccountLoginNames
{
    public static string Require(string account)
    {
        if (string.IsNullOrWhiteSpace(account))
            throw new ArgumentException("account login name is required.", nameof(account));
        return account.Trim();
    }

    public static bool Equals(string left, string right) =>
        string.Equals(Require(left), Require(right), StringComparison.OrdinalIgnoreCase);
}