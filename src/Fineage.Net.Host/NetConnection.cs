using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using Fineage.Accounts.Security;
using Fineage.Net.Contract;
using Fineage.Protocol.Telemetry;

namespace Fineage.Net.Host;

/// <summary>
/// One accepted Net socket.
/// Inbound envelopes land in a bounded <see cref="Inbox"/>. Outbound envelopes share one mailbox.
/// Producers never block on it: it is bounded in bytes (soft and hard limit, see <see cref="OutboundMailbox"/>).
/// Movement and status coalesce to the newest per entity, visuals are shed above the soft limit, and a frame that
/// must not be lost and does not fit under the hard limit closes this (slow) connection.
/// The pump writes whenever the mailbox is non-empty and only then waits for a wake, so a missed
/// edge cannot leave queued bytes sitting while the socket is idle.
/// </summary>
public sealed class NetConnection : IAsyncDisposable
{
    static long _nextConnectionId;

    /// <summary>Frames combined into one socket write before the next batch is queued (issue #867 PR3).</summary>
    internal const int MaxFramesPerBatch = 32;

    /// <summary>Bytes combined into one socket write, including frame headers.</summary>
    internal const int MaxBytesPerBatch = 64 * 1024;

    readonly TcpClient _client;
    readonly Stream _stream;
    readonly Channel<PacketEnvelope> _inbox;
    readonly Channel<byte> _pumpWake;
    readonly OutboundMailbox _mailbox;
    readonly CommandDeduper _deduper = new();
    readonly string _endpoint;
    readonly Task _pump;
    readonly TcpConnectionAdmissionSettings _admissionSettings;
    readonly PreAuthenticationGuard _preAuthGuard;
    int _closed;
    int _disposing;
    int _transportAuthenticated;
    int _preAuthInboundBytes;
    int _boundObjectId;
    uint _boundGeneration;
    string? _peerLabel;

    public ulong ConnectionId { get; } = (ulong)Interlocked.Increment(ref _nextConnectionId);

    public EndPoint? RemoteEndPoint { get; }

