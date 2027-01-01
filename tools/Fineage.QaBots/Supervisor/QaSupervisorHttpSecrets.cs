using Fineage.QaBots.Reporting;

namespace Fineage.QaBots.Supervisor;

public static class QaSupervisorHttpSecrets
{
    public const int MaxLogMessageChars = 200;

    public static string SanitizeForLog(string? message, string bearerToken, Uri? endpoint)
    {
        if (string.IsNullOrEmpty(message))
            return "";

        string s = message;
        if (!string.IsNullOrEmpty(bearerToken))
            s = s.Replace(bearerToken, "[redacted]", StringComparison.Ordinal);

        if (endpoint is not null)
        {
            string absolute = endpoint.AbsoluteUri;
            s = s.Replace(absolute, "[supervisor-endpoint]", StringComparison.OrdinalIgnoreCase);
            string authority = endpoint.Authority;
            s = s.Replace(authority, "[supervisor-host]", StringComparison.OrdinalIgnoreCase);
        }

        s = QaSecretRedactor.Redact(s);
        return CompactForLog(s);
    }

    public static string CompactForLog(string s)
    {
        if (string.IsNullOrEmpty(s))
            return "";

        s = s.Replace('\r', ' ').Replace('\n', ' ');
        if (s.Length <= MaxLogMessageChars)
            return s;

        return s[..MaxLogMessageChars];
    }

    public static string DescribeEndpoint(Uri endpoint) =>
        QaSupervisorHttpUrlPolicy.IsLocalhost(endpoint) ? "loopback supervisor endpoint" : "remote supervisor endpoint";
}