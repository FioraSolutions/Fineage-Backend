using System.Text.RegularExpressions;

namespace Fineage.QaBots.Supervisor;

public static partial class QaSupervisorArtifactGuard
{
    [GeneratedRegex(@"\b(?:password|token|handoff|bearer|session)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SecretWords();

    [GeneratedRegex(@"\b(?:\d{1,3}\.){3}\d{1,3}\b")]
    private static partial Regex Ipv4();

    [GeneratedRegex(@"\bqabot\w*", RegexOptions.IgnoreCase)]
    private static partial Regex AccountPrefix();

    public static void ThrowIfForbiddenContent(string json)
    {
        if (string.IsNullOrEmpty(json))
            return;
        if (json.Contains("FINEAGE_LOGIN_LOADTEST_PASSWORD", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("supervisor artifact contains forbidden env secret reference.");
        if (SecretWords().IsMatch(json))
            throw new InvalidOperationException("supervisor artifact contains forbidden secret keyword.");
        if (Ipv4().IsMatch(json))
            throw new InvalidOperationException("supervisor artifact contains forbidden server address.");
        if (AccountPrefix().IsMatch(json))
            throw new InvalidOperationException("supervisor artifact contains forbidden account name.");
        if (json.Contains("LoginHost", StringComparison.Ordinal))
            throw new InvalidOperationException("supervisor artifact contains forbidden login host field.");
    }
}