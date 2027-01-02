using System.Net;
using Fineage.Game;

namespace Fineage.Login;

/// <summary>
/// Kestrel landing HTTP security: allowed browser origins, TLS termination and/or trusted reverse proxies.
/// Production values come from environment only; tests construct instances explicitly.
/// </summary>
public sealed class LoginHttpSecuritySettings
{
    public const string AllowedOriginsVariable = "FINEAGE_HTTP_ALLOWED_ORIGINS";
    public const string TrustedProxiesVariable = "FINEAGE_HTTP_TRUSTED_PROXIES";
    public const string ForwardedForLimitVariable = "FINEAGE_HTTP_FORWARDED_FOR_LIMIT";
    public const string TlsCertificatePathVariable = "FINEAGE_HTTP_TLS_CERTIFICATE_PATH";
    public const string TlsCertificateKeyPathVariable = "FINEAGE_HTTP_TLS_CERTIFICATE_KEY_PATH";

    /// <summary>
    /// Maximum X-Forwarded-For hops honored when <see cref="TrustedProxyNetworks"/> is non-empty.
    /// Must be at least the longest trusted reverse-proxy chain (typical edge + ingress = 2).
    /// </summary>
    public const int ForwardedForLimitBehindProxy = 2;

    public LoginHttpSecuritySettings(
        IReadOnlyList<string> allowedOrigins,
        IReadOnlyList<IPNetwork> trustedProxyNetworks,
        string? tlsCertificatePath,
        string? tlsCertificateKeyPath,
        int forwardedForLimit)
    {
        if (allowedOrigins.Count == 0)
            throw new ArgumentException("login_http_allowed_origins_empty", nameof(allowedOrigins));
        ArgumentNullException.ThrowIfNull(trustedProxyNetworks);

        bool hasTls = tlsCertificatePath != null || tlsCertificateKeyPath != null;
        if (hasTls && (tlsCertificatePath == null || tlsCertificateKeyPath == null))
        {
            throw new ArgumentException(
                $"{TlsCertificatePathVariable} and {TlsCertificateKeyPathVariable} must both be set when terminating TLS on Login HTTP");
        }

        if (tlsCertificatePath == null && trustedProxyNetworks.Count == 0)
        {
            throw new ArgumentException(
                $"Login HTTP requires either TLS ({TlsCertificatePathVariable} + {TlsCertificateKeyPathVariable}) "
                + $"or trusted reverse proxies ({TrustedProxiesVariable})");
        }

        if (trustedProxyNetworks.Count > 0 && forwardedForLimit < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(forwardedForLimit),
                $"login_http_forwarded_for_limit_invalid: value={forwardedForLimit}");
        }

        if (tlsCertificatePath != null)
        {
            if (!File.Exists(tlsCertificatePath))
                throw new FileNotFoundException($"login_http_tls_certificate_missing: path={tlsCertificatePath}");
            if (!File.Exists(tlsCertificateKeyPath!))
                throw new FileNotFoundException($"login_http_tls_certificate_key_missing: path={tlsCertificateKeyPath}");
        }

        var origins = new string[allowedOrigins.Count];
        for (int i = 0; i < allowedOrigins.Count; i++)
            origins[i] = ValidateOriginAuthority(allowedOrigins[i]);

