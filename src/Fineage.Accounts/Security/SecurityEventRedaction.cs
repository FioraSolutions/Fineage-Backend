namespace Fineage.Accounts.Security;

/// <summary>Field names and values that must never appear on security log lines.</summary>
public static class SecurityEventRedaction
{
    public static bool IsSecretFieldName(string key)
    {
        if (string.IsNullOrEmpty(key))
            return false;
        return key.Equals("password", StringComparison.OrdinalIgnoreCase)
            || key.Equals("token", StringComparison.OrdinalIgnoreCase)
            || key.Equals("secret", StringComparison.OrdinalIgnoreCase)
            || key.Equals("sessionkey", StringComparison.OrdinalIgnoreCase)
            || key.Equals("session_key", StringComparison.OrdinalIgnoreCase)
            || key.Equals("handoff", StringComparison.OrdinalIgnoreCase)
            || key.Equals("handoff_token", StringComparison.OrdinalIgnoreCase)
            || key.Equals("authorization", StringComparison.OrdinalIgnoreCase)
            || key.Equals("cookie", StringComparison.OrdinalIgnoreCase)
            || key.Equals("credentials", StringComparison.OrdinalIgnoreCase)
            || key.Equals("auth_token", StringComparison.OrdinalIgnoreCase)
            || key.Equals("request_body", StringComparison.OrdinalIgnoreCase)
            || key.Equals("body", StringComparison.OrdinalIgnoreCase)
            || key.Equals("payload", StringComparison.OrdinalIgnoreCase);
    }
}