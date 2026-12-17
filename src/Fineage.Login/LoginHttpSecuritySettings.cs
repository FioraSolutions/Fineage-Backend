using System.Net;

namespace Fineage.Login;

/// <summary>
/// Kestrel landing HTTP security: allowed browser origins, TLS termination and/or trusted reverse proxies.
/// Production values come from environment only; tests construct instances explicitly.
/// </summary>
public sealed class LoginHttpSecuritySettings
{
    public const string AllowedOriginsVariable = "FINEAGE_HTTP_ALLOWED_ORIGINS";
    public const string TrustedProxiesVariable = "FINEAGE_HTTP_TRUSTED_PROXIES";
    public const string TlsCertificatePathVariable = "FINEAGE_HTTP_TLS_CERTIFICATE_PATH";
    public const string TlsCertificateKeyPathVariable = "FINEAGE_HTTP_TLS_CERTIFICATE_KEY_PATH";

    public LoginHttpSecuritySettings(
        IReadOnlyList<string> allowedOrigins,
        IReadOnlyList<IPNetwork> trustedProxyNetworks,
        string? tlsCertificatePath,
        string? tlsCertificateKeyPath)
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

        if (tlsCertificatePath != null)
        {
            if (!File.Exists(tlsCertificatePath))
                throw new FileNotFoundException($"login_http_tls_certificate_missing: path={tlsCertificatePath}");
            if (!File.Exists(tlsCertificateKeyPath!))
                throw new FileNotFoundException($"login_http_tls_certificate_key_missing: path={tlsCertificateKeyPath}");
        }

        var origins = new string[allowedOrigins.Count];
        for (int i = 0; i < allowedOrigins.Count; i++)
        {
            string origin = allowedOrigins[i];
            if (string.IsNullOrWhiteSpace(origin))
                throw new ArgumentException("login_http_allowed_origin_blank", nameof(allowedOrigins));
            origins[i] = origin.Trim();
        }

        AllowedOrigins = origins;
        TrustedProxyNetworks = trustedProxyNetworks;
        TlsCertificatePath = tlsCertificatePath;
        TlsCertificateKeyPath = tlsCertificateKeyPath;
    }

    public IReadOnlyList<string> AllowedOrigins { get; }
    public IReadOnlyList<IPNetwork> TrustedProxyNetworks { get; }
    public string? TlsCertificatePath { get; }
    public string? TlsCertificateKeyPath { get; }

    public bool TerminatesTls => TlsCertificatePath != null;

    /// <summary>Adds the bound public origin (scheme + host + port) after Kestrel listens.</summary>
    public LoginHttpSecuritySettings WithBoundPublicOrigin(Uri boundBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(boundBaseUrl);
        string authority = boundBaseUrl.GetLeftPart(UriPartial.Authority);
        foreach (string existing in AllowedOrigins)
        {
            if (existing.Equals(authority, StringComparison.Ordinal))
                return this;
        }

        var merged = new string[AllowedOrigins.Count + 1];
        for (int i = 0; i < AllowedOrigins.Count; i++)
            merged[i] = AllowedOrigins[i];
        merged[^1] = authority;
        return new LoginHttpSecuritySettings(merged, TrustedProxyNetworks, TlsCertificatePath, TlsCertificateKeyPath);
    }

    public bool IsOriginAllowed(string? originHeader)
    {
        if (string.IsNullOrWhiteSpace(originHeader))
            return false;
        string origin = originHeader.Trim();
        foreach (string allowed in AllowedOrigins)
        {
            if (origin.Equals(allowed, StringComparison.Ordinal))
                return true;
        }

        return false;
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

        return new LoginHttpSecuritySettings(parts, networks, cert, key);
    }

    /// <summary>
    /// Direct HTTP on loopback without honoring X-Forwarded-*: trusted-proxy CIDRs are configured but do
    /// not cover loopback, so the immediate peer is never treated as a reverse proxy.
    /// </summary>
    public static LoginHttpSecuritySettings DirectLoopbackHttp(IReadOnlyList<string> allowedOrigins) =>
        new(allowedOrigins, [IPNetwork.Parse("192.0.2.1/32")], null, null);

    /// <summary>Treats connections from loopback as reverse proxies so X-Forwarded-For is honored in tests.</summary>
    public static LoginHttpSecuritySettings LoopbackTrustsForwardedHeaders(IReadOnlyList<string> allowedOrigins)
    {
        IPNetwork v4 = IPNetwork.Parse("127.0.0.0/8");
        IPNetwork v6 = IPNetwork.Parse("::1/128");
        return new LoginHttpSecuritySettings(allowedOrigins, [v4, v6], null, null);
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