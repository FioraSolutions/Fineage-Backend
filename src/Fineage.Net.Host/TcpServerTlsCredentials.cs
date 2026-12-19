using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace Fineage.Net.Host;

/// <summary>Mandatory TLS material for <see cref="NetTcpServer"/>.</summary>
public sealed class TcpServerTlsCredentials : IDisposable
{
    readonly X509Certificate2 _certificate;
    readonly SslServerAuthenticationOptions _serverOptions;

    TcpServerTlsCredentials(X509Certificate2 certificate, SslServerAuthenticationOptions serverOptions)
    {
        _certificate = certificate;
        _serverOptions = serverOptions;
    }

    internal SslServerAuthenticationOptions ServerOptions => _serverOptions;

    /// <summary>Leaf certificate served to clients (SPKI pinning uses this public key).</summary>
    public X509Certificate2 Certificate => _certificate;

    public static TcpServerTlsCredentials LoadFromConfiguredPaths()
    {
        string certPath = NetTcpTlsSettings.RequireCertificatePath();
        string keyPath = NetTcpTlsSettings.RequirePrivateKeyPath();
        return LoadFromPemFiles(certPath, keyPath);
    }

    public static TcpServerTlsCredentials LoadFromPemFiles(string certificatePath, string privateKeyPath)
    {
        if (string.IsNullOrWhiteSpace(certificatePath))
            throw new ArgumentException("Certificate path is required.", nameof(certificatePath));
        if (string.IsNullOrWhiteSpace(privateKeyPath))
            throw new ArgumentException("Private key path is required.", nameof(privateKeyPath));
        if (!File.Exists(certificatePath))
            throw new FileNotFoundException($"Net TCP TLS certificate file not found at '{certificatePath}'.", certificatePath);
        if (!File.Exists(privateKeyPath))
            throw new FileNotFoundException($"Net TCP TLS private key file not found at '{privateKeyPath}'.", privateKeyPath);

        X509Certificate2 certificate = X509Certificate2.CreateFromPemFile(certificatePath, privateKeyPath);
        var options = new SslServerAuthenticationOptions
        {
            ServerCertificate = certificate,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            ClientCertificateRequired = false,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
        };
        return new TcpServerTlsCredentials(certificate, options);
    }

    public void Dispose() => _certificate.Dispose();
}