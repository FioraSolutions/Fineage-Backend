namespace Fineage.QaBots.Director;

public static class QaDirectorHttpUrlPolicy
{
    static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "openrouter.ai",
        "api.openrouter.ai",
        "api.openai.com",
        "api.deepseek.com",
        "127.0.0.1",
        "localhost",
    };

    public static Uri ParseAndValidate(string urlText)
    {
        if (!Uri.TryCreate(urlText.Trim(), UriKind.Absolute, out Uri? uri))
            throw new InvalidOperationException($"invalid director provider URL '{urlText}'.");

        if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)
            && !QaDirectorHttpDefaults.IsLoopback(uri))
        {
            throw new InvalidOperationException("director provider URL must use https.");
        }

        if (!AllowedHosts.Contains(uri.Host))
            throw new InvalidOperationException($"director provider host '{uri.Host}' is not allowlisted.");

        return uri;
    }
}