using System.Buffers.Binary;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Protocol.Telemetry;

namespace Fineage.Net.Host;

enum MailboxAdmit
{
    Accepted,
    Dropped,
    Rejected,
    Closed
}

readonly record struct MailboxTaken(int Frames, int Bytes);

/// <summary>Host-only outbound admission unit; reliability class is not part of the synced <see cref="PacketEnvelope"/> contract.</summary>
public readonly record struct MailboxFrame(PacketEnvelope Envelope, bool ForceMailboxReliable = false);

/// <summary>
/// One ordered mailbox per connection, bounded in bytes. Producers never wait. The pump is the only reader.
/// <para>
/// Two byte limits. Above the <b>soft</b> limit low-priority frames give way: movement / status frames are
/// coalesced to the newest one per (opcode, entity) (a <c>StatusUpdate</c> merges its attributes into the pending
/// one, so no attribute is lost), and visual frames (attack / cast animations, social actions, target markers)
/// are shed oldest first, or the new visual is dropped. Reliable frames (inventory, item drop / pickup, death,
/// chat, system messages, knownlist spawn / despawn, teleports) are never dropped or replaced. When a reliable
/// or newest-per-entity frame would push the mailbox above the <b>hard</b> limit after visuals were shed, the
/// admission is <see cref="MailboxAdmit.Rejected"/> and the connection closes that slow client.
/// </para>
/// <para>
/// Bytes already handed to the pump but not yet written still count, so a blocked socket write does not make
/// the mailbox look empty. One caller batch may exceed both limits when the connection holds nothing at all
/// (an enter-world burst); the pump splits the socket writes.
/// </para>
/// </summary>
sealed class OutboundMailbox
{
    /// <summary>Default hard byte limit per connection (<c>FINEAGE_NET_OUTBOUND_HARD_BYTES</c>).</summary>
    public const int DefaultHardBytes = 1024 * 1024;

    readonly object _gate = new();
    readonly List<Queued> _ordered = new();
    readonly LinkedList<OpenEntry> _openOrder = new();
    readonly Dictionary<CoalesceKey, LinkedListNode<OpenEntry>> _open = new();
    readonly int _softFrames;
    readonly int _softBytes;
    readonly int _hardFrames;
    readonly int _hardBytes;
    readonly string _endpoint;
    readonly ulong _connectionId;
    int _orderedBytes;
    int _openBytes;
    int _visualFrames;
    // Frames Take already handed to the pump but the socket write has not finished.
    int _inflightFrames;
    int _inflightBytes;
    // Empty-mailbox burst session (BE-9.3 #1426): held bytes may reach burst + one hard limit until released.
    int _burstSessionBytes;
    int _burstSessionFrames;
    int _burstReleasedBytes;
    int _burstReleasedFrames;
    bool _closed;
    bool _loggedClosed;

    readonly record struct CoalesceKey(ushort Opcode, ulong EntityValue, uint EntityGeneration);

    readonly record struct Queued(PacketEnvelope Envelope, int Bytes, bool Visual);

    sealed class OpenEntry(CoalesceKey key, PacketEnvelope envelope)
    {
        public CoalesceKey Key { get; } = key;
        public PacketEnvelope Envelope { get; set; } = envelope;
    }

    public OutboundMailbox(int maxFrames, int maxBytes, ulong connectionId, string endpoint, int? hardBytes = null)
    {
        if (maxFrames < 1)
            throw new ArgumentOutOfRangeException(nameof(maxFrames), maxFrames, "outbound soft frame limit must be positive");
        if (maxBytes < 1)
            throw new ArgumentOutOfRangeException(nameof(maxBytes), maxBytes, "outbound soft byte limit must be positive");
        int hard = hardBytes ?? HardBytesSetting;
        if (hard < maxBytes)
            throw new ArgumentOutOfRangeException(nameof(hardBytes), hard,
                $"outbound hard byte limit ({hard}) must be at least the soft limit ({maxBytes})");

        _softFrames = maxFrames;
        _softBytes = maxBytes;
        _hardBytes = hard;
        // Minimum-sized frames must fill the byte limit before the frame count reports full.
        _hardFrames = Math.Max(maxFrames, hard / PacketEnvelope.HeaderSize);
        _connectionId = connectionId;
        _endpoint = endpoint;
    }