        AllowedOrigins = origins;
        TrustedProxyNetworks = trustedProxyNetworks;
        TlsCertificatePath = tlsCertificatePath;
        TlsCertificateKeyPath = tlsCertificateKeyPath;
        ForwardedForLimit = trustedProxyNetworks.Count > 0 ? forwardedForLimit : 0;
    }

    public IReadOnlyList<string> AllowedOrigins { get; }
    public IReadOnlyList<IPNetwork> TrustedProxyNetworks { get; }
    public string? TlsCertificatePath { get; }
    public string? TlsCertificateKeyPath { get; }
    public int ForwardedForLimit { get; }

    public bool TerminatesTls => TlsCertificatePath != null;

    /// <summary>Adds the bound public origin (scheme + host + port) after Kestrel listens.</summary>
    public LoginHttpSecuritySettings WithBoundPublicOrigin(Uri boundBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(boundBaseUrl);
        string authority = ValidateOriginAuthority(boundBaseUrl.GetLeftPart(UriPartial.Authority));
        foreach (string existing in AllowedOrigins)
        {
            if (existing.Equals(authority, StringComparison.Ordinal))
                return this;
        }

        var merged = new string[AllowedOrigins.Count + 1];
        for (int i = 0; i < AllowedOrigins.Count; i++)
            merged[i] = AllowedOrigins[i];
        merged[^1] = authority;
        return new LoginHttpSecuritySettings(
            merged,
            TrustedProxyNetworks,
            TlsCertificatePath,
            TlsCertificateKeyPath,
            ForwardedForLimit);
    }

    public bool IsOriginAllowed(string? originHeader)
    {
        if (string.IsNullOrWhiteSpace(originHeader))
            return false;
        if (originHeader.Trim().Equals("null", StringComparison.OrdinalIgnoreCase))
            return false;

        string canonical;
        try
        {
            canonical = ValidateOriginAuthority(originHeader.Trim());
        }
        catch (ArgumentException)
        {
            return false;
        }

        foreach (string allowed in AllowedOrigins)
        {
            if (canonical.Equals(allowed, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Listen boot: honor explicit HTTP security env when set; otherwise non-production uses the same loopback defaults
    /// as <c>scripts/run-local-net.sh</c> so integration drills and CI do not start Net-only without <c>/health/ready</c>.
    /// </summary>
    public static LoginHttpSecuritySettings ResolveForListen(int httpPort)
    {
        if (httpPort is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(httpPort));

        string? originsText = Environment.GetEnvironmentVariable(AllowedOriginsVariable);
        if (!string.IsNullOrWhiteSpace(originsText))
            return FromEnvironment();

        if (FineageEnvironment.Resolve() == FineageDeployment.Production)
            return ProductionDefaults();

        return LoopbackTrustsForwardedHeaders(
        [
            $"http://127.0.0.1:{httpPort}",
            $"http://localhost:{httpPort}",
        ]);
    }

    public static LoginHttpSecuritySettings FromEnvironment()
    {
        string? originsText = Environment.GetEnvironmentVariable(AllowedOriginsVariable);
        if (string.IsNullOrWhiteSpace(originsText))
        {
            throw new InvalidOperationException(
                $"{AllowedOriginsVariable} is required; set a comma-separated list of allowed Origin values");
        }

        string[] parts = originsText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            throw new InvalidOperationException(
                $"{AllowedOriginsVariable} is required; set a comma-separated list of allowed Origin values");
        }

        if (FineageEnvironment.Resolve() == FineageDeployment.Production)
            parts = FineagePublicEndpoints.MergeConfiguredAllowedOrigins(parts);

        string? cert = Environment.GetEnvironmentVariable(TlsCertificatePathVariable);
        string? key = Environment.GetEnvironmentVariable(TlsCertificateKeyPathVariable);
        string? proxiesText = Environment.GetEnvironmentVariable(TrustedProxiesVariable);
        IReadOnlyList<IPNetwork> networks = ParseProxyNetworks(proxiesText);

        if (cert == null && key == null && networks.Count == 0)
        {
            throw new InvalidOperationException(
                $"Login HTTP requires either TLS ({TlsCertificatePathVariable} + {TlsCertificateKeyPathVariable}) "
                + $"or trusted reverse proxies ({TrustedProxiesVariable})");
        }

        int forwardLimit = ParseForwardedForLimit(networks.Count);

        return new LoginHttpSecuritySettings(parts, networks, cert, key, forwardLimit);
    }

    /// <summary>
    /// Direct HTTP on loopback without honoring X-Forwarded-*: trusted-proxy CIDRs are configured but do
    /// not cover loopback, so the immediate peer is never treated as a reverse proxy.
    /// </summary>
    internal static LoginHttpSecuritySettings DirectLoopbackHttp(IReadOnlyList<string> allowedOrigins) =>
        new(allowedOrigins, [IPNetwork.Parse("192.0.2.1/32")], null, null, ForwardedForLimitBehindProxy);

    static LoginHttpSecuritySettings ProductionDefaults()
    {
        string[] origins = FineagePublicEndpoints.ProductionAllowedOrigins().ToArray();
        string? proxiesText = Environment.GetEnvironmentVariable(TrustedProxiesVariable);
        IReadOnlyList<IPNetwork> networks = ParseProxyNetworks(proxiesText);
        if (networks.Count == 0)
        {
            throw new InvalidOperationException(
                $"Login HTTP requires either TLS ({TlsCertificatePathVariable} + {TlsCertificateKeyPathVariable}) "
                + $"or trusted reverse proxies ({TrustedProxiesVariable}) when {AllowedOriginsVariable} is unset in production");
        }

        int forwardLimit = ParseForwardedForLimit(networks.Count);
        string? cert = Environment.GetEnvironmentVariable(TlsCertificatePathVariable);
        string? key = Environment.GetEnvironmentVariable(TlsCertificateKeyPathVariable);
        return new LoginHttpSecuritySettings(origins, networks, cert, key, forwardLimit);
    }

    /// <summary>Treats connections from loopback as reverse proxies so X-Forwarded-For is honored in tests.</summary>
    public static LoginHttpSecuritySettings LoopbackTrustsForwardedHeaders(IReadOnlyList<string> allowedOrigins)
    {
        IPNetwork v4 = IPNetwork.Parse("127.0.0.0/8");
        IPNetwork v6 = IPNetwork.Parse("::1/128");
        return new LoginHttpSecuritySettings(
            allowedOrigins,
            [v4, v6],
            null,
            null,
            ForwardedForLimitBehindProxy);
    }

    static int ParseForwardedForLimit(int trustedProxyNetworkCount)
    {
        if (trustedProxyNetworkCount == 0)
            return 0;

        string? text = Environment.GetEnvironmentVariable(ForwardedForLimitVariable);
        if (string.IsNullOrWhiteSpace(text))
        {
            return ForwardedForLimitBehindProxy;
        }

        if (!int.TryParse(text.Trim(), out int limit) || limit < 1)
        {
            throw new InvalidOperationException(
                $"{ForwardedForLimitVariable} must be a positive integer when {TrustedProxiesVariable} is set");
        }

        return limit;
    }

    static string ValidateOriginAuthority(string origin)
    {
        if (string.IsNullOrWhiteSpace(origin))
            throw new ArgumentException("login_http_allowed_origin_blank", nameof(origin));

        string trimmed = origin.Trim();
        if (trimmed.Equals("null", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("login_http_allowed_origin_null_literal", nameof(origin));
        if (trimmed.Contains('*', StringComparison.Ordinal))
            throw new ArgumentException("login_http_allowed_origin_wildcard", nameof(origin));
        if (trimmed.EndsWith('/'))
            throw new ArgumentException("login_http_allowed_origin_trailing_slash", nameof(origin));

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
            throw new ArgumentException($"login_http_allowed_origin_not_absolute: value={trimmed}", nameof(origin));

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            throw new ArgumentException($"login_http_allowed_origin_bad_scheme: value={trimmed}", nameof(origin));

        if (uri.UserInfo.Length > 0)
            throw new ArgumentException($"login_http_allowed_origin_userinfo: value={trimmed}", nameof(origin));

        if (uri.Fragment.Length > 0)
            throw new ArgumentException($"login_http_allowed_origin_fragment: value={trimmed}", nameof(origin));

        if (uri.Query.Length > 0)
            throw new ArgumentException($"login_http_allowed_origin_query: value={trimmed}", nameof(origin));

        string path = uri.AbsolutePath;
        if (path.Length > 0 && path != "/")
            throw new ArgumentException($"login_http_allowed_origin_path: value={trimmed}", nameof(origin));

        string authority = uri.GetLeftPart(UriPartial.Authority);
        if (!authority.Equals(trimmed, StringComparison.Ordinal))
            throw new ArgumentException($"login_http_allowed_origin_not_authority_only: value={trimmed}", nameof(origin));

        return authority;
    }

    static IReadOnlyList<IPNetwork> ParseProxyNetworks(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        string[] parts = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var list = new IPNetwork[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            try
            {
                list[i] = IPNetwork.Parse(parts[i]);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"{TrustedProxiesVariable} entry '{parts[i]}' is not a valid CIDR: {ex.Message}");
            }
        }

        return list;
    }
}