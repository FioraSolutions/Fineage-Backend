using System.IO;
using System.Net.Sockets;
using System.Threading.Channels;
using Fineage.Testing;
using Fineage.Accounts;
using Fineage.Login;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Zone.Net;
using Fineage.Game.Economy;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Deadline for a loopback Net exchange. These tests talk to a real listener over TCP, so the budget has
/// to cover a busy CI runner scheduling the server and client threads, not just the protocol work, which
/// takes milliseconds locally. <c>dotnet-test-with-postgres</c> runs the whole solution with parallel
/// collections on one shared runner, so a flat <c>20 s</c> per call occasionally lost to scheduling
/// instead of a fault: <c>NetZoneAuthTests.Expired_handoff_is_refused_and_binds_nothing</c> timed out on
/// the 2026-12-02 nightly while passing on the same commit locally. Taking the deadline from one place
/// also means a runner that gets slower again moves the number once, not fourteen times.
/// </summary>
internal static class NetTestDeadline
{
    public static CancellationTokenSource Seconds(int seconds) => new(TimeSpan.FromSeconds(seconds));

    /// <summary>Per-exchange deadline for an auth/handshake/enter-world exchange over loopback.</summary>
    public static CancellationTokenSource Exchange() => Seconds(60);

    /// <summary>Deadline for a burst that a handler publishes on a timer rather than in one reply.</summary>
    public static CancellationTokenSource Burst() => Seconds(90);
}

/// <summary>
/// A loopback Net zone listener on one <see cref="NetZoneServer"/>. Fanout between sessions only happens
/// inside one server (it owns the presence hub), so tests that need two players share the host and open
/// sessions against it.
/// </summary>
internal sealed class NetZoneHost : IAsyncDisposable
{
    readonly CancellationTokenSource _cts;
    readonly Task _serve;
    readonly Task _pump;

    NetZoneHost(CancellationTokenSource cts, Task serve, Task pump, int port, MemoryAccountStore store, IHandoffStore handoff, ZoneWorld world,
        NetPresenceHub presence)
    {
        _cts = cts;
        _serve = serve;
        _pump = pump;
        Port = port;
        Store = store;
        Handoff = handoff;
        World = world;
        Presence = presence;
    }

    public int Port { get; }
    public MemoryAccountStore Store { get; }
    public IHandoffStore Handoff { get; }
    public ZoneWorld World { get; }

    /// <summary>
    /// The server's own presence table, so a test can wait for the leave path to finish instead of guessing with a
    /// timeout. A session is fully detached only when its entity left the world <b>and</b> its entry is gone here.
    /// </summary>
    public NetPresenceHub Presence { get; }

    /// <summary>Presence entry still registered for <paramref name="objectId"/> (0 is never registered).</summary>
    public bool IsRegistered(int objectId) => objectId != 0 && Presence.IsRegistered(objectId);

