namespace Fineage.QaBots.Supervisor;

public static class QaSupervisorHttpUrlPolicy
{
    public static Uri ParseAndValidateEndpoint(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new InvalidOperationException(
                "FINEAGE_QA_SUPERVISOR=http requires FINEAGE_QA_SUPERVISOR_HTTP_ENDPOINT.");

        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out Uri? uri) || uri is null)
            throw new InvalidOperationException("FINEAGE_QA_SUPERVISOR_HTTP_ENDPOINT is not a valid absolute URI.");

        ValidateSchemeAndHost(uri);
        return uri;
    }

    public static void ValidateSchemeAndHost(Uri uri)
    {
        string scheme = uri.Scheme.ToLowerInvariant();
        bool localhost = IsLocalhost(uri);
        if (scheme == "https")
            return;

        if (localhost && scheme == "http")
            return;

        throw new InvalidOperationException(
            "supervisor HTTP endpoint must use https, except http on localhost (127.0.0.1, ::1, localhost).");
    }

    public static bool IsLocalhost(Uri uri)
    {
        string host = uri.Host;
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
               host == "127.0.0.1" ||
               host == "::1";
    }
}