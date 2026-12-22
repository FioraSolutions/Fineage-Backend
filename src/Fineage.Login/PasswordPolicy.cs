namespace Fineage.Login;

/// <summary>
/// Single password policy for TCP and HTTP: new registrations must meet strength rules;
/// login accepts legacy shorter passwords so existing accounts keep working until rehash-on-login.
/// </summary>
public static class PasswordPolicy
{
    public const int RegisterMinLength = 12;
    public const int RegisterMaxLength = 128;
    public const int LoginMaxLength = 128;

    static readonly HashSet<string> BlockedPasswords = new(StringComparer.Ordinal)
    {
        "password",
        "password1",
        "password12",
        "password123",
        "password1234",
        "123456",
        "1234567",
        "12345678",
        "123456789",
        "1234567890",
        "qwerty",
        "qwerty123",
        "qwertyuiop",
        "abc123",
        "111111",
        "000000",
        "iloveyou",
        "admin",
        "admin123",
        "letmein",
        "welcome",
        "monkey",
        "dragon",
        "master",
        "sunshine",
        "princess",
        "football",
        "shadow",
        "baseball",
        "mustang",
        "access",
        "trustno1",
    };

    /// <summary>Validation for register / password change. Returns an error code or null when accepted.</summary>
    public static string? ValidateNewPassword(string? password, string? username = null, string? email = null)
    {
        if (password == null || password.Length < RegisterMinLength || password.Length > RegisterMaxLength)
            return "invalid_password";
        if (password != password.Trim())
            return "invalid_password";
        if (HasControlOrWhitespace(password))
            return "invalid_password";

        string lower = password.ToLowerInvariant();
        if (BlockedPasswords.Contains(lower))
            return "password_too_common";
        if (!string.IsNullOrEmpty(username) && lower == username.Trim().ToLowerInvariant())
            return "password_matches_username";
        if (!string.IsNullOrEmpty(email) && lower == email.Trim().ToLowerInvariant())
            return "password_matches_username";
        return null;
    }

    /// <summary>Login wire bounds only: empty and over-long passwords fail before KDF.</summary>
    public static string? ValidateLoginPassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length > LoginMaxLength)
            return "invalid_password";
        return null;
    }

    static bool HasControlOrWhitespace(string password)
    {
        foreach (char ch in password)
        {
            if (char.IsWhiteSpace(ch) || ch < ' ' || ch == '\u007f')
                return true;
        }

        return false;
    }
}