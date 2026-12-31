using Fineage.QaBots.Reporting;

namespace Fineage.QaBots.Supervisor;

public static class QaSupervisorHttpSecrets
{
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

        return QaSecretRedactor.Redact(s);
    }

    public static string DescribeEndpoint(Uri endpoint) =>
        QaSupervisorHttpUrlPolicy.IsLocalhost(endpoint) ? "loopback supervisor endpoint" : "remote supervisor endpoint";
}