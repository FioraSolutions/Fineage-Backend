using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Fineage.Net.Host;

namespace Fineage.Testing;

/// <summary>
/// Installs loopback TLS PEM files and env vars so tests use the same <see cref="TcpServerTlsCredentials.LoadFromConfiguredPaths"/> path as production.
/// </summary>
public static class NetTcpTlsTestBootstrap
{
    static readonly object Gate = new();
    static string? _certPath;
    static string? _keyPath;
    static X509Certificate2? _certificate;
    static TcpServerTlsCredentials? _sharedCredentials;

    public static X509Certificate2 Certificate =>
        _certificate ?? throw new InvalidOperationException("Call EnsureConfigured() before reading the test certificate.");

    public static TcpServerTlsCredentials SharedServerCredentials
    {
        get
        {
            EnsureConfigured();
            return _sharedCredentials!;
        }
    }

    public static void EnsureConfigured()
    {
        if (_sharedCredentials != null)
            return;
        lock (Gate)
        {
            if (_sharedCredentials != null)
                return;
            string root = Path.Combine(Path.GetTempPath(), $"fineage-net-tls-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            _certPath = Path.Combine(root, "net-server.crt");
            _keyPath = Path.Combine(root, "net-server.key");
            if (!File.Exists(_certPath) || !File.Exists(_keyPath))
                WriteSelfSignedPem(_certPath, _keyPath);

            Environment.SetEnvironmentVariable(NetTcpTlsSettings.CertPathVariable, _certPath);
            Environment.SetEnvironmentVariable(NetTcpTlsSettings.KeyPathVariable, _keyPath);
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(NetTcpTlsSettings.HandshakeDeadlineVariable)))
                Environment.SetEnvironmentVariable(NetTcpTlsSettings.HandshakeDeadlineVariable, "5000");

            _sharedCredentials = TcpServerTlsCredentials.LoadFromConfiguredPaths();
            _certificate = _sharedCredentials.Certificate;
            string primaryPin = NetTlsSpki.ComputeSha256Pin(_certificate);
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(NetTcpTlsSettings.SpiPinsVariable)))
                Environment.SetEnvironmentVariable(NetTcpTlsSettings.SpiPinsVariable, primaryPin);
        }
    }

    static void WriteSelfSignedPem(string certificatePath, string privateKeyPath)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=Fineage Net TLS Test",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        using X509Certificate2 cert = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddYears(10));
        File.WriteAllText(certificatePath, cert.ExportCertificatePem());
        RSA privateKey = cert.GetRSAPrivateKey() ?? throw new InvalidOperationException("test certificate has no RSA private key");
        File.WriteAllText(privateKeyPath, privateKey.ExportPkcs8PrivateKeyPem());
    }
}