    /// <summary><c>FINEAGE_NET_OUTBOUND_HARD_BYTES</c>, or <see cref="DefaultHardBytes"/>. Invalid text throws.</summary>
    public static int HardBytesSetting
    {
        get
        {
            string? text = Environment.GetEnvironmentVariable("FINEAGE_NET_OUTBOUND_HARD_BYTES");
            if (string.IsNullOrWhiteSpace(text))
                return DefaultHardBytes;
            if (!int.TryParse(text, out int value) || value < 1)
                throw new InvalidOperationException($"FINEAGE_NET_OUTBOUND_HARD_BYTES='{text}' is not a positive byte count");
            return value;
        }
    }

    public int SoftBytes => _softBytes;
    public int HardBytes => _hardBytes;

    public int QueuedFrames
    {
        get
        {
            lock (_gate)
                return _ordered.Count + _open.Count;
        }
    }

    public int QueuedBytes
    {
        get
        {
            lock (_gate)
                return _orderedBytes + _openBytes;
        }
    }

    /// <summary>Bytes queued plus bytes the pump has taken but not finished writing.</summary>
    public int HeldBytes
    {
        get
        {
            lock (_gate)
                return UsedBytes;
        }
    }

    /// <summary>Frames the pump took out of the mailbox but has not finished writing yet.</summary>
    public int InflightFrames
    {
        get
        {
            lock (_gate)
                return _inflightFrames;
        }
    }

    /// <summary>Nothing queued and nothing in a socket write: the batch is out of this mailbox.</summary>
    public bool IsDrained
    {
        get
        {
            lock (_gate)
                return _ordered.Count == 0 && _open.Count == 0 && _inflightFrames == 0;
        }
    }

    int UsedBytes => _orderedBytes + _openBytes + _inflightBytes;

    int UsedFrames => _ordered.Count + _open.Count + _inflightFrames;

    public void Close()
    {
        lock (_gate)
        {
            _closed = true;
            _inflightFrames = 0;
            _inflightBytes = 0;
        }
    }

    public MailboxAdmit TryAppend(PacketEnvelope envelope) => TryAppend(new MailboxFrame(envelope));

    public MailboxAdmit TryAppend(MailboxFrame frame) => TryAdmitBatch([frame], forceWholeBatch: false);

    public MailboxAdmit TryAppend(PacketEnvelope envelope, bool forceMailboxReliable) =>
        TryAppend(new MailboxFrame(envelope, forceMailboxReliable));

    /// <summary>
    /// Admits <paramref name="envelopes"/> in order without waiting. A dropped visual does not fail the batch.
    /// Returns <see cref="MailboxAdmit.Rejected"/> as soon as a frame that must not be lost does not fit under the
    /// hard limit; the caller closes the connection. Frames admitted before the rejection stay queued, which is
    /// harmless because the connection is closing.
    /// </summary>
    public MailboxAdmit TryAdmitBatch(IReadOnlyList<PacketEnvelope> envelopes, bool forceWholeBatch)
    {
        if (envelopes.Count == 0)
            return MailboxAdmit.Accepted;
        var frames = new MailboxFrame[envelopes.Count];
        for (int i = 0; i < envelopes.Count; i++)
            frames[i] = new MailboxFrame(envelopes[i]);
        return Admit(frames, forceWholeBatch, asSnapshot: false);
    }

    public MailboxAdmit TryAdmitBatch(IReadOnlyList<MailboxFrame> frames, bool forceWholeBatch) =>
        Admit(frames, forceWholeBatch, asSnapshot: false);

