using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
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
    public async Task Silent_tcp_client_is_dropped_after_handshake_deadline()
    {
        Environment.SetEnvironmentVariable(NetTcpTlsSettings.HandshakeDeadlineVariable, "250");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var server = new NetTcpServer(NetTcpTlsTestBootstrap.SharedServerCredentials) { Endpoint = "silent-handshake" };
        var host = Task.Run(
            () => server.RunAsync("127.0.0.1", 0, async (_, _) => await Task.Delay(Timeout.Infinite), cts.Token),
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
    public async Task Slow_ClientHello_bytes_are_dropped_after_handshake_deadline()
    {
        var counts = new System.Collections.Concurrent.ConcurrentBag<long>();
        using var listener = new System.Diagnostics.Metrics.MeterListener
        {
            InstrumentPublished = (instrument, meterListener) =>
            {
                if (instrument.Name == "fineage.connections.tls_handshake_failed")
                    meterListener.EnableMeasurementEvents(instrument);
            },
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => counts.Add(value));
        listener.Start();

        Environment.SetEnvironmentVariable(NetTcpTlsSettings.HandshakeDeadlineVariable, "250");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var server = new NetTcpServer(NetTcpTlsTestBootstrap.SharedServerCredentials) { Endpoint = "slow-handshake" };
        var host = Task.Run(
            () => server.RunAsync("127.0.0.1", 0, async (_, _) => await Task.Delay(Timeout.Infinite), cts.Token),
            cts.Token);

        int port = await WaitForPortAsync(server, cts.Token);
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port, cts.Token);
        using var throttled = new BytePacedStream(client.GetStream(), TimeSpan.FromMilliseconds(80));
        using var ssl = new SslStream(throttled, leaveInnerStreamOpen: false);
        Task handshake = ssl.AuthenticateAsClientAsync(new System.Net.Security.SslClientAuthenticationOptions
        {
            TargetHost = "localhost",
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            RemoteCertificateValidationCallback = (_, _, _, _) => true,
        }, cts.Token);

        await Task.Delay(800, cts.Token);
        Assert.True(counts.Sum() >= 1);
        await Assert.ThrowsAnyAsync<Exception>(async () => await handshake);
        cts.Cancel();
        try { await host; } catch (OperationCanceledException) { /* expected */ }
    }

    [Fact]
    public async Task Failed_handshake_records_tls_handshake_failed_telemetry()
    {
        var counts = new System.Collections.Concurrent.ConcurrentBag<long>();
        using var listener = new System.Diagnostics.Metrics.MeterListener
        {
            InstrumentPublished = (instrument, meterListener) =>
            {
                if (instrument.Name == "fineage.connections.tls_handshake_failed")
                    meterListener.EnableMeasurementEvents(instrument);
            },
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => counts.Add(value));
        listener.Start();

        Environment.SetEnvironmentVariable(NetTcpTlsSettings.HandshakeDeadlineVariable, "200");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var server = new NetTcpServer(NetTcpTlsTestBootstrap.SharedServerCredentials) { Endpoint = "tls-metric" };
        _ = Task.Run(
            () => server.RunAsync("127.0.0.1", 0, async (_, _) => await Task.Delay(Timeout.Infinite), cts.Token),
            cts.Token);

        int port = await WaitForPortAsync(server, cts.Token);
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port, cts.Token);
        await Task.Delay(500, cts.Token);

        Assert.True(counts.Sum() >= 1);
        cts.Cancel();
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