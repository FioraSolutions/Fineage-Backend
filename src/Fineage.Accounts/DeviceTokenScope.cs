namespace Fineage.Accounts;

/// <summary>Device remember-me token audience. Game tokens rotate on login; web tokens are validated read-only.</summary>
public enum DeviceTokenScope
{
    Game,
    Web,
}

public static class DeviceTokenScopeRules
{
    public const string GameValue = "game";
    public const string WebValue = "web";

    public static readonly TimeSpan WebTokenLifetime = TimeSpan.FromHours(24);

    public static string ToStorageValue(DeviceTokenScope scope) =>
        scope == DeviceTokenScope.Web ? WebValue : GameValue;

    public static DeviceTokenScope FromStorageValue(string? value) =>
        string.Equals(value, WebValue, StringComparison.Ordinal)
            ? DeviceTokenScope.Web
            : DeviceTokenScope.Game;

    /// <summary>Parses HTTP login <c>scope</c>; unknown values are rejected.</summary>
    public static string? ParseRequestedScope(string? raw, out DeviceTokenScope scope)
    {
        scope = DeviceTokenScope.Game;
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        string trimmed = raw.Trim();
        if (trimmed.Equals(GameValue, StringComparison.OrdinalIgnoreCase))
        {
            scope = DeviceTokenScope.Game;
            return null;
        }

        if (trimmed.Equals(WebValue, StringComparison.OrdinalIgnoreCase))
        {
            scope = DeviceTokenScope.Web;
            return null;
        }

        return "invalid_scope";
    }
}