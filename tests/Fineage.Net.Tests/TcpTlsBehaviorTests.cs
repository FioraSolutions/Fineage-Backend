using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Testing;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class TcpTlsBehaviorTests
{
    [Fact]
    public void LoadFromConfiguredPaths_throws_with_full_path_when_certificate_file_is_missing()
    {
        string missing = Path.Combine(Path.GetTempPath(), $"fineage-missing-cert-{Guid.NewGuid():N}.crt");
        string key = Path.Combine(Path.GetTempPath(), $"fineage-missing-key-{Guid.NewGuid():N}.key");
        File.WriteAllText(key, "not used");
        try
        {
            Environment.SetEnvironmentVariable(NetTcpTlsSettings.CertPathVariable, missing);
            Environment.SetEnvironmentVariable(NetTcpTlsSettings.KeyPathVariable, key);
            var ex = Assert.Throws<FileNotFoundException>(() => TcpServerTlsCredentials.LoadFromConfiguredPaths());
            Assert.Contains(missing, ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(key);
            NetTcpTlsTestBootstrap.EnsureConfigured();
        }
    }

    [Fact]
    public async Task Plaintext_client_gets_no_HelloAck_and_is_disconnected()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var server = NetTcpTestServer.Create("plaintext-reject");
        var host = Task.Run(
            () => server.RunAsync("127.0.0.1", 0, async (_, _) => await Task.Delay(Timeout.Infinite), cts.Token),
            cts.Token);

        int port = 0;
        for (int i = 0; i < 100 && port == 0; i++)
        {
            await Task.Delay(20, cts.Token);
            port = server.BoundPort;
        }

        Assert.True(port > 0);

        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port, cts.Token);
        var plain = client.GetStream();
        await NetFraming.WriteAsync(plain, new PacketEnvelope
        {
            Opcode = NetOpcode.Hello,
            RequestSequence = 1,
            Payload = NetCodec.EncodeHello(new HelloMsg { ClientName = "plain" })
        }, cts.Token);

        using var readDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        PacketEnvelope? reply = null;
        try
        {
            reply = await NetFraming.ReadAsync(plain, readDeadline.Token);
        }
        catch (OperationCanceledException)
        {
            /* server closed without sending a frame */
        }

        Assert.Null(reply);

        cts.Cancel();
        try { await host; } catch (OperationCanceledException) { /* expected */ }
    }

    [Fact]
    public async Task Client_with_TLS_1_1_only_is_rejected()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var server = NetTcpTestServer.Create("tls11-reject");
        var host = Task.Run(
            () => server.RunAsync("127.0.0.1", 0, async (_, _) => await Task.Delay(Timeout.Infinite), cts.Token),
            cts.Token);

        int port = 0;
        for (int i = 0; i < 100 && port == 0; i++)
        {
            await Task.Delay(20, cts.Token);
            port = server.BoundPort;
        }

        Assert.True(port > 0);

        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port, cts.Token);
        using var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
        await Assert.ThrowsAnyAsync<Exception>(async () =>
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "localhost",
                EnabledSslProtocols = SslProtocols.Tls11,
                RemoteCertificateValidationCallback = (_, _, _, _) => true,
            }, cts.Token));

        cts.Cancel();
        try { await host; } catch (OperationCanceledException) { /* expected */ }
    }

    [Fact]
    public void Spki_pin_is_stable_for_the_test_certificate()
    {
        string pin = ComputeSpkiSha256Pin(NetTcpTlsTestBootstrap.Certificate);
        Assert.Matches("^[A-Za-z0-9+/]{43}=$", pin);
        Assert.Equal(pin, ComputeSpkiSha256Pin(NetTcpTlsTestBootstrap.Certificate));
    }

    internal static string ComputeSpkiSha256Pin(X509Certificate2 certificate)
    {
        byte[] spki = certificate.PublicKey.ExportSubjectPublicKeyInfo();
        byte[] hash = SHA256.HashData(spki);
        return Convert.ToBase64String(hash);
    }
}