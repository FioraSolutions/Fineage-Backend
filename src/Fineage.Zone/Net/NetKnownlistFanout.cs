using System.Buffers;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Zone.World;

namespace Fineage.Zone.Net;

/// <summary>
/// AOI knownlist spawn/despawn fanout for enter-move / revive / bypass (#353 B2b).
/// Extracted from <see cref="NetZoneServer"/> so handlers share one implementer.
/// </summary>
sealed class NetKnownlistFanout
{
    const int FramesPerEnter = 2 + 2 * NetEnterWorldProjector.MaxPresenceFollowUps;
    const int FramesPerLeave = 2;

    static readonly List<NetFrame> NoDiff = new(0);

    readonly ZoneWorld _world;
    readonly EntityIdMap _ids;
    readonly NetPresenceHub _presence;
    readonly Func<ZoneEntity, int> _playerSpawnPAtkSpd;
    readonly Func<ZoneEntity, int> _playerSpawnMAtkSpd;

    public NetKnownlistFanout(
        ZoneWorld world,
        EntityIdMap ids,
        NetPresenceHub presence,
        Func<ZoneEntity, int> playerSpawnPAtkSpd,
        Func<ZoneEntity, int> playerSpawnMAtkSpd)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _ids = ids ?? throw new ArgumentNullException(nameof(ids));
        _presence = presence ?? throw new ArgumentNullException(nameof(presence));
        _playerSpawnPAtkSpd = playerSpawnPAtkSpd ?? throw new ArgumentNullException(nameof(playerSpawnPAtkSpd));
        _playerSpawnMAtkSpd = playerSpawnMAtkSpd ?? throw new ArgumentNullException(nameof(playerSpawnMAtkSpd));
    }

    EntityId WireId(ZoneEntity entity) => EntityWireRefs.FromEntity(entity);

    EntityId WireId(int objectId)
    {
        if (_world.TryGetEntityById(objectId, out var entity) && entity.WireGeneration != 0)
            return EntityWireRefs.FromEntity(entity);
        return _ids.ToEntityId(objectId);
    }

    EntityId WireIdFromCaptured(int objectId, uint generation) =>
        EntityWireEncodeGuard.ShouldDrop(generation, "EntityDespawn", objectId)
            ? default
            : EntityId.FromObjectId(objectId, generation);

    /// <summary>EntitySpawn frames emitted at the last knownlist diff send (tests).</summary>
    internal int LastSpawnCount { get; private set; }

    /// <summary>
    /// On the simulation thread: encode despawn and spawn frames before hand-off; <see cref="PreparedFanout.Send"/> only
    /// delivers the prepared snapshot (safe on the fan-out dispatcher).
    /// </summary>
    public PreparedFanout PrepareKnownlistDiff(
        int selfObjectId,
        IReadOnlyList<int> added,
        IReadOnlyList<KnownlistRemoval> removed)
    {
        var frames = new PreparedFrames(_presence);
        var removedSet = new HashSet<int>(removed.Select(r => r.ObjectId));
        var addedIds = added as int[] ?? added.ToArray();
        var audience = BuildAudience(selfObjectId, addedIds, removed);

        LastSpawnCount = 0;
        AppendDespawnPrepared(frames, audience, selfObjectId, addedIds.Length, removed);
        AppendEnterPrepared(frames, audience, selfObjectId, addedIds, removedSet);

        return new PreparedFanout(
            () => frames.Send(),
            AudienceIds(audience));
    }

    /// <summary>
    /// Synchronous encoding of the full knownlist diff into <see cref="NetFrame"/> rows (tests).
    /// </summary>
    internal List<NetFrame> EncodeKnownlistDiffNetFrames(
        int selfObjectId,
        IReadOnlyList<int> added,
        IReadOnlyList<KnownlistRemoval> removed)
    {
        LastSpawnCount = 0;
        var frames = new List<NetFrame>();
        var removedSet = new HashSet<int>(removed.Select(r => r.ObjectId));
        var addedIds = added as int[] ?? added.ToArray();
        var audience = new HashSet<int>();
        AppendDespawnNetFrames(frames, audience, selfObjectId, removed);
        AppendEnterNetFrames(frames, audience, selfObjectId, addedIds, removedSet);
        return frames;
    }

    /// <summary>
    /// On the simulation thread: the spawn and despawn frames for a knownlist change from <paramref name="before"/> to
    /// <paramref name="after"/>. Used by tests that inspect raw <see cref="NetFrame"/> rows.
    /// </summary>
    public List<NetFrame> PlanDiff(ZoneSession zoneSession, EntityId self, HashSet<int> before, HashSet<int> after)
    {
        _ = self;
        if (before.Count == after.Count)
        {
            bool same = true;
            foreach (int id in before)
            {
                if (!after.Contains(id))
                {
                    same = false;
                    break;
                }
            }

            if (same)
                return NoDiff;
        }

        int beforeCount = before.Count;
        int afterCount = after.Count;
        int[] beforeBuf = ArrayPool<int>.Shared.Rent(beforeCount);
        int[] afterBuf = ArrayPool<int>.Shared.Rent(afterCount);
        NetFrame[]? frameBuf = null;
        int written = 0;
        int frameLimit = 0;
        try
        {
            Fill(before, beforeBuf.AsSpan(0, beforeCount));
            Fill(after, afterBuf.AsSpan(0, afterCount));
            if (beforeCount > 1)
                beforeBuf.AsSpan(0, beforeCount).Sort();
            if (afterCount > 1)
                afterBuf.AsSpan(0, afterCount).Sort();

            ReadOnlySpan<int> beforeIds = beforeBuf.AsSpan(0, beforeCount);
            ReadOnlySpan<int> afterIds = afterBuf.AsSpan(0, afterCount);
            CountDiff(beforeIds, afterIds, out int entered, out int left);
            if (entered == 0 && left == 0)
                return NoDiff;

            var added = new List<int>(entered);
            var removedIds = new List<int>(left);
            MergeDiffLists(beforeIds, afterIds, added, removedIds);
            var removed = KnownlistRemoval.Capture(_world, removedIds);

            frameLimit = entered * FramesPerEnter + left * FramesPerLeave;
            frameBuf = ArrayPool<NetFrame>.Shared.Rent(frameLimit);
            var staged = frameBuf.AsSpan(0, frameLimit);
            var audience = new HashSet<int>();
            written = AppendDespawnNetFramesSpan(staged, 0, audience, zoneSession.ObjectId, removed);
            written = AppendEnterNetFramesSpan(
                staged,
                written,
                audience,
                zoneSession.ObjectId,
                added,
                new HashSet<int>(removedIds));
            if (written == 0)
                return NoDiff;

            var frames = new List<NetFrame>(written);
            for (int i = 0; i < written; i++)
                frames.Add(staged[i]);
            return frames;
        }
        finally
        {
            if (frameBuf != null)
            {
                frameBuf.AsSpan(0, Math.Min(frameLimit, frameBuf.Length)).Clear();
                ArrayPool<NetFrame>.Shared.Return(frameBuf);
            }

            ArrayPool<int>.Shared.Return(beforeBuf);
            ArrayPool<int>.Shared.Return(afterBuf);
        }
    }

    public Task SendAsync(NetConnection conn, IEnumerable<NetFrame> frames, CancellationToken ct) =>
        NetFrame.SendAsync(conn, _presence, frames, ct);

    internal static void DiffSets(HashSet<int> before, HashSet<int> after, out List<int> added, out List<int> removed)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        added = [];
        removed = [];
        foreach (int id in after)
            if (!before.Contains(id))
                added.Add(id);
        foreach (int id in before)
            if (!after.Contains(id))
                removed.Add(id);
        added.Sort();
        removed.Sort();
    }

    HashSet<int> BuildAudience(int selfObjectId, IReadOnlyList<int> added, IReadOnlyList<KnownlistRemoval> removed)
    {
        var audience = new HashSet<int> { selfObjectId };
        foreach (var rem in removed)
        {
            if (_world.TryGetLivePlayerById(rem.ObjectId, out _))
                audience.Add(rem.ObjectId);
        }

        foreach (int id in added)
        {
            if (!_world.TryGetEntityById(id, out var seen))
                continue;
            if (seen.Kind == ZoneEntityKind.Player && seen.Session is { InWorld: true })
                audience.Add(id);
        }

        return audience;
    }

    static int[] AudienceIds(HashSet<int> audience)
    {
        int[] audienceIds = [.. audience];
        if (audienceIds.Length > 1)
            Array.Sort(audienceIds, 1, audienceIds.Length - 1);
        return audienceIds;
    }

    void AppendDespawnPrepared(
        PreparedFrames frames,
        HashSet<int> audience,
        int selfObjectId,
        int enteredCount,
        IReadOnlyList<KnownlistRemoval> removed)
    {
        _ = audience;
        if (removed.Count == 0)
            return;

        if (Fineage.Zone.Combat.CombatTrace.Enabled)
            Fineage.Zone.Combat.CombatTrace.Write("aoi.forget",
                ("self", selfObjectId), ("left", removed.Count), ("entered", enteredCount), ("path", "knownlist-diff"),
                ("ids", string.Join(',', removed.Select(r => r.ObjectId).Take(16))));

        if (!TryEncodeDespawnSelf(selfObjectId, out byte[]? despawnSelf))
            despawnSelf = null;

        foreach (var rem in removed)
        {
            var forgotten = WireIdFromCaptured(rem.ObjectId, rem.WireGeneration);
            if (forgotten.Generation == 0)
                continue;
            frames.Critical(selfObjectId, NetOpcode.EntityDespawn, NetCodec.EncodeEntityDespawn(new EntityDespawnMsg
            {
                EntityValue = forgotten.Value,
                EntityGeneration = forgotten.Generation
            }));
            if (despawnSelf != null && _world.TryGetLivePlayerById(rem.ObjectId, out _))
                frames.Critical(rem.ObjectId, NetOpcode.EntityDespawn, despawnSelf);
        }
    }

    static void Add(Span<NetFrame> dest, ref int count, NetFrame frame)
    {
        if ((uint)count >= (uint)dest.Length)
            throw new InvalidOperationException($"knownlist diff emitted more than {dest.Length} frames");
        dest[count++] = frame;
    }

    int AppendDespawnNetFramesSpan(
        Span<NetFrame> dest,
        int count,
        HashSet<int> audience,
        int selfObjectId,
        IReadOnlyList<KnownlistRemoval> removed)
    {
        _ = audience;
        if (removed.Count == 0)
            return count;
        if (!TryEncodeDespawnSelf(selfObjectId, out byte[]? despawnSelf))
            despawnSelf = null;

        foreach (var rem in removed)
        {
            var forgotten = WireIdFromCaptured(rem.ObjectId, rem.WireGeneration);
            if (forgotten.Generation == 0)
                continue;
            Add(dest, ref count, NetFrame.ToSelf(NetOpcode.EntityDespawn, NetCodec.EncodeEntityDespawn(new EntityDespawnMsg
            {
                EntityValue = forgotten.Value,
                EntityGeneration = forgotten.Generation
            })));
            if (despawnSelf != null && _world.TryGetLivePlayerById(rem.ObjectId, out _))
                Add(dest, ref count, new NetFrame(rem.ObjectId, NetOpcode.EntityDespawn, despawnSelf));
        }

        return count;
    }

    int AppendEnterNetFramesSpan(
        Span<NetFrame> dest,
        int count,
        HashSet<int> audience,
        int selfObjectId,
        IReadOnlyList<int> addedIds,
        HashSet<int> removedSet)
    {
        if (!_world.TryGetEntityById(selfObjectId, out var selfEntity))
            return count;

        var self = WireId(selfEntity);
        byte[]? selfSpawn = null;
        IReadOnlyList<(ushort Opcode, byte[] Payload)>? selfFollowUps = null;
        foreach (int id in addedIds)
        {
            count = AppendEnterToSpan(
                dest,
                count,
                audience,
                selfObjectId,
                selfEntity,
                self,
                id,
                removedSet,
                ref selfSpawn,
                ref selfFollowUps);
        }

        return count;
    }

    int AppendEnterToSpan(
        Span<NetFrame> dest,
        int count,
        HashSet<int> audience,
        int selfObjectId,
        ZoneEntity selfEntity,
        EntityId self,
        int id,
        HashSet<int> removedSet,
        ref byte[]? selfSpawn,
        ref IReadOnlyList<(ushort Opcode, byte[] Payload)>? selfFollowUps)
    {
        if (!_world.TryGetEntityById(id, out var seen))
            return count;

        var otherId = WireId(seen);
        if (seen.Kind == ZoneEntityKind.GroundItem)
        {
            Add(dest, ref count, NetFrame.ToSelf(NetOpcode.DropItem, NetCodec.EncodeDropItem(new DropItemNetMsg
            {
                DropperObjectId = 0,
                EntityValue = otherId.Value,
                EntityGeneration = otherId.Generation,
                ItemId = seen.GroundItemId,
                X = seen.X,
                Y = seen.Y,
                Z = seen.Z,
                Stackable = seen.GroundStackable,
                Count = seen.GroundCount
            })));
            return count;
        }

        Add(dest, ref count, NetFrame.ToSelf(NetOpcode.EntitySpawn, NetCodec.EncodeEntitySpawn(
            NetEnterWorldProjector.BuildPresenceSpawn(seen, otherId, _playerSpawnPAtkSpd(seen), _playerSpawnMAtkSpd(seen)))));
        count = AppendPresenceFollowUpsSpan(dest, count, 0, seen, otherId);
        if (_world.SpawnRelationFrame(seen, selfEntity) is { } seenRelation)
            Add(dest, ref count, NetFrame.ToSelf(NetOpcode.RelationChanged, seenRelation));
        if (seen.Kind == ZoneEntityKind.Player && seen.Session is { InWorld: true })
        {
            audience.Add(id);
            selfSpawn ??= NetCodec.EncodeEntitySpawn(NetEnterWorldProjector.BuildRemoteSpawn(
                selfEntity, self, _playerSpawnPAtkSpd(selfEntity), _playerSpawnMAtkSpd(selfEntity)));
            Add(dest, ref count, new NetFrame(id, NetOpcode.EntitySpawn, selfSpawn));
            if (selfFollowUps == null)
            {
                selfFollowUps = MaterializePresenceFollowUps(selfEntity, self);
            }

            foreach (var (opcode, payload) in selfFollowUps)
                Add(dest, ref count, new NetFrame(id, opcode, payload));
            if (_world.SpawnRelationFrame(selfEntity, seen) is { } selfRelation)
                Add(dest, ref count, new NetFrame(id, NetOpcode.RelationChanged, selfRelation));
        }

        return count;
    }

    int AppendPresenceFollowUpsSpan(Span<NetFrame> dest, int count, int peerObjectId, ZoneEntity entity, EntityId id)
    {
        var rented = ArrayPool<PresenceWireSlot>.Shared.Rent(NetEnterWorldProjector.MaxPresenceFollowUps);
        try
        {
            int followUps = NetEnterWorldProjector.WritePresenceFollowUps(
                rented.AsSpan(0, NetEnterWorldProjector.MaxPresenceFollowUps), entity, id, _world);
            for (int i = 0; i < followUps; i++)
            {
                byte[] payload = EnterWire.EncodePresence(rented[i]);
                Add(dest, ref count, peerObjectId == 0
                    ? NetFrame.ToSelf(rented[i].Opcode, payload)
                    : new NetFrame(peerObjectId, rented[i].Opcode, payload));
            }

            return count;
        }
        finally
        {
            rented.AsSpan(0, NetEnterWorldProjector.MaxPresenceFollowUps).Clear();
            ArrayPool<PresenceWireSlot>.Shared.Return(rented);
        }
    }

    List<(ushort Opcode, byte[] Payload)> MaterializePresenceFollowUps(ZoneEntity entity, EntityId id)
    {
        var rented = ArrayPool<PresenceWireSlot>.Shared.Rent(NetEnterWorldProjector.MaxPresenceFollowUps);
        try
        {
            int followUps = NetEnterWorldProjector.WritePresenceFollowUps(
                rented.AsSpan(0, NetEnterWorldProjector.MaxPresenceFollowUps), entity, id, _world);
            var encoded = new List<(ushort Opcode, byte[] Payload)>(followUps);
            for (int i = 0; i < followUps; i++)
                encoded.Add((rented[i].Opcode, EnterWire.EncodePresence(rented[i])));
            return encoded;
        }
        finally
        {
            rented.AsSpan(0, NetEnterWorldProjector.MaxPresenceFollowUps).Clear();
            ArrayPool<PresenceWireSlot>.Shared.Return(rented);
        }
    }

    void AppendDespawnNetFrames(List<NetFrame> dest, HashSet<int> audience, int selfObjectId, IReadOnlyList<KnownlistRemoval> removed)
    {
        _ = audience;
        if (removed.Count == 0)
            return;
        if (!TryEncodeDespawnSelf(selfObjectId, out byte[]? despawnSelf))
            despawnSelf = null;

        foreach (var rem in removed)
        {
            var forgotten = WireIdFromCaptured(rem.ObjectId, rem.WireGeneration);
            if (forgotten.Generation == 0)
                continue;
            dest.Add(NetFrame.ToSelf(NetOpcode.EntityDespawn, NetCodec.EncodeEntityDespawn(new EntityDespawnMsg
            {
                EntityValue = forgotten.Value,
                EntityGeneration = forgotten.Generation
            })));
            if (despawnSelf != null && _world.TryGetLivePlayerById(rem.ObjectId, out _))
                dest.Add(new NetFrame(rem.ObjectId, NetOpcode.EntityDespawn, despawnSelf));
        }
    }

    bool TryEncodeDespawnSelf(int selfObjectId, out byte[] payload)
    {
        payload = [];
        if (!_world.TryGetEntityById(selfObjectId, out var selfEntity) || selfEntity.WireGeneration == 0)
        {
            ZoneLog.Error($"knownlist despawnSelf missing wire generation objectId={selfObjectId}");
            return false;
        }

        var self = WireIdFromCaptured(selfObjectId, selfEntity.WireGeneration);
        if (self.Generation == 0)
            return false;

        payload = NetCodec.EncodeEntityDespawn(new EntityDespawnMsg
        {
            EntityValue = self.Value,
            EntityGeneration = self.Generation
        });
        return true;
    }

    void AppendEnterPrepared(
        PreparedFrames frames,
        HashSet<int> audience,
        int selfObjectId,
        IReadOnlyList<int> addedIds,
        HashSet<int> removedSet)
    {
        if (!_world.TryGetEntityById(selfObjectId, out var selfEntity))
        {
            ZoneLog.Warn($"knownlist diff drain skip spawns self={selfObjectId}: observer no longer in world");
            return;
        }

        var self = WireId(selfEntity);
        byte[]? selfSpawn = null;
        IReadOnlyList<(ushort Opcode, byte[] Payload)>? selfFollowUps = null;
        foreach (int id in addedIds)
            AppendEnterCore(
                onSelf: pair => frames.Critical(selfObjectId, pair.Opcode, pair.Payload),
                onPeer: (peerId, opcode, payload) => frames.Critical(peerId, opcode, payload),
                onDrop: payload => frames.Normal(selfObjectId, NetOpcode.DropItem, payload),
                audience,
                selfObjectId,
                selfEntity,
                self,
                id,
                removedSet,
                ref selfSpawn,
                ref selfFollowUps);
    }

    void AppendEnterNetFrames(
        List<NetFrame> dest,
        HashSet<int> audience,
        int selfObjectId,
        IReadOnlyList<int> addedIds,
        HashSet<int> removedSet)
    {
        if (!_world.TryGetEntityById(selfObjectId, out var selfEntity))
            return;

        var self = WireId(selfEntity);
        byte[]? selfSpawn = null;
        IReadOnlyList<(ushort Opcode, byte[] Payload)>? selfFollowUps = null;
        foreach (int id in addedIds)
        {
            AppendEnterCore(
                onSelf: pair =>
                {
                    var (opcode, payload) = pair;
                    dest.Add(NetFrame.ToSelf(opcode, payload));
                },
                onPeer: (peerId, opcode, payload) => dest.Add(new NetFrame(peerId, opcode, payload)),
                onDrop: payload => dest.Add(NetFrame.ToSelf(NetOpcode.DropItem, payload)),
                audience,
                selfObjectId,
                selfEntity,
                self,
                id,
                removedSet,
                ref selfSpawn,
                ref selfFollowUps);
        }
    }

    void AppendEnterCore(
        Action<(ushort Opcode, byte[] Payload)> onSelf,
        Action<int, ushort, byte[]> onPeer,
        Action<byte[]> onDrop,
        HashSet<int> audience,
        int selfObjectId,
        ZoneEntity selfEntity,
        EntityId self,
        int id,
        HashSet<int> removedSet,
        ref byte[]? selfSpawn,
        ref IReadOnlyList<(ushort Opcode, byte[] Payload)>? selfFollowUps)
    {
        if (!_world.TryGetEntityById(id, out var seen))
        {
            ZoneLog.Warn($"knownlist diff skip spawn object {id}: entity not in world during prepare");
            return;
        }

        var otherId = WireId(seen);
        if (seen.Kind == ZoneEntityKind.GroundItem)
        {
            onDrop(NetCodec.EncodeDropItem(new DropItemNetMsg
            {
                DropperObjectId = 0,
                EntityValue = otherId.Value,
                EntityGeneration = otherId.Generation,
                ItemId = seen.GroundItemId,
                X = seen.X,
                Y = seen.Y,
                Z = seen.Z,
                Stackable = seen.GroundStackable,
                Count = seen.GroundCount
            }));
            return;
        }

        LastSpawnCount++;
        onSelf((NetOpcode.EntitySpawn,
            NetCodec.EncodeEntitySpawn(NetEnterWorldProjector.BuildPresenceSpawn(
                seen, otherId, _playerSpawnPAtkSpd(seen), _playerSpawnMAtkSpd(seen)))));
        foreach (var follow in NetEnterWorldProjector.BuildPresenceFollowUps(seen, otherId, _world))
            onSelf(follow);
        if (_world.SpawnRelationFrame(seen, selfEntity) is { } seenRelation)
            onSelf((NetOpcode.RelationChanged, seenRelation));
        if (seen.Kind == ZoneEntityKind.Player && seen.Session is { InWorld: true })
        {
            audience.Add(id);
            selfSpawn ??= NetCodec.EncodeEntitySpawn(NetEnterWorldProjector.BuildRemoteSpawn(
                selfEntity, self, _playerSpawnPAtkSpd(selfEntity), _playerSpawnMAtkSpd(selfEntity)));
            onPeer(id, NetOpcode.EntitySpawn, selfSpawn);
            selfFollowUps ??= MaterializePresenceFollowUps(selfEntity, self);
            foreach (var (opcode, payload) in selfFollowUps)
                onPeer(id, opcode, payload);
            if (_world.SpawnRelationFrame(selfEntity, seen) is { } selfRelation)
                onPeer(id, NetOpcode.RelationChanged, selfRelation);
        }
    }

    static void MergeDiffLists(ReadOnlySpan<int> before, ReadOnlySpan<int> after, List<int> added, List<int> removed)
    {
        int i = 0;
        int j = 0;
        while (i < before.Length && j < after.Length)
        {
            int b = before[i];
            int a = after[j];
            if (b == a)
            {
                i++;
                j++;
            }
            else if (b < a)
            {
                removed.Add(b);
                i++;
            }
            else
            {
                added.Add(a);
                j++;
            }
        }

        while (i < before.Length)
            removed.Add(before[i++]);
        while (j < after.Length)
            added.Add(after[j++]);
    }

    static void Fill(HashSet<int> source, Span<int> dest)
    {
        int i = 0;
        foreach (int id in source)
        {
            if ((uint)i >= (uint)dest.Length)
                throw new InvalidOperationException(
                    $"knownlist snapshot grew past {dest.Length} ids while planning the diff");
            dest[i++] = id;
        }

        if (i != dest.Length)
            throw new InvalidOperationException(
                $"knownlist snapshot contained {i} ids, expected {dest.Length}");
    }

    static void CountDiff(ReadOnlySpan<int> before, ReadOnlySpan<int> after, out int entered, out int left)
    {
        entered = 0;
        left = 0;
        int i = 0;
        int j = 0;
        while (i < before.Length && j < after.Length)
        {
            int b = before[i];
            int a = after[j];
            if (b == a)
            {
                i++;
                j++;
            }
            else if (b < a)
            {
                left++;
                i++;
            }
            else
            {
                entered++;
                j++;
            }
        }

        left += before.Length - i;
        entered += after.Length - j;
    }
}