    public NetConnection(
        TcpClient client,
        Stream stream,
        int inboxCapacity,
        TcpConnectionAdmissionSettings admissionSettings,
        PreAuthenticationGuard preAuthenticationGuard,
        string endpoint = "net",
        int outboundCapacity = DefaultOutboundCapacity)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(admissionSettings);
        ArgumentNullException.ThrowIfNull(preAuthenticationGuard);
        _admissionSettings = admissionSettings;
        _preAuthGuard = preAuthenticationGuard;
        _client = client;
        _stream = stream;
        _endpoint = endpoint;
        try
        {
            RemoteEndPoint = client.Client.RemoteEndPoint;
        }
        catch (SocketException)
        {
            RemoteEndPoint = null;
        }
        // Wait (not DropOldest): trade/inventory/auth commands must not silently lose earlier
        // frames while later ones still run. Full inbox applies TCP backpressure via the read loop.
        // Movement coalesce can land later as a separate inbound class.
        _inbox = Channel.CreateBounded<PacketEnvelope>(new BoundedChannelOptions(inboxCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
        _pumpWake = Channel.CreateBounded<byte>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
            SingleWriter = false
        });
        // Frame cap and byte cap describe the same budget: a mailbox of tiny frames must be able to
        // fill MaxBytesPerBatch before the frame count reports full. outboundCapacity raises that floor.
        int byteBudget = MaxBytesPerBatch;
        int frameBudget = Math.Max(
            Math.Max(8, outboundCapacity),
            Math.Max(1, byteBudget / PacketEnvelope.HeaderSize));
        _mailbox = new OutboundMailbox(frameBudget, byteBudget, ConnectionId, endpoint);
        _pump = PumpAsync();
    }

    void WakePump() => _pumpWake.Writer.TryWrite(1);

    public const int DefaultOutboundCapacity = 256;

    /// <summary>Nothing queued in the mailbox and no socket write in flight.</summary>
    internal bool IsOutboundDrained => _mailbox.IsDrained;

    public ChannelReader<PacketEnvelope> Inbox => _inbox.Reader;
    public bool HelloCompleted
    {
        get => SessionState.HelloCompleted;
        set
        {
            if (value)
                SessionState.MarkHelloCompleted();
            else if (SessionState.HelloCompleted)
                throw new InvalidOperationException("HelloCompleted cannot be cleared once set.");
        }
    }
    public uint FeatureFlags { get; set; }

    /// <summary>SEC-9 / #1314 explicit protocol session state for opcode admission.</summary>
    public ProtocolSessionStateHolder SessionState { get; } = new();

    public bool TransportAuthenticated => Volatile.Read(ref _transportAuthenticated) != 0;

    /// <summary>Login Hello+Auth or Zone ZoneAuth finished; ends the absolute pre-authentication deadline.</summary>
    public void MarkTransportAuthenticated()
    {
        if (Interlocked.Exchange(ref _transportAuthenticated, 1) != 0)
            return;
        _preAuthGuard.Complete();
    }

    public int PreAuthenticationInboundBytes => Volatile.Read(ref _preAuthInboundBytes);

    /// <summary>Publishes the player object this socket is currently bound to. Called by the presence hub before the handle is visible.</summary>
    internal void BindPresence(int objectId, uint generation)
    {
        Volatile.Write(ref _boundObjectId, objectId);
        Volatile.Write(ref _boundGeneration, generation);
    }

    /// <summary>Who is on this socket (account / character), for disconnect and overflow logs.</summary>
    public void SetPeerLabel(string label) => Volatile.Write(ref _peerLabel, label);

    /// <summary>Zone object id this connection is bound to (0 before EnterWorld).</summary>
    public int BoundObjectId => Volatile.Read(ref _boundObjectId);

    /// <summary>connectionId, endpoint, bound object and the peer label, for logs.</summary>
    public string Describe()
    {
        string label = Volatile.Read(ref _peerLabel) ?? "unauthenticated";
        return $"connectionId={ConnectionId} endpoint={_endpoint} objectId={Volatile.Read(ref _boundObjectId)} {label}";
    }

    /// <summary>Clears the binding when it still names <paramref name="objectId"/> at <paramref name="generation"/>.</summary>
    internal void UnbindPresence(int objectId, uint generation)
    {
        if (Volatile.Read(ref _boundObjectId) == objectId && Volatile.Read(ref _boundGeneration) == generation)
        {
            Volatile.Write(ref _boundGeneration, 0);
            Volatile.Write(ref _boundObjectId, 0);
        }
    }

    /// <summary>Send-path generation check. No presence lock: the connection publishes its own binding.</summary>
    internal bool IsBoundTo(ConnectionHandle handle) =>
        Volatile.Read(ref _closed) == 0
        && Volatile.Read(ref _boundObjectId) == handle.ObjectId
        && Volatile.Read(ref _boundGeneration) == handle.EntityGeneration;

    public async Task<NetReadLoopCompletion> RunReadLoopAsync(CancellationToken ct, PartialFrameAssemblyGuard partialAssembly)
    {
        ArgumentNullException.ThrowIfNull(partialAssembly);
        Stream readStream = Volatile.Read(ref _transportAuthenticated) == 0
            ? new PreAuthInboundCountingStream(_stream, this)
            : _stream;
        try
        {
            await NetInboundPipe.ReadFramesAsync(readStream, AcceptFrameAsync, ct, partialAssembly).ConfigureAwait(false);
            return NetReadLoopCompletion.EndOfStream;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return NetReadLoopCompletion.SessionCancelled;
        }
        catch (InvalidOperationException ex)
        {
            NetHostLog.Error(
                $"read_loop_framing_rejected connectionId={ConnectionId} endpoint={_endpoint}: {ex.Message}");
            return NetReadLoopCompletion.FramingError;
        }
        catch (Exception ex) when (ex is IOException or SocketException)
        {
            NetDisconnectDiagnostics.Log("read", ConnectionId, _endpoint, ex, _mailbox.QueuedFrames);
            return NetReadLoopCompletion.ClientDisconnected;
        }
        finally
        {
            _inbox.Writer.TryComplete();
        }
    }

    ValueTask AcceptFrameAsync(PacketEnvelope envelope, CancellationToken ct)
    {
        if (!NetProtocol.AcceptsFrame(envelope))
        {
            FailProtocol($"protocol_mismatch major={envelope.Major} (expected {PacketEnvelope.ProtocolMajor})");
            return ValueTask.CompletedTask;
        }

        if (envelope.Payload.Length > PacketEnvelope.MaxPayloadBytes)
            return ValueTask.CompletedTask;

        if (!_deduper.TryAccept(envelope.RequestSequence))
            return ValueTask.CompletedTask;

        NetTelemetry.FrameIn(_endpoint, envelope.Payload.Length);
        return _inbox.Writer.WriteAsync(envelope, ct);
    }

    /// <summary>
    /// Queues <paramref name="payload"/> without waiting. A reliable frame that does not fit closes this connection.
    /// </summary>
    public Task SendAsync(
        ushort opcode, byte[] payload, uint requestSequence = 0, CancellationToken ct = default, long mailboxAtTimestamp = 0)
    {
        if (ct.IsCancellationRequested)
            return Task.FromCanceled(ct);

        if (!TryEnvelope(opcode, payload, requestSequence, out PacketEnvelope envelope))
            return Task.CompletedTask;
        if (mailboxAtTimestamp > 0)
            envelope.MailboxQueuedAtTimestamp = mailboxAtTimestamp;

        Admit(envelope, reliableOverflowCloses: true);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Non-blocking enqueue. Movement coalesces, visuals may drop, and a reliable frame that does not fit
    /// closes this connection. The caller never waits on the mailbox or the socket.
    /// </summary>
    public bool TrySend(ushort opcode, byte[] payload, uint requestSequence = 0, long mailboxAtTimestamp = 0)
    {
        if (!TryEnvelope(opcode, payload, requestSequence, out PacketEnvelope envelope))
            return false;
        if (mailboxAtTimestamp > 0)
            envelope.MailboxQueuedAtTimestamp = mailboxAtTimestamp;

        return Admit(envelope, reliableOverflowCloses: true) == MailboxAdmit.Accepted;
    }

    /// <summary>
    /// Stripe path: queue every frame in order and return. Does not wait for room.
    /// A reliable frame that does not fit closes this connection; the stripe worker moves on.
    /// One wake covers the whole batch.
    /// </summary>
    internal void SubmitOrderedBatch(List<OutboundFrame> frames)
    {
        if (frames.Count == 0)
            return;

        if (Volatile.Read(ref _closed) != 0)
        {
            NetHostLog.Error(
                $"connectionId={ConnectionId} endpoint={_endpoint} rejected {frames.Count} ordered frames: connection is closed");
            return;
        }

        var mailboxFrames = new List<MailboxFrame>(frames.Count);
        CollectMailboxFrames(frames, mailboxFrames);
        if (mailboxFrames.Count == 0)
            return;

        MailboxAdmit admit = _mailbox.TryAdmitBatch(mailboxFrames, forceWholeBatch: false);
        if (admit == MailboxAdmit.Accepted)
            WakePump();
        else if (admit == MailboxAdmit.Rejected)
        {
            NetTelemetry.ReliableOverflow(_endpoint);
            if (ShouldDisconnectOnMailboxRejection(mailboxFrames))
                FailOutbound(
                    $"batch of {mailboxFrames.Count} frames does not fit under the outbound hard limit ({_mailbox.HardBytes} bytes)");
            else
                NetHostLog.Error(
                    $"connectionId={ConnectionId} endpoint={_endpoint} rejected combat/target mailbox batch of {mailboxFrames.Count} frames without disconnecting");
        }
    }

    /// <summary>Knownlist / appearance burst. Merges into the pending snapshot and returns. Never waits.</summary>
    internal void SubmitSnapshot(List<OutboundFrame> frames)
    {
        if (frames.Count == 0)
            return;

        if (Volatile.Read(ref _closed) != 0)
        {
            NetHostLog.Error(
                $"connectionId={ConnectionId} endpoint={_endpoint} rejected knownlist snapshot of {frames.Count} frames: connection is closed");
            return;
        }

        var envelopes = new List<PacketEnvelope>(frames.Count);
        Collect(frames, envelopes);
        if (envelopes.Count == 0)
            return;

        MailboxAdmit admit = _mailbox.TryMergeSnapshot(envelopes);
        if (admit == MailboxAdmit.Accepted)
            WakePump();
        else if (admit == MailboxAdmit.Rejected)
        {
            NetTelemetry.ReliableOverflow(_endpoint);
            FailOutbound(
                $"knownlist snapshot of {envelopes.Count} frames does not fit under the outbound hard limit ({_mailbox.HardBytes} bytes)");
        }
    }

    /// <summary>
    /// The dispatcher could not retain this client's reliable ordered view. Close only this connection; later
    /// batches skip it through <see cref="IsBoundTo"/> while every other recipient keeps its ordered delivery.
    /// </summary>
    public void ShedReliableAudience(string reason) => FailOutbound(reason);

    /// <summary>
    /// The outbound budget for this connection is exhausted, or the stripe could not take a reliable batch.
    /// Close the socket and keep going. The world tick must not wait on this client.
    /// </summary>
    /// <summary>
    /// The peer sent a frame this server will not speak (wrong protocol major).
    /// Close this connection without treating it as a slow-client overflow.
    /// </summary>
    bool TryBeginClose()
    {
        return Interlocked.CompareExchange(ref _closed, 1, 0) == 0;
    }

    internal void FailPreAuthentication(string reason)
    {
        if (!TryBeginClose())
            return;

        NetHostLog.Error($"pre_auth_rejected {Describe()}: {reason}. Closing the connection.");
        if (RemoteEndPoint != null)
        {
            SecurityEventLog.Write(
                SecurityEvent.PreAuthRejected(SecurityEventSurfaces.NetHost, RemoteEndPoint, $"{_endpoint}:{reason}"));
        }

        _mailbox.Close();
        _inbox.Writer.TryComplete();
        WakePump();
        _stream.Dispose();
    }

    internal void NotePreAuthenticationBytes(int bytes)
    {
        if (bytes <= 0 || Volatile.Read(ref _transportAuthenticated) != 0)
            return;

        int total = Interlocked.Add(ref _preAuthInboundBytes, bytes);
        if (total > _admissionSettings.PreAuthenticationMaxBytes)
            FailPreAuthentication(
                $"pre_auth_bytes_exceeded limit={_admissionSettings.PreAuthenticationMaxBytes} observed={total}");
    }

    /// <summary>Reject frame was sent; close the TCP session cleanly (#1314).</summary>
    public void EndSessionForProtocolViolation(string reason) => FailProtocol(reason);

    /// <summary>
    /// Waits for the outbound pump to ship a reject (or other) frame queued before <see cref="EndSessionForProtocolViolation"/>.
    /// </summary>
    public async Task EndSessionForProtocolViolationAfterFlushAsync(string reason, CancellationToken ct)
    {
        WakePump();
        var deadline = Stopwatch.StartNew();
        while (!IsOutboundDrained && deadline.Elapsed < TimeSpan.FromSeconds(2))
            await Task.Delay(5, ct).ConfigureAwait(false);
        EndSessionForProtocolViolation(reason);
    }

    internal void FailProtocol(string reason)
    {
        if (!TryBeginClose())
            return;

        NetHostLog.Error($"protocol_rejected {Describe()}: {reason}. Closing the connection.");
        _mailbox.Close();
        _inbox.Writer.TryComplete();
        WakePump();
        _stream.Dispose();
    }

    /// <summary>
    /// Waits for the outbound pump to ship an auth result (or reject) queued before
    /// <see cref="EndTransportAfterAuthFailure"/>.
    /// </summary>
    public async Task EndTransportAfterAuthFailureAfterFlushAsync(string reason, CancellationToken ct)
    {
        WakePump();
        var deadline = Stopwatch.StartNew();
        while (!IsOutboundDrained && deadline.Elapsed < TimeSpan.FromSeconds(2))
            await Task.Delay(5, ct).ConfigureAwait(false);
        EndTransportAfterAuthFailure(reason);
    }

    /// <summary>Closes the transport after a failed login or zone authentication attempt.</summary>
    public void EndTransportAfterAuthFailure(string reason)
    {
        if (!TryBeginClose())
            return;

        if (reason.Contains("invalid_credentials", StringComparison.OrdinalIgnoreCase))
            NetHostLog.Information($"auth_transport_closed {Describe()}: {reason}. Closing the connection.");
        else
            NetHostLog.Warn($"auth_transport_closed {Describe()}: {reason}. Closing the connection.");
        _mailbox.Close();
        _inbox.Writer.TryComplete();
        WakePump();
        _stream.Dispose();
    }

    internal void FailOutbound(string reason)
    {
        if (!TryBeginClose())
            return;

        int queued = _mailbox.QueuedFrames;
        int held = _mailbox.HeldBytes;
        FineageTelemetry.OutboundSlowClientDisconnect.Add(1, new KeyValuePair<string, object?>("endpoint", _endpoint));
        NetHostLog.Error(
            $"slow_client_disconnect {Describe()}: {reason} (queuedFrames={queued} heldBytes={held} soft={_mailbox.SoftBytes} hard={_mailbox.HardBytes}). Closing the connection so a slow client cannot stall the world.");
        _mailbox.Close();
        WakePump();
        _stream.Dispose();
    }

    MailboxAdmit Admit(PacketEnvelope envelope, bool reliableOverflowCloses)
    {
        MailboxAdmit admit = _mailbox.TryAppend(envelope);
        if (admit == MailboxAdmit.Accepted)
        {
            WakePump();
            return admit;
        }

        if (admit == MailboxAdmit.Closed)
            return admit;

        NetTelemetry.OutboundDropped(_endpoint);
        if (admit == MailboxAdmit.Rejected)
        {
            NetTelemetry.ReliableOverflow(_endpoint);
            if (reliableOverflowCloses && OutboundSendFailurePolicy.DisconnectOnMailboxRejection(envelope.Opcode))
                FailOutbound($"opcode={envelope.Opcode} does not fit under the outbound hard limit ({_mailbox.HardBytes} bytes)");
            else if (admit == MailboxAdmit.Rejected)
                NetHostLog.Error(
                    $"connectionId={ConnectionId} endpoint={_endpoint} rejected opcode={envelope.Opcode} without disconnecting (mailbox hard limit)");
        }

        return admit;
    }

    static bool ShouldDisconnectOnMailboxRejection(List<MailboxFrame> frames)
    {
        for (int i = 0; i < frames.Count; i++)
        {
            if (frames[i].ForceMailboxReliable)
                continue;
            if (OutboundSendFailurePolicy.DisconnectOnMailboxRejection(frames[i].Envelope.Opcode))
                return true;
        }

        return false;
    }

    void CollectMailboxFrames(List<OutboundFrame> frames, List<MailboxFrame> destination)
    {
        for (int i = 0; i < frames.Count; i++)
        {
            if (!TryEnvelope(frames[i].Opcode, frames[i].Payload, 0, out PacketEnvelope envelope))
                continue;
            if (frames[i].MailboxAtTimestamp > 0)
                envelope.MailboxQueuedAtTimestamp = frames[i].MailboxAtTimestamp;
            envelope.FanoutEnqueuedAtTimestamp = frames[i].FanoutEnqueuedAtTimestamp;
            destination.Add(new MailboxFrame(envelope, frames[i].ForceMailboxReliable));
        }
    }

    void Collect(List<OutboundFrame> frames, List<PacketEnvelope> envelopes)
    {
        for (int i = 0; i < frames.Count; i++)
        {
            if (!TryEnvelope(frames[i].Opcode, frames[i].Payload, 0, out PacketEnvelope envelope))
                continue;
            if (frames[i].MailboxAtTimestamp > 0)
                envelope.MailboxQueuedAtTimestamp = frames[i].MailboxAtTimestamp;
            envelope.FanoutEnqueuedAtTimestamp = frames[i].FanoutEnqueuedAtTimestamp;
            envelopes.Add(envelope);
        }
    }

    void RecordSocketWrite(long startedAt, int bytes, int frames)
    {
        double ms = (Stopwatch.GetTimestamp() - startedAt) * 1000.0 / Stopwatch.Frequency;
        var endpoint = new KeyValuePair<string, object?>("endpoint", _endpoint);
        FineageTelemetry.SocketWriteMilliseconds.Record(ms, endpoint);
        FineageTelemetry.SocketWriteBytes.Record(bytes, endpoint);
        FineageTelemetry.SocketWriteFrames.Record(frames, endpoint);
    }

    /// <summary>Age of the oldest command-batch frame in this write. Zero stamps are unordered fan-out.</summary>
    void RecordOutboundQueue(IReadOnlyList<PacketEnvelope> writing)
    {
        long oldest = 0;
        long oldestFanout = 0;
        for (int i = 0; i < writing.Count; i++)
        {
            long stamp = writing[i].MailboxQueuedAtTimestamp;
            if (stamp > 0 && (oldest == 0 || stamp < oldest))
                oldest = stamp;
            long fanout = writing[i].FanoutEnqueuedAtTimestamp;
            if (fanout > 0 && (oldestFanout == 0 || fanout < oldestFanout))
                oldestFanout = fanout;
        }

        long now = Stopwatch.GetTimestamp();
        if (oldestFanout > 0)
            FineageTelemetry.FanoutEnqueueToSocketWriteMilliseconds.Record(
                Math.Max(0, (now - oldestFanout) * 1000.0 / Stopwatch.Frequency));
        if (oldest <= 0)
            return;

        double ageMs = Math.Max(0, (now - oldest) * 1000.0 / Stopwatch.Frequency);
        var endpoint = new KeyValuePair<string, object?>("endpoint", _endpoint);
        FineageTelemetry.OutboundQueueAgeMilliseconds.Record(ageMs, endpoint);
        FineageTelemetry.CommandTimelineMilliseconds.Record(
            ageMs, new KeyValuePair<string, object?>("phase", "mailbox_to_socket_write"));
    }

    /// <summary>
    /// An oversized payload cannot be framed, and letting <see cref="NetFraming"/> throw inside the pump would
    /// tear down the whole connection. Refuse it here and count it like any other dropped frame.
    /// </summary>
    bool TryEnvelope(ushort opcode, byte[] payload, uint requestSequence, out PacketEnvelope envelope)
    {
        byte[] body = payload ?? Array.Empty<byte>();
        if (body.Length > PacketEnvelope.MaxPayloadBytes)
        {
            NetTelemetry.OutboundDropped(_endpoint);
            NetHostLog.Error(
                $"connectionId={ConnectionId} endpoint={_endpoint} rejected opcode={opcode}: payload length {body.Length} exceeds {PacketEnvelope.MaxPayloadBytes}");
            envelope = null!;
            return false;
        }

        envelope = new PacketEnvelope
        {
            Opcode = opcode,
            Flags = (ushort)PacketFlags.Reliable,
            RequestSequence = requestSequence,
            Payload = body
        };
        return true;
    }

    async Task PumpAsync()
    {
        // Level-triggered. The previous loop waited on a capacity-1 wake, drained that edge, then wrote.
        // A producer blocked in Monitor.Wait called the wake while still holding the mailbox lock; the pump
        // could consume the edge, block on that same lock, and then find nothing new to write. After PulseAll
        // the producer enqueued the frame that had been waiting, and no later wake was posted if every
        // producer was already inside Wait and the simulation thread was stuck on the stripe WriteAsync.
        // The socket engine then sat in WaitForSocketEvents with a full mailbox. Taking until the mailbox
        // is empty, and only then waiting, makes a dropped edge harmless: the next wake or the next loop
        // observes the queued frames.
        var combined = new List<PacketEnvelope>(MaxFramesPerBatch);
        try
        {
            while (true)
            {
                combined.Clear();
                MailboxTaken taken = _mailbox.Take(combined);
                if (taken.Frames == 0)
                {
                    if (Volatile.Read(ref _closed) != 0)
                        break;
                    if (!await _pumpWake.Reader.WaitToReadAsync().ConfigureAwait(false))
                        break;
                    while (_pumpWake.Reader.TryRead(out _))
                    {
                    }

                    continue;
                }

                await WriteCombinedAsync(combined).ConfigureAwait(false);
                _mailbox.ReleaseInflight(taken.Frames, taken.Bytes);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException or InvalidOperationException)
        {
            if (ex is IOException or SocketException)
                NetDisconnectDiagnostics.Log("pump", ConnectionId, _endpoint, ex, _mailbox.QueuedFrames);
        }
        finally
        {
            try
            {
                combined.Clear();
                MailboxTaken tail = _mailbox.Take(combined);
                if (tail.Frames > 0)
                {
                    await WriteCombinedAsync(combined).ConfigureAwait(false);
                    _mailbox.ReleaseInflight(tail.Frames, tail.Bytes);
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
            {
            }
        }
    }

    /// <summary>
    /// Diagnostics hook: called on the pump right before each frame goes to the socket (the actual send time, after
    /// coalescing). The zone's combat trace sets it; null costs one read per batch.
    /// </summary>
    public static Action<NetConnection, PacketEnvelope>? OutboundTrace { get; set; }

    async Task WriteCombinedAsync(List<PacketEnvelope> frames)
    {
        if (frames.Count == 0)
            return;

        Action<NetConnection, PacketEnvelope>? trace = OutboundTrace;
        if (trace != null)
        {
            for (int i = 0; i < frames.Count; i++)
            {
                try { trace(this, frames[i]); }
                catch (Exception) { }
            }
        }

        // A taken snapshot can be larger than one socket write. Split at the frame and byte bounds.
        int offset = 0;
        while (offset < frames.Count)
        {
            int count = 0;
            int bytes = 0;
            while (offset + count < frames.Count)
            {
                int size = PacketEnvelope.HeaderSize + frames[offset + count].Payload.Length;
                if (count > 0 && (count >= MaxFramesPerBatch || bytes + size > MaxBytesPerBatch))
                    break;
                bytes += size;
                count++;
            }

            var slice = new PacketEnvelope[count];
            for (int i = 0; i < count; i++)
                slice[i] = frames[offset + i];

            using var writeActivity = FineageTelemetry.Activity.StartActivity("zone.socket.write");
            RecordOutboundQueue(slice);
            long started = Stopwatch.GetTimestamp();
            await NetFraming.WriteManyAsync(_stream, slice, CancellationToken.None).ConfigureAwait(false);
            RecordSocketWrite(started, bytes, count);
            for (int i = 0; i < count; i++)
                NetTelemetry.FrameOut(_endpoint, slice[i].Payload.Length);
            offset += count;
        }
    }

    sealed class PreAuthInboundCountingStream : Stream
    {
        readonly Stream _inner;
        readonly NetConnection _owner;

        public PreAuthInboundCountingStream(Stream inner, NetConnection owner)
        {
            _inner = inner;
            _owner = owner;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => _inner.CanWrite;
        public override long Length => _inner.Length;
        public override long Position { get => _inner.Position; set => _inner.Position = value; }
        public override void Flush() => _inner.Flush();
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => _inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (!_owner.TransportAuthenticated)
            {
                int remaining = _owner._admissionSettings.PreAuthenticationMaxBytes - _owner.PreAuthenticationInboundBytes;
                if (remaining <= 0)
                {
                    _owner.FailPreAuthentication(
                        $"pre_auth_bytes_exceeded limit={_owner._admissionSettings.PreAuthenticationMaxBytes} observed={_owner.PreAuthenticationInboundBytes}");
                    return 0;
                }

                count = Math.Min(count, remaining);
            }

            int read = _inner.Read(buffer, offset, count);
            _owner.NotePreAuthenticationBytes(read);
            return read;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            return ReadAsyncCore(buffer, cancellationToken);
        }

        async ValueTask<int> ReadAsyncCore(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            if (!_owner.TransportAuthenticated)
            {
                int remaining = _owner._admissionSettings.PreAuthenticationMaxBytes - _owner.PreAuthenticationInboundBytes;
                if (remaining <= 0)
                {
                    _owner.FailPreAuthentication(
                        $"pre_auth_bytes_exceeded limit={_owner._admissionSettings.PreAuthenticationMaxBytes} observed={_owner.PreAuthenticationInboundBytes}");
                    return 0;
                }

                if (buffer.Length > remaining)
                    buffer = buffer.Slice(0, remaining);
            }

            int read = await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            _owner.NotePreAuthenticationBytes(read);
            return read;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposing, 1) != 0)
            return;

        if (Interlocked.CompareExchange(ref _closed, 1, 0) == 0)
        {
            _mailbox.Close();
            WakePump();
        }

        try
        {
            await _pump.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or OperationCanceledException or ObjectDisposedException)
        {
        }

        _stream.Dispose();
        _client.Dispose();
    }
}
