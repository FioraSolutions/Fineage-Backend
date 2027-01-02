using System.Text.RegularExpressions;
using Fineage.Accounts;

namespace Fineage.Login;

/// <summary>
/// Play-landing account rules shared with the Worker at fineage.world (legacy fineage.evpoint.by during DNS cutover).
/// Username: a letter, then letters, digits, or underscore, 3–24 characters, stored lowercase.
/// Email is optional on register. When present it is stored lowercase, at most 254 characters.
/// A missing or blank address is omitted (null), not replaced with a placeholder.
/// Register password: <see cref="PasswordPolicy.RegisterMinLength"/>–<see cref="PasswordPolicy.RegisterMaxLength"/> characters via <see cref="PasswordPolicy"/>.
/// </summary>
public static partial class LandingAuth
{
    public const string Mode = "live";

    [GeneratedRegex("^[a-z][a-z0-9_]{2,23}$", RegexOptions.CultureInvariant)]
    private static partial Regex UsernamePattern();

    [GeneratedRegex("^[^\\s@]+@[^\\s@]+\\.[^\\s@]+$", RegexOptions.CultureInvariant)]
    private static partial Regex EmailPattern();

    public static string? ValidateUsername(string? raw, out string canonical)
    {
        canonical = "";
        if (raw == null)
            return "invalid_username";
        string trimmed = raw.Trim().ToLowerInvariant();
        if (!UsernamePattern().IsMatch(trimmed))
            return "invalid_username";
        canonical = trimmed;
        return null;
    }

    /// <summary>
    /// Checks an email address. Null, empty, and whitespace are omitted:
    /// <paramref name="canonical"/> is empty and the result is success.
    /// A non-blank value must match the address pattern and is returned lowercase.
    /// </summary>
    public static string? ValidateEmail(string? raw, out string canonical)
    {
        canonical = "";
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        string trimmed = raw.Trim().ToLowerInvariant();
        if (trimmed.Length > 254 || !EmailPattern().IsMatch(trimmed))
            return "invalid_email";
        canonical = trimmed;
        return null;
    }

    public static string? RegisterPasswordError(string? password, string username, string email) =>
        PasswordPolicy.ValidateNewPassword(password, username, email);

    /// <summary>Login accepts legacy shorter TCP passwords. Empty and over-long values are rejected before KDF.</summary>
    public static string? LoginPasswordError(string? password) => PasswordPolicy.ValidateLoginPassword(password);

    public static string? LoginIdError(string? raw, out string canonical)
    {
        canonical = "";
        if (string.IsNullOrWhiteSpace(raw))
            return "invalid_username";
        string trimmed = raw.Trim().ToLowerInvariant();
        if (trimmed.Contains('@'))
            return ValidateEmail(trimmed, out canonical);
        return ValidateUsername(trimmed, out canonical);
    }

}
