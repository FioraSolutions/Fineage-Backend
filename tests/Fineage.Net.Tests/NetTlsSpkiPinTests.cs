using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Fineage.Net.Host;
using Xunit;
using TlsCert = System.Security.Cryptography.X509Certificates.X509Certificate2;

namespace Fineage.Net.Tests;

public sealed class NetTlsSpkiPinTests
{
    [Fact]
    public async Task Pin_only_client_rejects_server_when_spki_not_in_pin_set()
    {
        using var allowed = CreateSelfSigned("allowed", RSA.Create(2048));
        using var other = CreateSelfSigned("other", RSA.Create(2048));

        var pins = NetTlsSpkiPins.Parse(new[] { NetTlsSpki.ComputeSha256Pin(allowed) });
        int port = StartTlsListener(other);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);

        await Assert.ThrowsAsync<AuthenticationException>(async () =>
            await NetTlsClient.ConnectAsync(client, "other", pins, CancellationToken.None));
    }

    [Fact]
    public async Task Pin_only_client_accepts_reissued_leaf_on_same_public_key()
    {
        using RSA key = RSA.Create(2048);
        using var first = CreateSelfSigned("first", key);
        using var reissue = CreateSelfSigned("reissued", key);

        string pin = NetTlsSpki.ComputeSha256Pin(first);
        Assert.Equal(pin, NetTlsSpki.ComputeSha256Pin(reissue));

        var pins = NetTlsSpkiPins.Parse(new[] { pin });
        int port = StartTlsListener(reissue);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);

        await using SslStream ssl = await NetTlsClient.ConnectAsync(client, "reissued", pins, CancellationToken.None);
        Assert.True(ssl.IsAuthenticated);
    }

    [Fact]
    public async Task Pin_only_backup_spki_pin_accepts_alternate_server_key()
    {
        using var primary = CreateSelfSigned("primary", RSA.Create(2048));
        using var backup = CreateSelfSigned("backup", RSA.Create(2048));

        var pins = NetTlsSpkiPins.Parse(new[]
        {
            NetTlsSpki.ComputeSha256Pin(primary),
            NetTlsSpki.ComputeSha256Pin(backup),
        });

        int port = StartTlsListener(backup);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);

        await using SslStream ssl = await NetTlsClient.ConnectAsync(client, "backup", pins, CancellationToken.None);
        Assert.True(ssl.IsAuthenticated);
    }

    [Fact]
    public async Task Pin_only_client_rejects_ca_chained_leaf_when_spki_not_pinned()
    {
        using RSA caKey = RSA.Create(2048);
        using TlsCert ca = CreateIssuer("pin-test-ca", caKey);
        using RSA leafKey = RSA.Create(2048);
        using TlsCert leaf = CreateChainedLeaf("pin-test-server", leafKey, ca, caKey);

        string wrongPin = NetTlsSpki.ComputeSha256Pin(ca);
        Assert.NotEqual(wrongPin, NetTlsSpki.ComputeSha256Pin(leaf));
        var pins = NetTlsSpkiPins.Parse(new[] { wrongPin });

        int port = StartTlsListener(leaf);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);

        await Assert.ThrowsAsync<AuthenticationException>(async () =>
            await NetTlsClient.ConnectAsync(client, "pin-test-server", pins, CancellationToken.None));
    }

    static int StartTlsListener(TlsCert serverCertificate)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Task.Run(async () =>
        {
            using var accepted = await listener.AcceptTcpClientAsync();
            await using var ssl = new SslStream(accepted.GetStream(), leaveInnerStreamOpen: false);
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCertificate,
            });
            await Task.Delay(Timeout.InfiniteTimeSpan);
        });
        return port;
    }

    static TlsCert CreateSelfSigned(string cn, RSA key)
    {
        var request = new CertificateRequest($"CN={cn}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
    }

    static TlsCert CreateIssuer(string cn, RSA key)
    {
        var request = new CertificateRequest($"CN={cn}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));
    }

    static TlsCert CreateChainedLeaf(string cn, RSA leafKey, TlsCert issuer, RSA issuerPrivateKey)
    {
        var request = new CertificateRequest($"CN={cn}", leafKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.Create(
                issuer,
                DateTimeOffset.UtcNow.AddDays(-1),
                DateTimeOffset.UtcNow.AddYears(1),
                Guid.NewGuid().ToByteArray())
            .CopyWithPrivateKey(leafKey);
    }
}