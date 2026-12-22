using System.Net.Sockets;
using Fineage.Testing;
using Fineage.Accounts;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Zone.Net;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Read-loop guards the Net zone listener inherited from the retired V2 transport: a client that stops
/// talking and a client that floods both lose the connection instead of holding a slot forever.
/// </summary>
[Collection(nameof(NetLoopbackWireCollection))]
[Trait("Category", "Integration")]
public sealed class NetZoneGuardTests
{
    [Fact]
    public async Task Flooding_past_the_per_second_cap_is_rejected_with_rate_limit()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var link = await ZoneLink.OpenAsync(maxMessagesPerSecond: 3, idleSeconds: 1800);

        await link.HelloAsync(timeout.Token);

        // Hello already used one slot in the three-per-second window. Invalid zone-auth attempts stay
        // on the wire as ordinary replies until the listener returns rate_limit.
        PacketEnvelope? last = null;
        var badAuth = NetCodec.EncodeZoneAuth(new ZoneAuthMsg { Account = "nobody", Token = "bad" });
        for (int i = 0; i < 8; i++)
        {
            if (!await link.SendAsync(NetOpcode.ZoneAuth, badAuth, timeout.Token))
                break;
            last = await link.ReadAsync(timeout.Token);
            if (last is { Opcode: NetOpcode.Reject } reject &&
                NetCodec.DecodeReject(reject.Payload).Code == "rate_limit")
                break;
        }

        Assert.NotNull(last);
        Assert.Equal(NetOpcode.Reject, last!.Opcode);
        Assert.Equal("rate_limit", NetCodec.DecodeReject(last.Payload).Code);

        // The listener closes the session after the rejection rather than serving more frames.
        Assert.Null(await link.ReadAsync(timeout.Token, allowEndOfStream: true));
    }

    [Fact]
    public async Task Silent_client_is_disconnected_after_the_idle_timeout()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var link = await ZoneLink.OpenAsync(maxMessagesPerSecond: 120, idleSeconds: 1);

        await link.HelloAsync(timeout.Token);
        await link.AuthAsync(timeout.Token);

        // No further frames after transport auth: idle watchdog cancels the read loop and the socket closes. A shorter
        // read deadline than the test budget keeps a hung watchdog from reading as a clean EOF.
        using var readDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Assert.Null(await link.ReadAsync(readDeadline.Token, allowEndOfStream: true));
    }

    /// <summary>Loopback Net zone link whose guards are tuned per test instead of read from the environment.</summary>
    sealed class ZoneLink : IAsyncDisposable
    {
        readonly CancellationTokenSource _cts;
        readonly TcpClient _client;
        readonly Stream _stream;
        readonly Task _serve;
        readonly MemoryAccountStore _store;
        readonly ZoneWorld _world;
        uint _sequence;

        ZoneLink(CancellationTokenSource cts, TcpClient client, Stream stream, Task serve, MemoryAccountStore store, ZoneWorld world)
        {
            _cts = cts;
            _client = client;
            _stream = stream;
            _serve = serve;
            _store = store;
            _world = world;
        }

        public static async Task<ZoneLink> OpenAsync(int maxMessagesPerSecond, int idleSeconds)
        {
            var cts = new CancellationTokenSource();
            var store = MemoryAccountStore.InMemory();
            var handoff = new ZoneTicketStore(store, ZoneIdentity.Resolve());
            var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            accounts: store,
            ledgerJournal: new MemoryLedgerJournal()
, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
            world.StartSimulation(cts.Token);
            var zone = new NetZoneServer(
                handoff,
                world,
                TimeProvider.System,
                new AuthThrottlePolicy(AuthThrottleSettings.Standard, TimeProvider.System),
                store,
                maxMessagesPerSecond: maxMessagesPerSecond,
                idleTimeout: TimeSpan.FromSeconds(idleSeconds));
            var server = NetTcpTestServer.Create("zone-guard");

            var serve = Task.Run(
                () => server.RunAsync(
                    "127.0.0.1",
                    0,
                    zone.HandleAsync,
                    cts.Token,
                    maxConnections: 4,
                    inboxCapacity: 64,
                    outboundCapacity: NetConnection.DefaultOutboundCapacity),
                cts.Token);
            int port = 0;
            for (int i = 0; i < 200 && port == 0; i++)
            {
                await Task.Delay(10, cts.Token);
                port = server.BoundPort;
            }

            Assert.True(port > 0, "zone net server did not bind");

            var client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", port, cts.Token);
            var ssl = await NetTcpTestServer.ConnectTlsAsync(client, cts.Token);
            return new ZoneLink(cts, client, ssl, serve, store, world);
        }

        public async Task HelloAsync(CancellationToken ct)
        {
            await SendAsync(NetOpcode.Hello, NetCodec.EncodeHello(new HelloMsg { ClientName = "guard" }), ct);
            PacketEnvelope ack = Assert.IsType<PacketEnvelope>(await ReadAsync(ct));
            Assert.Equal(NetOpcode.HelloAck, ack.Opcode);
        }

        public async Task AuthAsync(CancellationToken ct)
        {
            const string account = "guardzone";
            Assert.Equal(AddAccountStatus.Created, _store.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(
                CreateCharacterStatus.Ok,
                _store.TryAddCharacter(
                    account,
                    "Guard",
                    HumanClasses.Fighter,
                    HumanClasses.RaceHuman,
                    HumanClasses.SexMale,
                    out var created));
            string token = ZoneTickets.IssueToken();
            _store.IssueZoneTicket(created!, token, DateTimeOffset.UtcNow, ZoneIdentity.Resolve());
            await SendAsync(
                NetOpcode.ZoneAuth,
                NetCodec.EncodeZoneAuth(new ZoneAuthMsg { Account = account, Token = token }),
                ct);

            PacketEnvelope result = Assert.IsType<PacketEnvelope>(await ReadAsync(ct));
            Assert.Equal(NetOpcode.ZoneAuthResult, result.Opcode);
            Assert.True(NetCodec.DecodeZoneAuthResult(result.Payload).Ok);
        }

        /// <summary>False once the listener has closed the socket, so a flooding loop can stop cleanly.</summary>
        public async Task<bool> SendAsync(ushort opcode, byte[] payload, CancellationToken ct)
        {
            try
            {
                await NetFraming.WriteAsync(_stream, new PacketEnvelope
                {
                    Opcode = opcode,
                    RequestSequence = unchecked(++_sequence),
                    Payload = payload
                }, ct);
                return true;
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                return false;
            }
        }

        public async Task<PacketEnvelope?> ReadAsync(CancellationToken ct, bool allowEndOfStream = false)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
            try
            {
                return await NetFraming.ReadAsync(_stream, linked.Token);
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested && !_cts.IsCancellationRequested)
            {
                // The per-read deadline expired: report it instead of treating it as a clean EOF,
                // so a hung guard cannot masquerade as the disconnect the test is looking for.
                throw new TimeoutException("no frame within the read deadline");
            }
            catch (Exception ex) when (allowEndOfStream && ex is IOException or OperationCanceledException)
            {
                return null;
            }
        }

        public async ValueTask DisposeAsync()
        {
            try { await _cts.CancelAsync(); } catch { /* ignore */ }
            try { await _serve.WaitAsync(TimeSpan.FromSeconds(2)); } catch { /* ignore */ }
            try { _client.Dispose(); } catch { /* ignore */ }
            _cts.Dispose();
            await Task.Run(() => _world.ShutdownGracefully()).ConfigureAwait(false);
        }
    }
}