    /// <summary>
    /// Knownlist / appearance burst. Every frame is kept verbatim and in order, ahead of later movement: a spawn
    /// burst is never replaced or dropped (that would leave the client without those entities). Over the hard
    /// limit it is <see cref="MailboxAdmit.Rejected"/> and the client is disconnected to resync on re-enter.
    /// </summary>
    public MailboxAdmit TryMergeSnapshot(IReadOnlyList<PacketEnvelope> frames)
    {
        if (frames.Count == 0)
            return MailboxAdmit.Accepted;
        var mailboxFrames = new MailboxFrame[frames.Count];
        for (int i = 0; i < frames.Count; i++)
            mailboxFrames[i] = new MailboxFrame(frames[i]);
        return Admit(mailboxFrames, forceWholeBatch: false, asSnapshot: true);
    }

    MailboxAdmit Admit(IReadOnlyList<MailboxFrame> envelopes, bool forceWholeBatch, bool asSnapshot)
    {
        lock (_gate)
        {
            if (_closed)
                return ClosedOnce();
            if (envelopes.Count == 0)
                return MailboxAdmit.Accepted;

            // Nothing queued and nothing in a socket write: this one burst may exceed the limits.
            bool emptyMailbox = UsedFrames == 0;
            bool burst = forceWholeBatch || emptyMailbox;
            int bytesBefore = UsedBytes;
            int framesBefore = UsedFrames;
            MailboxAdmit result = MailboxAdmit.Accepted;
            if (asSnapshot)
                SealOpen();
            for (int i = 0; i < envelopes.Count; i++)
            {
                MailboxFrame frame = envelopes[i];
                PacketEnvelope envelope = frame.Envelope;
                MailboxAdmit admit = asSnapshot
                    ? AdmitReliable(envelope, burst, barrier: false)
                    : AdmitOne(envelope, burst, frame.ForceMailboxReliable);
                if (admit == MailboxAdmit.Rejected)
                {
                    RecordDepth();
                    return MailboxAdmit.Rejected;
                }

                if (admit == MailboxAdmit.Dropped && envelopes.Count == 1)
                    result = MailboxAdmit.Dropped;
            }

            if (burst && emptyMailbox && result != MailboxAdmit.Rejected)
            {
                int admittedBytes = UsedBytes - bytesBefore;
                int admittedFrames = UsedFrames - framesBefore;
                if (admittedBytes > _hardBytes)
                {
                    _burstSessionBytes = admittedBytes;
                    _burstSessionFrames = admittedFrames;
                    _burstReleasedBytes = 0;
                    _burstReleasedFrames = 0;
                }
            }

            RecordDepth();
            return result;
        }
    }

    /// <summary>
    /// Moves queued frames to <paramref name="destination"/> and counts them as in flight until
    /// <see cref="ReleaseInflight"/> (the socket write finished).
    /// </summary>
    public MailboxTaken Take(List<PacketEnvelope> destination)
    {
        lock (_gate)
        {
            int count = _ordered.Count + _open.Count;
            int bytes = _orderedBytes + _openBytes;
            for (int i = 0; i < _ordered.Count; i++)
                destination.Add(_ordered[i].Envelope);
            for (var node = _openOrder.First; node != null; node = node.Next)
                destination.Add(node.Value.Envelope);

            _ordered.Clear();
            _orderedBytes = 0;
            _visualFrames = 0;
            _open.Clear();
            _openOrder.Clear();
            _openBytes = 0;
            _inflightFrames += count;
            _inflightBytes += bytes;
            RecordDepth();
            return new MailboxTaken(count, bytes);
        }
    }

    /// <summary>The pump finished writing frames previously returned by <see cref="Take"/>.</summary>
    public void ReleaseInflight(int frames, int bytes)
    {
        lock (_gate)
        {
            _inflightFrames = Math.Max(0, _inflightFrames - frames);
            _inflightBytes = Math.Max(0, _inflightBytes - bytes);
            if (_burstSessionBytes > 0)
            {
                _burstReleasedBytes = Math.Min(_burstSessionBytes, _burstReleasedBytes + bytes);
                _burstReleasedFrames = Math.Min(_burstSessionFrames, _burstReleasedFrames + frames);
            }
        }
    }

