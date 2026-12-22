using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Testing;
using Xunit;

namespace Fineage.Net.Tests;

[CollectionDefinition(nameof(TcpTlsBehaviorCollection), DisableParallelization = true)]
public sealed class TcpTlsBehaviorCollection;

[Collection(nameof(TcpTlsBehaviorCollection))]
public sealed class TcpTlsBehaviorTests
{
    [Fact]
    public void LoadFromConfiguredPaths_throws_with_full_path_when_certificate_file_is_missing()
    {
        string missing = Path.Combine(Path.GetTempPath(), $"fineage-missing-cert-{Guid.NewGuid():N}.crt");
        string key = Path.Combine(Path.GetTempPath(), $"fineage-missing-key-{Guid.NewGuid():N}.key");
        File.WriteAllText(key, "not used");

        string? savedCert = Environment.GetEnvironmentVariable(NetTcpTlsSettings.CertPathVariable);
        string? savedKey = Environment.GetEnvironmentVariable(NetTcpTlsSettings.KeyPathVariable);
        string? savedDeadline = Environment.GetEnvironmentVariable(NetTcpTlsSettings.HandshakeDeadlineVariable);
        string? savedPins = Environment.GetEnvironmentVariable(NetTcpTlsSettings.SpiPinsVariable);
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
            Environment.SetEnvironmentVariable(NetTcpTlsSettings.CertPathVariable, savedCert);
            Environment.SetEnvironmentVariable(NetTcpTlsSettings.KeyPathVariable, savedKey);
            Environment.SetEnvironmentVariable(NetTcpTlsSettings.HandshakeDeadlineVariable, savedDeadline);
            Environment.SetEnvironmentVariable(NetTcpTlsSettings.SpiPinsVariable, savedPins);
            NetTcpTlsTestBootstrap.EnsureConfigured();
        }
    }

    [Fact]
    public async Task Pin_only_plaintext_client_increments_tls_handshake_failed_and_closes()
    {
        const string endpoint = "plaintext-reject";
        using var metrics = new TlsHandshakeFailedMetricListener(endpoint);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var server = NetTcpTestServer.Create(endpoint, TimeSpan.FromMilliseconds(250));
        var host = Task.Run(
            () => server.RunAsync(
                "127.0.0.1",
                0,
                async (_, _) => await Task.Delay(Timeout.Infinite),
                cts.Token,
                maxConnections: 4,
                inboxCapacity: 32,
                outboundCapacity: NetConnection.DefaultOutboundCapacity),
            cts.Token);

        int port = await WaitForPortAsync(server, cts.Token);
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port, cts.Token);
        var plain = client.GetStream();
        await NetFraming.WriteAsync(plain, new PacketEnvelope
        {
            Opcode = NetOpcode.Hello,
            RequestSequence = 1,
            Payload = NetCodec.EncodeHello(new HelloMsg { ClientName = "plain" })
        }, cts.Token);

        await Task.Delay(300, cts.Token);
        Assert.True(metrics.CountForEndpoint() >= 1);
        await AssertTcpClosedAsync(client, cts.Token);

        PacketEnvelope? reply = null;
        using var readDeadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        try
        {
            reply = await NetFraming.ReadAsync(plain, readDeadline.Token);
        }
        catch (OperationCanceledException)
        {
        }

        Assert.Null(reply);
        cts.Cancel();
        try { await host; } catch (OperationCanceledException) { /* expected */ }
    }

    [Fact]
    public async Task Pin_only_TLS_1_1_ClientHello_increments_handshake_failed_metric_for_endpoint()
    {
        const string endpoint = "tls11-reject";
        using var metrics = new TlsHandshakeFailedMetricListener(endpoint);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var server = NetTcpTestServer.Create(endpoint, TimeSpan.FromMilliseconds(2500));
        var host = Task.Run(
            () => server.RunAsync(
                "127.0.0.1",
                0,
                async (_, _) => await Task.Delay(Timeout.Infinite),
                cts.Token,
                maxConnections: 4,
                inboxCapacity: 32,
                outboundCapacity: NetConnection.DefaultOutboundCapacity),
            cts.Token);

        int port = await WaitForPortAsync(server, cts.Token);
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

        for (int i = 0; i < 30 && metrics.CountForEndpoint() < 1; i++)
            await Task.Delay(100, cts.Token);
        Assert.True(metrics.CountForEndpoint() >= 1);
        cts.Cancel();
        try { await host; } catch (OperationCanceledException) { /* expected */ }
    }

    [Fact]
    public void Spki_pin_is_stable_for_the_test_certificate()
    {
        string pin = NetTlsSpki.ComputeSha256Pin(NetTcpTlsTestBootstrap.Certificate);
        Assert.Matches("^[A-Za-z0-9+/]{43}=$", pin);
        Assert.Equal(pin, NetTlsSpki.ComputeSha256Pin(NetTcpTlsTestBootstrap.Certificate));
    }

    [Fact]
    public void RequireHandshakeDeadline_throws_when_env_missing()
    {
        string? saved = Environment.GetEnvironmentVariable(NetTcpTlsSettings.HandshakeDeadlineVariable);
        try
        {
            Environment.SetEnvironmentVariable(NetTcpTlsSettings.HandshakeDeadlineVariable, null);
            var ex = Assert.Throws<InvalidOperationException>(() => NetTcpTlsSettings.RequireHandshakeDeadline());
            Assert.Contains(NetTcpTlsSettings.HandshakeDeadlineVariable, ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(NetTcpTlsSettings.HandshakeDeadlineVariable, saved);
        }
    }

    [Fact]
    public void RequireHandshakeDeadline_throws_when_above_30000_ms()
    {
        string? saved = Environment.GetEnvironmentVariable(NetTcpTlsSettings.HandshakeDeadlineVariable);
        try
        {
            Environment.SetEnvironmentVariable(NetTcpTlsSettings.HandshakeDeadlineVariable, "30001");
            var ex = Assert.Throws<InvalidOperationException>(() => NetTcpTlsSettings.RequireHandshakeDeadline());
            Assert.Contains("30001", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(NetTcpTlsSettings.HandshakeDeadlineVariable, saved);
        }
    }

    [Fact]
    public async Task Pin_only_silent_tcp_client_is_dropped_after_handshake_deadline()
    {
        const string endpoint = "silent-handshake";
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var server = NetTcpTestServer.Create(endpoint, TimeSpan.FromMilliseconds(250));
        var host = Task.Run(
            () => server.RunAsync(
                "127.0.0.1",
                0,
                async (_, _) => await Task.Delay(Timeout.Infinite),
                cts.Token,
                maxConnections: 4,
                inboxCapacity: 32,
                outboundCapacity: NetConnection.DefaultOutboundCapacity),
            cts.Token);

        int port = await WaitForPortAsync(server, cts.Token);
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port, cts.Token);

        await Task.Delay(600, cts.Token);
        await AssertTcpClosedAsync(client, cts.Token);

        cts.Cancel();
        try { await host; } catch (OperationCanceledException) { /* expected */ }
    }

    [Fact]
    public async Task Pin_only_slow_ClientHello_bytes_are_dropped_after_handshake_deadline()
    {
        const string endpoint = "slow-handshake";
        using var metrics = new TlsHandshakeFailedMetricListener(endpoint);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var server = NetTcpTestServer.Create(endpoint, TimeSpan.FromMilliseconds(250));
        var host = Task.Run(
            () => server.RunAsync(
                "127.0.0.1",
                0,
                async (_, _) => await Task.Delay(Timeout.Infinite),
                cts.Token,
                maxConnections: 4,
                inboxCapacity: 32,
                outboundCapacity: NetConnection.DefaultOutboundCapacity),
            cts.Token);

        int port = await WaitForPortAsync(server, cts.Token);
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port, cts.Token);
        using var throttled = new BytePacedStream(client.GetStream(), TimeSpan.FromMilliseconds(80));
        using var ssl = new SslStream(throttled, leaveInnerStreamOpen: false);
        Task handshake = ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "localhost",
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            RemoteCertificateValidationCallback = (_, _, _, _) => true,
        }, cts.Token);

        await Task.Delay(800, cts.Token);
        Assert.True(metrics.CountForEndpoint() >= 1);
        await Assert.ThrowsAnyAsync<Exception>(async () => await handshake);
        cts.Cancel();
        try { await host; } catch (OperationCanceledException) { /* expected */ }
    }

    [Fact]
    public async Task Pin_only_failed_handshake_records_tls_handshake_failed_telemetry_for_endpoint()
    {
        const string endpoint = "tls-metric";
        using var metrics = new TlsHandshakeFailedMetricListener(endpoint);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var server = NetTcpTestServer.Create(endpoint, TimeSpan.FromMilliseconds(200));
        _ = Task.Run(
            () => server.RunAsync(
                "127.0.0.1",
                0,
                async (_, _) => await Task.Delay(Timeout.Infinite),
                cts.Token,
                maxConnections: 4,
                inboxCapacity: 32,
                outboundCapacity: NetConnection.DefaultOutboundCapacity),
            cts.Token);

        int port = await WaitForPortAsync(server, cts.Token);
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port, cts.Token);
        await Task.Delay(500, cts.Token);

        Assert.True(metrics.CountForEndpoint() >= 1);
        cts.Cancel();
    }

    [Fact]
    public async Task Graceful_shutdown_after_handshake_does_not_increment_tls_handshake_failed()
    {
        const string endpoint = "graceful-shutdown";
        using var metrics = new TlsHandshakeFailedMetricListener(endpoint);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = NetTcpTestServer.Create(endpoint);
        var host = Task.Run(
            () => server.RunAsync(
                "127.0.0.1",
                0,
                async (conn, handlerCt) =>
                {
                    connected.SetResult();
                    await Task.Delay(Timeout.Infinite, handlerCt);
                },
                cts.Token,
                maxConnections: 4,
                inboxCapacity: 32,
                outboundCapacity: NetConnection.DefaultOutboundCapacity),
            cts.Token);

        int port = await WaitForPortAsync(server, cts.Token);
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port, cts.Token);
        await using SslStream ssl = await NetTcpTestServer.ConnectTlsAsync(client, cts.Token);
        await connected.Task.WaitAsync(cts.Token);

        cts.Cancel();
        try { await host; } catch (OperationCanceledException) { /* expected */ }

        Assert.Equal(0, metrics.CountForEndpoint());
    }

    [Fact]
    public async Task Client_reset_after_handshake_does_not_increment_tls_handshake_failed()
    {
        const string endpoint = "reset-after-handshake";
        using var metrics = new TlsHandshakeFailedMetricListener(endpoint);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = NetTcpTestServer.Create(endpoint);
        var host = Task.Run(
            () => server.RunAsync(
                "127.0.0.1",
                0,
                async (conn, handlerCt) =>
                {
                    connected.SetResult();
                    await Task.Delay(Timeout.Infinite, handlerCt);
                },
                cts.Token,
                maxConnections: 4,
                inboxCapacity: 32,
                outboundCapacity: NetConnection.DefaultOutboundCapacity),
            cts.Token);

        int port = await WaitForPortAsync(server, cts.Token);
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port, cts.Token);
        await using SslStream ssl = await NetTcpTestServer.ConnectTlsAsync(client, cts.Token);
        await connected.Task.WaitAsync(cts.Token);
        client.Client.Close();
        await Task.Delay(300, cts.Token);

        cts.Cancel();
        try { await host; } catch (OperationCanceledException) { /* expected */ }

        Assert.Equal(0, metrics.CountForEndpoint());
    }

    static async Task AssertTcpClosedAsync(TcpClient client, CancellationToken ct)
    {
        byte[] probe = new byte[1];
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));
        int received = await client.Client.ReceiveAsync(probe, SocketFlags.None, deadline.Token);
        Assert.Equal(0, received);
    }

    sealed class BytePacedStream(Stream inner, TimeSpan delayPerByte) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            byte[] chunk = buffer.ToArray();
            foreach (byte b in chunk)
            {
                await Task.Delay(delayPerByte, cancellationToken);
                await inner.WriteAsync(new[] { b }, cancellationToken);
            }
        }
    }

    static async Task<int> WaitForPortAsync(NetTcpServer server, CancellationToken ct)
    {
        int port = 0;
        for (int i = 0; i < 100 && port == 0; i++)
        {
            await Task.Delay(20, ct);
            port = server.BoundPort;
        }

        Assert.True(port > 0);
        return port;
    }
}