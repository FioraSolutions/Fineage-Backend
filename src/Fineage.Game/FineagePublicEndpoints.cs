namespace Fineage.Game;

/// <summary>
/// Canonical public hostnames and URLs for the live Fineage stack. Production defaults target
/// <c>fineage.world</c>; legacy <c>evpoint.by</c> names stay accepted for CORS and cookies during DNS cutover.
/// Every value can be overridden with an explicit environment variable on the host.
/// </summary>
public static class FineagePublicEndpoints
{
    public const string PrimaryWebsiteHost = "fineage.world";
    public const string PrimaryApiHost = "api.fineage.world";
    public const string PrimaryLoginNetHost = "login.fineage.world";
    public const string PrimaryGameNetHost = "game.fineage.world";
    public const string PrimaryDownloadHost = "dl.fineage.world";

    public const string LegacyWebsiteHost = "fineage.evpoint.by";
    public const string LegacyApiHostAlt = "api-fineage.evpoint.by";
    public const string LegacyApiHost = "api.fineage.evpoint.by";
    public const string LegacyLoginNetHost = "login.fineage.evpoint.by";
    public const string LegacyGameNetHost = "game.fineage.evpoint.by";
    public const string LegacyDownloadHost = "dl.fineage.evpoint.by";

    public const string WebsiteOriginVariable = "FINEAGE_WEBSITE_ORIGIN";
    public const string ApiOriginVariable = "FINEAGE_API_ORIGIN";
    public const string DownloadBaseUrlVariable = "FINEAGE_DOWNLOAD_BASE_URL";
    public const string AccountPageUrlVariable = "FINEAGE_ACCOUNT_PAGE_URL";
    public const string CookieDomainVariable = "FINEAGE_HTTP_COOKIE_DOMAIN";
    public const string CookieDomainLegacyVariable = "FINEAGE_HTTP_COOKIE_DOMAIN_LEGACY";

    const string LocalGameNetHost = "127.0.0.1";
    const string DefaultAccountPagePath = "/account";

    public static string ResolveGameNetAdvertiseHost()
    {
        string? configured = Environment.GetEnvironmentVariable("FINEAGE_ZONE_HOST");
        if (!string.IsNullOrWhiteSpace(configured))
            return configured.Trim();

        return FineageEnvironment.Resolve() == FineageDeployment.Production
            ? PrimaryGameNetHost
            : LocalGameNetHost;
    }

    public static string WebsiteOrigin =>
        ReadHttpsOrigin(WebsiteOriginVariable, PrimaryWebsiteHost);

    public static string ApiOrigin =>
        ReadHttpsOrigin(ApiOriginVariable, PrimaryApiHost);

    public static string DownloadBaseUrl =>
        ReadHttpsOrigin(DownloadBaseUrlVariable, PrimaryDownloadHost);

    public static string AccountPageUrl =>
        ReadAbsoluteUrl(AccountPageUrlVariable, WebsiteOrigin, DefaultAccountPagePath);

    public static string AccountPagePrompt => $"game account page ({AccountPageUrl})";

    public static string PrimaryCookieDomain =>
        ReadCookieDomain(CookieDomainVariable, PrimaryWebsiteHost);

    public static string? LegacyCookieDomain =>
        ReadOptionalCookieDomain(CookieDomainLegacyVariable, LegacyWebsiteHost);

    /// <summary>Allowed browser <c>Origin</c> authorities for production Login HTTP (primary + transition).</summary>
    public static IReadOnlyList<string> ProductionAllowedOrigins() =>
    [
        WebsiteOrigin,
        LegacyWebsiteHttpsOrigin,
    ];

    /// <summary>Merges explicit env origins with transition hosts so old landing URLs keep working.</summary>
    public static string[] MergeConfiguredAllowedOrigins(IEnumerable<string> configured)
    {
        var merged = new List<string>();
        AppendUnique(merged, configured);
        AppendUnique(merged, LegacyTransitionOrigins());
        AppendUnique(merged, [LegacyWebsiteHttpsOrigin]);
        return merged.ToArray();
    }

    static string LegacyWebsiteHttpsOrigin => $"https://{LegacyWebsiteHost}";

    static IEnumerable<string> LegacyTransitionOrigins()
    {
        yield return LegacyWebsiteHttpsOrigin;
        yield return $"https://{LegacyApiHostAlt}";
        yield return $"https://{LegacyApiHost}";
    }

    static string ReadHttpsOrigin(string variable, string host)
    {
        string? text = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(text))
            return $"https://{host}";

        return NormalizeHttpsAuthority(text.Trim());
    }

    static string ReadAbsoluteUrl(string variable, string defaultOrigin, string defaultPath)
    {
        string? text = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(text))
            return CombineOriginAndPath(defaultOrigin, defaultPath);

        string trimmed = text.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? absolute)
            && (absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps))
        {
            return absolute.GetLeftPart(UriPartial.Path).TrimEnd('/');
        }

        return CombineOriginAndPath(defaultOrigin, trimmed);
    }

    static string CombineOriginAndPath(string origin, string path)
    {
        string authority = NormalizeHttpsAuthority(origin);
        if (!path.StartsWith('/'))
            path = "/" + path;
        return authority + path;
    }

    static string NormalizeHttpsAuthority(string value)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return uri.GetLeftPart(UriPartial.Authority);
        }

        if (value.Contains("://", StringComparison.Ordinal))
            throw new InvalidOperationException($"public_endpoint_not_https_authority: value={value}");

        return $"https://{value.TrimStart('/')}";
    }

    static string ReadCookieDomain(string variable, string hostWhenUnset)
    {
        string? text = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(text))
            return CookieDomainForHost(hostWhenUnset);

        return NormalizeCookieDomain(text.Trim());
    }

    static string? ReadOptionalCookieDomain(string variable, string hostWhenUnset)
    {
        string? text = Environment.GetEnvironmentVariable(variable);
        if (text == null)
            return CookieDomainForHost(hostWhenUnset);
        if (string.IsNullOrWhiteSpace(text))
            return null;
        return NormalizeCookieDomain(text.Trim());
    }

    static string CookieDomainForHost(string host)
    {
        string trimmed = host.Trim().TrimStart('.');
        if (trimmed.Equals(PrimaryWebsiteHost, StringComparison.OrdinalIgnoreCase)
            || trimmed.EndsWith($".{PrimaryWebsiteHost}", StringComparison.OrdinalIgnoreCase))
        {
            return $".{PrimaryWebsiteHost}";
        }

        if (trimmed.Equals(LegacyWebsiteHost, StringComparison.OrdinalIgnoreCase)
            || trimmed.EndsWith(".evpoint.by", StringComparison.OrdinalIgnoreCase))
        {
            return ".evpoint.by";
        }

        return $".{trimmed}";
    }

    static string NormalizeCookieDomain(string value) =>
        value.StartsWith('.') ? value : $".{value}";

    static void AppendUnique(List<string> target, IEnumerable<string> values)
    {
        foreach (string value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
                continue;
            string trimmed = value.Trim();
            if (target.Any(existing => existing.Equals(trimmed, StringComparison.Ordinal)))
                continue;
            target.Add(trimmed);
        }
    }
}