    MailboxAdmit AdmitOne(PacketEnvelope envelope, bool burst, bool forceMailboxReliable = false)
    {
        if (forceMailboxReliable && OutboundLanePolicy.Classify(envelope.Opcode) == OutboundLane.Visual)
        {
            int size = FrameBytes(envelope);
            SealOpenMoveStateBeforeCombatVisual(envelope.Opcode, envelope.Payload);
            if (!FitsSoft(size))
                ShedVisuals(size, toHard: false);
            if (!burst && !FitsHard(size))
            {
                ShedVisuals(size, toHard: true);
                if (!FitsHard(size))
                {
                    OutboundLaneMetrics.Full(OutboundLane.Visual);
                    NetHostLog.Error(
                        $"connectionId={_connectionId} endpoint={_endpoint} rejected combat-reliable visual opcode={envelope.Opcode} ({size} bytes): " +
                        $"outbound mailbox is above its hard limit after shedding visuals ({Describe()})");
                    return MailboxAdmit.Rejected;
                }
            }

            AppendOrdered(envelope, size, visual: false);
            return MailboxAdmit.Accepted;
        }

        switch (OutboundLanePolicy.Classify(envelope.Opcode))
        {
            case OutboundLane.Movement:
                return Coalesce(envelope, burst);
            case OutboundLane.Visual:
                return AppendVisual(envelope, burst);
            case OutboundLane.Snapshot:
                return AdmitReliable(envelope, burst, barrier: true);
            default:
                return AdmitReliable(envelope, burst, barrier: OutboundOrdering.IsBarrier(envelope.Opcode));
        }
    }

    MailboxAdmit AdmitReliable(PacketEnvelope envelope, bool burst, bool barrier)
    {
        if (barrier)
            SealOpen();

        int size = FrameBytes(envelope);
        if (!FitsSoft(size))
            ShedVisuals(size, toHard: false);
        if (!burst && !FitsHard(size))
        {
            ShedVisuals(size, toHard: true);
            if (!FitsHard(size))
            {
                OutboundLaneMetrics.Full(OutboundLaneOf(envelope.Opcode));
                NetHostLog.Error(
                    $"connectionId={_connectionId} endpoint={_endpoint} rejected reliable opcode={envelope.Opcode} ({size} bytes): " +
                    $"outbound mailbox is above its hard limit after shedding visuals ({Describe()})");
                return MailboxAdmit.Rejected;
            }
        }

        AppendOrdered(envelope, size, visual: false);
        return MailboxAdmit.Accepted;
    }

    MailboxAdmit Coalesce(PacketEnvelope envelope, bool burst)
    {
        if (!TryEntityKey(envelope.Opcode, envelope.Payload, out CoalesceKey key))
            throw new InvalidOperationException(
                $"connectionId={_connectionId} endpoint={_endpoint} movement opcode={envelope.Opcode} payload is {envelope.Payload.Length} bytes; " +
                "a coalesced frame must start with its 12-byte entity key");

        int size;
        if (_open.TryGetValue(key, out LinkedListNode<OpenEntry>? node))
        {
            PacketEnvelope previous = node.Value.Envelope;
            PacketEnvelope latest = envelope;
            if (envelope.Opcode == NetOpcode.StatusUpdate)
            {
                bool olderHasHp = StatusPayloadHasCurHp(previous.Payload);
                bool newerHasHp = StatusPayloadHasCurHp(envelope.Payload);
                if (newerHasHp && !olderHasHp)
                    SealOpenThrough(node);
                else if (!TryMergeStatus(previous, envelope, out latest))
                    SealOpenThrough(node);
                else
                {
                    int oldSize = FrameBytes(previous);
                    size = FrameBytes(latest);
                    _openBytes += size - oldSize;
                    node.Value.Envelope = latest;
                    _openOrder.Remove(node);
                    _openOrder.AddLast(node);
                    OutboundLaneMetrics.Coalesced(OutboundLane.Movement);
                    OutboundLaneMetrics.Shed(OutboundLane.Movement, oldSize);
                    return MailboxAdmit.Accepted;
                }
            }
            else
            {
                int oldSize = FrameBytes(previous);
                size = FrameBytes(latest);
                _openBytes += size - oldSize;
                node.Value.Envelope = latest;
                _openOrder.Remove(node);
                _openOrder.AddLast(node);
                OutboundLaneMetrics.Coalesced(OutboundLane.Movement);
                OutboundLaneMetrics.Shed(OutboundLane.Movement, oldSize);
                return MailboxAdmit.Accepted;
            }
        }

        size = FrameBytes(envelope);
        if (!FitsSoft(size))
            ShedVisuals(size, toHard: false);
        if (!burst && !FitsHard(size))
        {
            ShedVisuals(size, toHard: true);
            if (!FitsHard(size))
            {
                OutboundLaneMetrics.Full(OutboundLane.Movement);
                NetHostLog.Error(
                    $"connectionId={_connectionId} endpoint={_endpoint} rejected movement opcode={envelope.Opcode} entity={key.EntityValue}: " +
                    $"newest state for a new entity does not fit under the hard limit ({Describe()})");
                return MailboxAdmit.Rejected;
            }
        }

        var created = _openOrder.AddLast(new OpenEntry(key, envelope));
        _open[key] = created;
        _openBytes += size;
        return MailboxAdmit.Accepted;
    }

