using System.Security.Cryptography;
using System.Text;

namespace Fineage.Game.Admin;

public static class AdminHttpBearerAuth
{
    public const string AdminTokenVariable = "FINEAGE_ADMIN_HTTP_TOKEN";

    public static string? ReadConfiguredToken() =>
        Normalize(ReadEnvironmentToken());

    public static bool TryValidate(string? authorizationHeader, string? configuredToken, out string failure)
    {
        failure = "";
        if (string.IsNullOrWhiteSpace(configuredToken))
        {
            failure = "admin_http_disabled";
            return false;
        }

        if (string.IsNullOrWhiteSpace(authorizationHeader)
            || !authorizationHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            failure = "missing_bearer";
            return false;
        }

        string provided = authorizationHeader["Bearer ".Length..].Trim();
        string? normalized = Normalize(provided);
        if (normalized == null)
        {
            failure = "invalid_bearer";
            return false;
        }

        byte[] expected = Encoding.UTF8.GetBytes(configuredToken);
        byte[] actual = Encoding.UTF8.GetBytes(normalized);
        if (expected.Length != actual.Length
            || !CryptographicOperations.FixedTimeEquals(expected, actual))
        {
            failure = "invalid_bearer";
            return false;
        }

        return true;
    }

    static string? ReadEnvironmentToken()
    {
        string? raw = Environment.GetEnvironmentVariable(AdminTokenVariable);
        return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
    }

    static string? Normalize(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return null;
        token = token.Trim();
        return token.Length < 16 ? null : token;
    }
}