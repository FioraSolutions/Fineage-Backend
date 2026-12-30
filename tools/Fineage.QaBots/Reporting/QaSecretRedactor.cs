using System.Text.RegularExpressions;

namespace Fineage.QaBots.Reporting;

public static partial class QaSecretRedactor
{
    [GeneratedRegex(@"(password|token|ticket|handoff|bearer)\s*[=:]\s*\S+", RegexOptions.IgnoreCase)]
    private static partial Regex SecretKv();

    [GeneratedRegex(@"\b[0-9a-fA-F]{32,}\b")]
    private static partial Regex LongHex();

    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        string s = SecretKv().Replace(text, "$1=[redacted]");
        return LongHex().Replace(s, "[redacted]");
    }

    public static bool ContainsForbiddenSecret(string text) =>
        text.Contains("FINEAGE_LOGIN_LOADTEST_PASSWORD", StringComparison.OrdinalIgnoreCase);
}