    MailboxAdmit AppendVisual(PacketEnvelope envelope, bool burst)
    {
        int size = FrameBytes(envelope);
        if (!burst && !FitsSoft(size))
        {
            ShedVisuals(size, toHard: false);
            if (!FitsSoft(size))
            {
                OutboundLaneMetrics.Full(OutboundLane.Visual);
                OutboundLaneMetrics.Shed(OutboundLane.Visual, size);
                OutboundLaneMetrics.LogLimited(
                    $"connectionId={_connectionId} endpoint={_endpoint} dropped visual opcode={envelope.Opcode}: mailbox is above its soft limit and holds no older visual to shed ({Describe()})");
                return MailboxAdmit.Dropped;
            }
        }

        SealOpenMoveStateBeforeCombatVisual(envelope.Opcode, envelope.Payload);
        AppendOrdered(envelope, size, visual: true);
        return MailboxAdmit.Accepted;
    }

    /// <summary>Drops queued visual frames, oldest first, until <paramref name="size"/> more bytes fit the limit.</summary>
    void ShedVisuals(int size, bool toHard)
    {
        if (_visualFrames == 0)
            return;

        int limitBytes = toHard ? _hardBytes : _softBytes;
        int limitFrames = toHard ? _hardFrames : _softFrames;
        int excessBytes = UsedBytes + size - limitBytes;
        int excessFrames = UsedFrames + 1 - limitFrames;
        if (excessBytes <= 0 && excessFrames <= 0)
            return;

        int shedFrames = 0;
        int shedBytes = 0;
        int write = 0;
        for (int read = 0; read < _ordered.Count; read++)
        {
            Queued item = _ordered[read];
            if (item.Visual && (shedBytes < excessBytes || shedFrames < excessFrames))
            {
                shedFrames++;
                shedBytes += item.Bytes;
                continue;
            }

            _ordered[write++] = item;
        }

        if (shedFrames == 0)
            return;
        _ordered.RemoveRange(write, _ordered.Count - write);
        _orderedBytes -= shedBytes;
        _visualFrames -= shedFrames;
        OutboundLaneMetrics.Evicted(OutboundLane.Visual, shedFrames);
        OutboundLaneMetrics.Shed(OutboundLane.Visual, shedBytes);
        OutboundLaneMetrics.LogLimited(
            $"connectionId={_connectionId} endpoint={_endpoint} shed {shedFrames} visual frames / {shedBytes} bytes to stay under the {(toHard ? "hard" : "soft")} limit ({Describe()})");
    }