    /// <summary>
    /// Waits until the whole outbound pipeline is empty for <paramref name="objectId"/>: the fan-out dispatcher has
    /// nothing pending, no stripe holds an undelivered item, and that connection's mailbox has neither queued frames
    /// nor a socket write in flight. This is the fact a quiet window was only guessing at.
    /// </summary>
    public async Task WaitForOutboundDrainedAsync(int objectId, int totalMs, CancellationToken ct)
    {
        if (totalMs <= 0 || objectId == 0)
            return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < totalMs)
        {
            // The session may have detached while we waited; then nothing more is coming for it.
            if (!Presence.IsRegistered(objectId))
                return;
            if (World.IsFanoutDispatcherIdle && Presence.IsOutboundDrained(objectId))
                return;
            await Task.Delay(2, ct).ConfigureAwait(false);
        }
    }

    public static async Task<NetZoneHost> StartAsync(
        ZoneWorld? world = null,
        MemoryAccountStore? store = null,
        IHandoffStore? handoff = null,
        Func<DateTimeOffset>? clock = null,
        int maxMessagesPerSecond = 120,
        int idleSeconds = 1800,
        bool? adminCommands = null)
    {
        store ??= MemoryAccountStore.InMemory();
        world ??= TestZoneWorld.Own(new ZoneWorld(
            LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            accounts: store,
            ledgerJournal: new MemoryLedgerJournal(), adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        handoff ??= ZoneHandoffTestKit.HandoffStore(store, world);
        if (handoff is ZoneTicketStore ticketStore)
            world.SessionOwner = ticketStore.ZoneId;
        var cts = new CancellationTokenSource();
        // Keep a handle on the hub so tests can observe the leave path instead of racing it with a sleep.
        var presence = new NetPresenceHub();
        var lobby = ZoneCharacterLobby.Create(world, store, handoff, TimeProvider.System);
        var zone = new NetZoneServer(
            handoff,
            world,
            TimeProvider.System,
            new AuthThrottlePolicy(AuthThrottleSettings.Standard, TimeProvider.System),
            store,
            lobby,
            clock: clock,
            presence: presence,
            maxMessagesPerSecond: maxMessagesPerSecond,
            idleTimeout: TimeSpan.FromSeconds(idleSeconds),
            adminCommands: adminCommands);
        var server = NetTcpTestServer.Create("zone-session");
        var serve = Task.Run(
            () => server.RunAsync(
                "127.0.0.1",
                0,
                zone.HandleAsync,
                cts.Token,
                maxConnections: 8,
                inboxCapacity: 64,
                outboundCapacity: NetConnection.DefaultOutboundCapacity),
            cts.Token);
        // Production starts the persist workers from StartSimulation; the stand starts the same workers here, so
        // economy batches ride the worker queue and held replies answer from completions, exactly as on the live loop.
        world.StartPersistWorkers();
        // The world's clock is driven by the test, so no simulation loop drains handler commands: pump them.
        var pump = world.PumpCommandsAsync(cts.Token);

        int port = 0;
        for (int i = 0; i < 200 && port == 0; i++)
        {
            await Task.Delay(10, cts.Token);
            port = server.BoundPort;
        }

        Assert.True(port > 0, "zone net server did not bind");
        return new NetZoneHost(cts, serve, pump, port, store, handoff, world, presence);
    }

    public async Task<NetZoneSession> ConnectAsync()
    {
        var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", Port, _cts.Token);
        var ssl = await NetTcpTestServer.ConnectTlsAsync(client, _cts.Token);
        return new NetZoneSession(client, ssl, this);
    }

    /// <summary>Runs <paramref name="body"/> with a single session on a fresh world.</summary>
    public static async Task WithSessionAsync(Func<NetZoneSession, Task> body, int maxMessagesPerSecond = 120, int idleSeconds = 1800)
    {
        await using var host = await StartAsync(maxMessagesPerSecond: maxMessagesPerSecond, idleSeconds: idleSeconds);
        await using var session = await host.ConnectAsync();
        await body(session);
    }

    public async ValueTask DisposeAsync()
    {
        try { await _cts.CancelAsync(); } catch { /* ignore */ }
        try { await _pump.WaitAsync(TimeSpan.FromSeconds(5)); } catch { /* ignore */ }
        try { await _serve.WaitAsync(TimeSpan.FromSeconds(2)); } catch { /* ignore */ }
        _cts.Dispose();

        // The host owns the world's fan-out dispatcher and the presence hub's stripe workers, so it must stop them:
        // a disposed host that left them running kept one dispatcher thread plus one delivery thread per stripe
        // (four by default) alive for the rest of the test run. A dozen loopback classes then had the remaining
        // suite's handshakes competing with the previous tests' idle workers, and `ExpectAsync`/`DrainAsync` began
        // missing their deadlines — the intermittent TaskCanceledException, not a slow assertion.
        //
        // Order matters: the dispatcher drains into the stripes, so it is stopped first; its Dispose waits up to
        // 10 s for that drain, which is why this must not block a thread-pool thread while it runs. Once the
        // stripes are closed too, presence has nothing left to deliver.
        await Task.Run(() => World.ShutdownGracefully()).ConfigureAwait(false);
        try { await Presence.DisposeAsync().ConfigureAwait(false); } catch { /* best effort */ }
    }
}

/// <summary>
/// One Net zone session on a shared <see cref="NetZoneHost"/>. <see cref="EnteredName"/> is the name the
/// last enter burst spawned as self, so a refused re-auth can be told apart from a silent character swap.
/// </summary>
internal sealed class NetZoneSession : IAsyncDisposable
{
    readonly TcpClient _client;
    readonly Stream _stream;
    readonly Channel<PacketEnvelope> _inbox;
    readonly CancellationTokenSource _readCts;
    readonly Task _readLoop;
    Exception? _transportError;
    bool _transportClosed;
    uint _sequence;
    bool _registered;

    internal NetZoneSession(TcpClient client, Stream stream, NetZoneHost host)
    {
        _client = client;
        _stream = stream;
        Host = host;
        _inbox = Channel.CreateBounded<PacketEnvelope>(new BoundedChannelOptions(256)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = true
        });
        _readCts = new CancellationTokenSource();
        _readLoop = Task.Run(() => RunReadLoopAsync(_readCts.Token));
    }

    public NetZoneHost Host { get; }
    public ZoneWorld World => Host.World;

    /// <summary>Raw socket, for assertions that intentionally read past the helper's expect loop.</summary>
    public Stream Stream => _stream;
    public MemoryAccountStore Store => Host.Store;
    public IHandoffStore Handoff => Host.Handoff;

    /// <summary>Name carried by the self <c>EntitySpawn</c> of the last enter burst.</summary>
    public string? EnteredName { get; private set; }

    /// <summary>Entity id carried by the self <c>EntitySpawn</c> of the last enter burst.</summary>
    public ulong EnteredEntityValue { get; private set; }

    /// <summary>Every frame of the last enter burst, in wire order (late-join knownlist assertions).</summary>
    public List<PacketEnvelope> EnterFrames { get; } = [];

    /// <summary>True after the transport read loop finished (socket closed or cancelled).</summary>
    public bool TransportClosed => _transportClosed;

    public async Task HelloAsync(CancellationToken ct)
    {
        PacketEnvelope ack = await ExchangeAsync(
            NetOpcode.Hello,
            NetCodec.EncodeHello(new HelloMsg { ClientName = "zone-session" }),
            ct);
        Assert.Equal(NetOpcode.HelloAck, ack.Opcode);
    }

    /// <summary>Handoff ticket for a throwaway in-memory human on the host's store.</summary>
    public HandoffTicket Ticket(string account, string name, Func<DateTimeOffset>? clock = null)
    {
        Func<DateTimeOffset> wall = clock ?? (() => DateTimeOffset.UtcNow);
        var login = new LoginService(Store, Handoff, WorldStatePunishments.Gate(Store), LoginServiceDependencies.Create(wall));
        if (!_registered)
        {
            login.Register(account, "passpass1234");
            login.CreateHuman(account, name, HumanClasses.Fighter);
            _registered = true;
        }

        var play = new LoginService(Store, Handoff, WorldStatePunishments.Gate(Store), LoginServiceDependencies.Create(wall))
            .Play(account, "passpass1234", name, HumanClasses.Fighter);
        Assert.True(play.Ok && play.Value != null);
        return play.Value!;
    }

    public async Task AuthAsync(string account, string name, CancellationToken ct)
    {
        HandoffTicket ticket = Ticket(account, name);
        await AuthWithTicketAsync(account, ticket.Token, ct);
    }

    public async Task AuthWithTicketAsync(string account, string token, CancellationToken ct)
    {
        PacketEnvelope reply = await ExchangeAsync(
            NetOpcode.ZoneAuth,
            NetCodec.EncodeZoneAuth(new ZoneAuthMsg { Account = account, Token = token }),
            ct);
        Assert.Equal(NetOpcode.ZoneAuthResult, reply.Opcode);
        Assert.True(NetCodec.DecodeZoneAuthResult(reply.Payload).Ok);
    }

    /// <summary>Sends a request and returns the refusal code, accepting both <c>Reject</c> and a failed auth result.</summary>
    public async Task<string> RefusalCodeAsync(ushort opcode, byte[] payload, CancellationToken ct)
    {
        PacketEnvelope reply = await ExchangeAsync(opcode, payload, ct);
        if (reply.Opcode == NetOpcode.ZoneAuthResult)
        {
            ZoneAuthResultMsg result = NetCodec.DecodeZoneAuthResult(reply.Payload);
            Assert.False(result.Ok);
            return result.Code;
        }

        Assert.Equal(NetOpcode.Reject, reply.Opcode);
        return NetCodec.DecodeReject(reply.Payload).Code;
    }

    /// <summary>Next inbound frame from the transport reader (throws when the socket is closed).</summary>
    public Task<PacketEnvelope> ReceiveAsync(CancellationToken ct) => ReadNextEnvelopeAsync(ct);

    public async Task<PacketEnvelope> ExchangeAsync(ushort opcode, byte[] payload, CancellationToken ct)
    {
        ThrowIfTransportClosed();
        await NetFraming.WriteAsync(_stream, new PacketEnvelope
        {
            Opcode = opcode,
            RequestSequence = unchecked(++_sequence),
            Payload = payload
        }, ct).ConfigureAwait(false);

        return await ReadNextEnvelopeAsync(ct).ConfigureAwait(false);
    }

    async Task<PacketEnvelope> ReadNextEnvelopeAsync(CancellationToken ct)
    {
        try
        {
            return await _inbox.Reader.ReadAsync(ct).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            throw _transportError ?? new IOException("zone closed the connection");
        }
    }

    void ThrowIfTransportClosed()
    {
        if (_transportClosed)
            throw _transportError ?? new IOException("zone closed the connection");
    }

    async Task RunReadLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                PacketEnvelope? envelope = await NetFraming.ReadAsync(_stream, ct).ConfigureAwait(false);
                if (envelope == null)
                {
                    _transportError ??= new IOException("zone closed the connection");
                    break;
                }

                await _inbox.Writer.WriteAsync(envelope, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _transportError = ex;
        }
        finally
        {
            _transportClosed = true;
            _inbox.Writer.TryComplete(_transportError);
        }
    }

    /// <summary>Sends <c>EnterWorld</c> without waiting for a reply (disconnect-during-enter tests).</summary>
    public Task SendEnterWorldAsync(CancellationToken ct) =>
        NetFraming.WriteAsync(_stream, new PacketEnvelope
        {
            Opcode = NetOpcode.EnterWorld,
            RequestSequence = unchecked(++_sequence),
            Payload = NetCodec.EncodeEnterWorld(new EnterWorldMsg())
        }, ct);

    /// <summary>Sends <c>EnterWorld</c> and returns the server's reject when enter fails (does not consume an enter burst).</summary>
    public async Task<RejectMsg> EnterWorldRejectAsync(CancellationToken ct)
    {
        await SendEnterWorldAsync(ct).ConfigureAwait(false);

        while (true)
        {
            PacketEnvelope envelope = await ReadNextEnvelopeAsync(ct).ConfigureAwait(false);
            if (envelope.Opcode == NetOpcode.Reject)
                return NetCodec.DecodeReject(envelope.Payload);
        }
    }

    /// <summary>
    /// Drives <c>EnterWorld</c> to the end of its burst. The burst (sheets, shortcuts, welcome, knownlist)
    /// carries no terminator, so it closes once a quiet window passes after the welcome line.
    /// </summary>
    public async Task EnterWorldAsync(CancellationToken ct)
    {
        await SendEnterWorldAsync(ct).ConfigureAwait(false);

        bool sawWelcome = false;
        EnterFrames.Clear();
        while (true)
        {
            using var quiet = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (sawWelcome)
                quiet.CancelAfter(TimeSpan.FromMilliseconds(300));

            PacketEnvelope? envelope;
            try
            {
                envelope = await ReadNextEnvelopeAsync(quiet.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (sawWelcome && !ct.IsCancellationRequested)
            {
                return;
            }
            catch (IOException)
            {
                throw new InvalidOperationException("zone closed during the enter burst");
            }

            if (envelope == null)
                throw new InvalidOperationException("zone closed during the enter burst");
            if (envelope.Opcode == NetOpcode.Reject)
                throw new InvalidOperationException($"enter refused: {NetCodec.DecodeReject(envelope.Payload).Code}");

            EnterFrames.Add(envelope);
            if (envelope.Opcode == NetOpcode.SystemMessage)
                sawWelcome = true;
            if (envelope.Opcode == NetOpcode.EntitySpawn)
            {
                EntitySpawnMsg spawn = NetCodec.DecodeEntitySpawn(envelope.Payload);
                if (spawn.IsSelf)
                {
                    EnteredName = spawn.Name;
                    EnteredEntityValue = spawn.EntityValue;
                }
            }
        }
    }

    /// <summary>Waits for one opcode, skipping unrelated fanout (presence and status frames are load dependent).</summary>
    /// <remarks>
    /// The wait is on the server's outbound pipeline, not on a stopwatch: the frame the test asserts on may still be
    /// in the fan-out dispatcher or a stripe queue when the socket read starts, and a fixed timeout turns that into a
    /// false failure once a parallel collection keeps the machine busy. <see cref="NetZoneHost.WaitForOutboundDrainedAsync"/>
    /// returns as soon as the connection has nothing left to deliver, so the read below can wait for the socket
    /// without inventing a deadline.
    /// </remarks>
    public async Task<PacketEnvelope> ExpectAsync(ushort expected, CancellationToken ct)
    {
        await Host.WaitForOutboundDrainedAsync((int)EnteredEntityValue, 2000, ct).ConfigureAwait(false);

        while (true)
        {
            PacketEnvelope envelope;
            try
            {
                envelope = await ReadNextEnvelopeAsync(ct).ConfigureAwait(false);
            }
            catch (IOException)
            {
                throw new InvalidOperationException($"zone closed while waiting for 0x{expected:X4}");
            }

            if (envelope == null)
                throw new InvalidOperationException($"zone closed while waiting for 0x{expected:X4}");
            if (envelope.Opcode == expected)
                return envelope;
            if (envelope.Opcode == NetOpcode.Reject)
                throw new InvalidOperationException(
                    $"rejected while waiting for 0x{expected:X4}: {NetCodec.DecodeReject(envelope.Payload).Code}");
        }
    }

    /// <summary>Sends one frame without waiting for a reply (fire-and-forget opcodes such as MoveInput).</summary>
    public Task SendAsync(ushort opcode, byte[] payload, CancellationToken ct) =>
        NetFraming.WriteAsync(_stream, new PacketEnvelope
        {
            Opcode = opcode,
            RequestSequence = unchecked(++_sequence),
            Payload = payload
        }, ct);

    /// <summary>Test seam for replay/duplicate-request tests: write an explicit RequestSequence.</summary>
    public Task SendWithSequenceAsync(ushort opcode, uint sequence, byte[] payload, CancellationToken ct) =>
        NetFraming.WriteAsync(_stream, new PacketEnvelope
        {
            Opcode = opcode,
            RequestSequence = sequence,
            Payload = payload
        }, ct);

    /// <summary>
    /// Reads every frame until <paramref name="quietMs"/> passes with nothing new on the wire.
    /// <para>
    /// Before the quiet window it waits for the server's outbound pipeline to hold nothing more for this session
    /// (no stripe work item, empty mailbox). A quiet window alone is only a wall-clock guess: delivery is
    /// asynchronous (dispatcher → stripe → mailbox → pump), so on a loaded CI runner the window could close while
    /// the frame was still between two stages and the caller then saw an empty list — that is the
    /// <c>NetPvpPkWireTests.The_flag_blinks…</c> flake. The pipeline state is the fact; the window only catches
    /// frames the server already pushed.
    /// </para>
    /// </summary>
    public async Task<List<PacketEnvelope>> DrainAsync(CancellationToken ct, int quietMs = 250, int outboundWaitMs = 2000)
    {
        // A session that never entered has no presence binding, so there is nothing to ask about.
        if (EnteredEntityValue != 0 && outboundWaitMs > 0)
            await Host.WaitForOutboundDrainedAsync((int)EnteredEntityValue, outboundWaitMs, ct).ConfigureAwait(false);

        var frames = new List<PacketEnvelope>();
        while (true)
        {
            using var quiet = CancellationTokenSource.CreateLinkedTokenSource(ct);
            quiet.CancelAfter(TimeSpan.FromMilliseconds(quietMs));
            PacketEnvelope? envelope;
            try
            {
                envelope = await ReadNextEnvelopeAsync(quiet.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return frames;
            }
            catch (IOException)
            {
                return frames;
            }

            if (envelope == null)
                return frames;
            frames.Add(envelope);
        }
    }

    /// <summary>
    /// Closes the socket and waits until the server has actually finished detaching this session. The leave path ends
    /// with the presence unregister, so that is the signal a follow-up wire assertion can rely on.
    /// <para>
    /// Waiting on <see cref="ZoneWorld.OnlinePlayerCount"/> alone was wrong twice over: with two players it never
    /// reaches zero, so the wait burned its whole timeout and returned while the server was still handling the close
    /// (the disconnect-despawn race), and world lookups cannot be read off the simulation thread at all.
    /// </para>
    /// </summary>
    public async Task DisconnectAsync()
    {
        int objectId = (int)EnteredEntityValue;
        try { _client.Close(); } catch { /* already gone */ }

        // A session that never entered has no presence entry; the close needs no further wait.
        if (objectId == 0)
            return;

        for (int i = 0; i < 200 && Host.IsRegistered(objectId); i++)
            await Task.Delay(10);
    }

    public async ValueTask DisposeAsync()
    {
        try { await _readCts.CancelAsync().ConfigureAwait(false); } catch { /* ignore */ }
        try { await _readLoop.ConfigureAwait(false); } catch { /* ignore */ }
        _readCts.Dispose();
        try { _client.Dispose(); } catch { /* ignore */ }
    }
}