    /// <summary>
    /// A barrier must be observed after the newest coalesced state queued before it. Moves the open movement
    /// frames into the ordered stream; their bytes are already counted, so this never fails.
    /// </summary>
    void SealOpen()
    {
        if (_openOrder.Count == 0)
            return;

        for (var node = _openOrder.First; node != null; node = node.Next)
        {
            PacketEnvelope envelope = node.Value.Envelope;
            _ordered.Add(new Queued(envelope, FrameBytes(envelope), Visual: false));
        }

        _orderedBytes += _openBytes;
        _open.Clear();
        _openOrder.Clear();
        _openBytes = 0;
    }

    void AppendOrdered(PacketEnvelope envelope, int size, bool visual)
    {
        _ordered.Add(new Queued(envelope, size, visual));
        _orderedBytes += size;
        if (visual)
            _visualFrames++;
    }

    bool BurstCreditActive => _burstSessionBytes > 0 && _burstReleasedBytes < _burstSessionBytes;

    int HardByteCeiling => _hardBytes + (BurstCreditActive ? _burstSessionBytes : 0);

    int HardFrameCeiling => _hardFrames + (BurstCreditActive ? _burstSessionFrames : 0);

    bool FitsSoft(int size) => UsedBytes + size <= _softBytes && UsedFrames + 1 <= _softFrames;

    bool FitsHard(int size) => UsedBytes + size <= HardByteCeiling && UsedFrames + 1 <= HardFrameCeiling;

    string Describe() =>
        $"held={UsedBytes} bytes / {UsedFrames} frames (in flight {_inflightBytes} bytes), soft={_softBytes} bytes, hard={_hardBytes} bytes";

    static OutboundLane OutboundLaneOf(ushort opcode) => OutboundLanePolicy.Classify(opcode);

    bool TryMergeStatus(PacketEnvelope previous, PacketEnvelope latest, out PacketEnvelope merged)
    {
        StatusUpdateNetMsg older = NetCodec.DecodeStatusUpdate(previous.Payload);
        StatusUpdateNetMsg newer = NetCodec.DecodeStatusUpdate(latest.Payload);
        int subjectId = (int)(uint)newer.EntityValue;
        if (!StatusUpdateMerge.TryMerge(ToProtocol(older, subjectId), ToProtocol(newer, subjectId), authoritativeBeforeLatest: null,
                out StatusUpdateMsg protocolMerged))
        {
            merged = default!;
            return false;
        }

        byte[] payload = NetCodec.EncodeStatusUpdate(FromProtocol(protocolMerged, newer.EntityValue, newer.EntityGeneration));
        merged = new PacketEnvelope
        {
            Major = latest.Major,
            Minor = latest.Minor,
            Opcode = latest.Opcode,
            Flags = latest.Flags,
            RequestSequence = latest.RequestSequence,
            Payload = payload,
            // Queue age is measured from the oldest state this frame carries.
            MailboxQueuedAtTimestamp = previous.MailboxQueuedAtTimestamp > 0 && latest.MailboxQueuedAtTimestamp > 0
                ? Math.Min(previous.MailboxQueuedAtTimestamp, latest.MailboxQueuedAtTimestamp)
                : Math.Max(previous.MailboxQueuedAtTimestamp, latest.MailboxQueuedAtTimestamp),
            FanoutEnqueuedAtTimestamp = previous.FanoutEnqueuedAtTimestamp > 0 && latest.FanoutEnqueuedAtTimestamp > 0
                ? Math.Min(previous.FanoutEnqueuedAtTimestamp, latest.FanoutEnqueuedAtTimestamp)
                : Math.Max(previous.FanoutEnqueuedAtTimestamp, latest.FanoutEnqueuedAtTimestamp)
        };
        return true;
    }

    void SealOpenThrough(LinkedListNode<OpenEntry> through)
    {
        var seal = new List<LinkedListNode<OpenEntry>>();
        for (LinkedListNode<OpenEntry>? node = _openOrder.First; node != null; node = node.Next)
        {
            seal.Add(node);
            if (node == through)
                break;
        }

        foreach (LinkedListNode<OpenEntry> node in seal)
            SealOpenEntry(node);
    }

    void SealOpenEntry(LinkedListNode<OpenEntry> node)
    {
        PacketEnvelope envelope = node.Value.Envelope;
        int size = FrameBytes(envelope);
        _ordered.Add(new Queued(envelope, size, Visual: false));
        _orderedBytes += size;
        _openBytes -= size;
        _open.Remove(node.Value.Key);
        _openOrder.Remove(node);
    }

    /// <summary>Flush coalesced <see cref="NetOpcode.MoveState"/> for combat participants before the visual frame.</summary>
    void SealOpenMoveStateBeforeCombatVisual(ushort opcode, byte[] payload)
    {
        if (!OutboundMoveStateBarriers.RequiresMoveStateBarrier(opcode))
            return;
        if (_openOrder.Count == 0)
            return;
        if (!OutboundMoveStateBarriers.TryParticipants(opcode, payload, out OutboundMoveStateBarriers.MoveStateParticipants participants)
            || participants.IsEmpty)
            return;

        for (LinkedListNode<OpenEntry>? node = _openOrder.First; node != null;)
        {
            LinkedListNode<OpenEntry>? next = node.Next;
            CoalesceKey key = node.Value.Key;
            if (key.Opcode == NetOpcode.MoveState && participants.ContainsMoveState(key.EntityValue, key.EntityGeneration))
                SealOpenEntry(node);
            node = next;
        }
    }

    static bool StatusPayloadHasCurHp(byte[] payload)
    {
        StatusUpdateNetMsg net = NetCodec.DecodeStatusUpdate(payload);
        return StatusUpdateMerge.TryGetCurHp(ToProtocol(net, (int)(uint)net.EntityValue), out _);
    }

    static StatusUpdateMsg ToProtocol(StatusUpdateNetMsg net, int objectId) => new()
    {
        ObjectId = objectId,
        AttributeIds = net.AttributeIds ?? [],
        Values = net.Values ?? [],
        HpIsSkillCost = net.HpIsSkillCost
    };

    static StatusUpdateNetMsg FromProtocol(StatusUpdateMsg msg, ulong entityValue, uint entityGeneration) => new()
    {
        EntityValue = entityValue,
        EntityGeneration = entityGeneration,
        AttributeIds = msg.AttributeIds,
        Values = msg.Values,
        HpIsSkillCost = msg.HpIsSkillCost
    };

    MailboxAdmit ClosedOnce()
    {
        if (!_loggedClosed)
        {
            _loggedClosed = true;
            NetHostLog.Error(
                $"connectionId={_connectionId} endpoint={_endpoint} rejected outbound frame: mailbox is closed");
        }

        return MailboxAdmit.Closed;
    }

    void RecordDepth()
    {
        var endpoint = new KeyValuePair<string, object?>("endpoint", _endpoint);
        FineageTelemetry.OutboundQueueFrames.Record(_ordered.Count + _open.Count, endpoint);
        FineageTelemetry.OutboundQueueBytes.Record(_orderedBytes + _openBytes, endpoint);
    }

    static int FrameBytes(PacketEnvelope envelope) => PacketEnvelope.HeaderSize + envelope.Payload.Length;

    /// <summary>
    /// Entity a coalesced frame describes. Codec frames start with the 12-byte entity key (u64 value, u32
    /// generation); <c>AbnormalStatusUpdate</c> starts with an i32 object id and carries the full effect list,
    /// so its newest frame replaces the pending one.
    /// </summary>
    static bool TryEntityKey(ushort opcode, byte[] payload, out CoalesceKey key)
    {
        key = default;
        ReadOnlySpan<byte> span = payload;
        if (opcode == NetOpcode.AbnormalStatusUpdate)
        {
            if (payload.Length < 4)
                return false;
            key = new CoalesceKey(opcode, BinaryPrimitives.ReadUInt32LittleEndian(span), 0);
            return true;
        }

        if (payload.Length < 12)
            return false;
        ulong entity = BinaryPrimitives.ReadUInt64LittleEndian(span);
        uint generation = BinaryPrimitives.ReadUInt32LittleEndian(span[8..]);
        key = new CoalesceKey(opcode, entity, generation);
        return true;
    }
}
