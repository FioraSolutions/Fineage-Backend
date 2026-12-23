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

    /// <summary>EntitySpawn frames emitted at the last <see cref="PrepareKnownlistDiff"/> (tests).</summary>
    internal int LastSpawnCount { get; private set; }

    /// <summary>
    /// On the simulation thread: encode every knownlist diff frame and return a send that only delivers pre-encoded payloads.
    /// </summary>
    public PreparedFanout PrepareKnownlistDiff(int selfObjectId, IReadOnlyList<int> added, IReadOnlyList<int> removed)
    {
        LastSpawnCount = 0;
        var frames = new PreparedFrames(_presence);
        var audience = new HashSet<int> { selfObjectId };
        var removedSet = new HashSet<int>(removed);
        var addedIds = added as int[] ?? added.ToArray();

        if (removed.Count > 0)
        {
            if (Fineage.Zone.Combat.CombatTrace.Enabled)
                Fineage.Zone.Combat.CombatTrace.Write("aoi.forget",
                    ("self", selfObjectId), ("left", removed.Count), ("entered", added.Count), ("path", "knownlist-diff"),
                    ("ids", string.Join(',', removed.Take(16))));
            var self = _ids.AllocateOrGet(selfObjectId);
            var despawnSelf = NetCodec.EncodeEntityDespawn(new EntityDespawnMsg
            {
                EntityValue = self.Value,
                EntityGeneration = self.Generation
            });
            foreach (int id in removed)
            {
                var forgotten = _ids.AllocateOrGet(id);
                frames.Critical(selfObjectId, NetOpcode.EntityDespawn, NetCodec.EncodeEntityDespawn(new EntityDespawnMsg
                {
                    EntityValue = forgotten.Value,
                    EntityGeneration = forgotten.Generation
                }));
                if (_world.TryGetLivePlayerById(id, out _))
                {
                    audience.Add(id);
                    frames.Critical(id, NetOpcode.EntityDespawn, despawnSelf);
                }
            }
        }

        if (!_world.TryGetEntityById(selfObjectId, out var selfEntity))
        {
            ZoneLog.Warn($"knownlist diff drain skip spawns self={selfObjectId}: observer no longer in world");
        }
        else
        {
            var self = _ids.AllocateOrGet(selfObjectId);
            foreach (int id in addedIds)
            {
                if (removedSet.Contains(id))
                {
                    ZoneLog.Warn($"knownlist diff skip spawn object {id}: despawned same tick as add");
                    continue;
                }

                if (!_world.TryGetEntityById(id, out var seen))
                {
                    ZoneLog.Warn($"knownlist diff skip spawn object {id}: entity no longer in world at drain");
                    continue;
                }

                EmitEnter(frames, audience, selfObjectId, selfEntity, self, id, seen);
            }
        }

        int[] audienceIds = [.. audience];
        if (audienceIds.Length > 1)
            Array.Sort(audienceIds, 1, audienceIds.Length - 1);
        return new PreparedFanout(frames.Send, audienceIds);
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
            var removed = new List<int>(left);
            MergeDiffLists(beforeIds, afterIds, added, removed);
            var frames = BuildNetFramesForTests(zoneSession.ObjectId, added, removed);
            return frames.Count == 0 ? NoDiff : frames;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(beforeBuf);
            ArrayPool<int>.Shared.Return(afterBuf);
        }
    }

    internal List<NetFrame> BuildNetFramesForTests(int selfObjectId, IReadOnlyList<int> added, IReadOnlyList<int> removed)
    {
        var frames = new List<NetFrame>();
        AppendLeavesAsNetFrames(frames, selfObjectId, removed);
        if (_world.TryGetEntityById(selfObjectId, out var selfEntity))
        {
            var selfId = _ids.AllocateOrGet(selfObjectId);
            var removedSet = new HashSet<int>(removed);
            foreach (int id in added)
            {
                if (removedSet.Contains(id) || !_world.TryGetEntityById(id, out var seen))
                    continue;
                AppendEnterAsNetFrames(frames, selfObjectId, selfEntity, selfId, id, seen);
            }
        }

        return frames;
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

    void EmitEnter(
        PreparedFrames frames,
        HashSet<int> audience,
        int selfObjectId,
        ZoneEntity selfEntity,
        EntityId self,
        int id,
        ZoneEntity seen)
    {
        var otherId = _ids.AllocateOrGet(id);
        if (seen.Kind == ZoneEntityKind.GroundItem)
        {
            frames.Normal(selfObjectId, NetOpcode.DropItem, NetCodec.EncodeDropItem(new DropItemNetMsg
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
        frames.Critical(selfObjectId, NetOpcode.EntitySpawn,
            NetCodec.EncodeEntitySpawn(NetEnterWorldProjector.BuildPresenceSpawn(seen, otherId, _playerSpawnPAtkSpd(seen), _playerSpawnMAtkSpd(seen))));
        foreach (var (opcode, payload) in NetEnterWorldProjector.BuildPresenceFollowUps(seen, otherId, _world))
            frames.Critical(selfObjectId, opcode, payload);
        if (_world.SpawnRelationFrame(seen, selfEntity) is { } seenRelation)
            frames.Critical(selfObjectId, NetOpcode.RelationChanged, seenRelation);
        if (seen.Kind == ZoneEntityKind.Player && seen.Session is { InWorld: true })
        {
            audience.Add(id);
            frames.Critical(id, NetOpcode.EntitySpawn,
                NetCodec.EncodeEntitySpawn(NetEnterWorldProjector.BuildRemoteSpawn(selfEntity, self, _playerSpawnPAtkSpd(selfEntity), _playerSpawnMAtkSpd(selfEntity))));
            foreach (var (opcode, payload) in NetEnterWorldProjector.BuildPresenceFollowUps(selfEntity, self, _world))
                frames.Critical(id, opcode, payload);
            if (_world.SpawnRelationFrame(selfEntity, seen) is { } selfRelation)
                frames.Critical(id, NetOpcode.RelationChanged, selfRelation);
        }
    }

    void AppendLeavesAsNetFrames(List<NetFrame> dest, int selfObjectId, IReadOnlyList<int> removed)
    {
        if (removed.Count == 0)
            return;
        var self = _ids.AllocateOrGet(selfObjectId);
        var despawnSelf = NetCodec.EncodeEntityDespawn(new EntityDespawnMsg
        {
            EntityValue = self.Value,
            EntityGeneration = self.Generation
        });
        foreach (int id in removed)
        {
            var forgotten = _ids.AllocateOrGet(id);
            dest.Add(NetFrame.ToSelf(NetOpcode.EntityDespawn, NetCodec.EncodeEntityDespawn(new EntityDespawnMsg
            {
                EntityValue = forgotten.Value,
                EntityGeneration = forgotten.Generation
            })));
            if (_world.TryGetLivePlayerById(id, out _))
                dest.Add(new NetFrame(id, NetOpcode.EntityDespawn, despawnSelf));
        }
    }

    void AppendEnterAsNetFrames(
        List<NetFrame> dest,
        int selfObjectId,
        ZoneEntity selfEntity,
        EntityId self,
        int id,
        ZoneEntity seen)
    {
        var otherId = _ids.AllocateOrGet(id);
        if (seen.Kind == ZoneEntityKind.GroundItem)
        {
            dest.Add(NetFrame.ToSelf(NetOpcode.DropItem, NetCodec.EncodeDropItem(new DropItemNetMsg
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
            return;
        }

        dest.Add(NetFrame.ToSelf(NetOpcode.EntitySpawn,
            NetCodec.EncodeEntitySpawn(NetEnterWorldProjector.BuildPresenceSpawn(seen, otherId, _playerSpawnPAtkSpd(seen), _playerSpawnMAtkSpd(seen)))));
        AppendFollowUps(dest, peerObjectId: 0, seen, otherId);
        if (_world.SpawnRelationFrame(seen, selfEntity) is { } seenRelation)
            dest.Add(NetFrame.ToSelf(NetOpcode.RelationChanged, seenRelation));
        if (seen.Kind == ZoneEntityKind.Player && seen.Session is { InWorld: true })
        {
            dest.Add(new NetFrame(id, NetOpcode.EntitySpawn,
                NetCodec.EncodeEntitySpawn(NetEnterWorldProjector.BuildRemoteSpawn(selfEntity, self, _playerSpawnPAtkSpd(selfEntity), _playerSpawnMAtkSpd(selfEntity)))));
            AppendFollowUps(dest, id, selfEntity, self);
            if (_world.SpawnRelationFrame(selfEntity, seen) is { } selfRelation)
                dest.Add(new NetFrame(id, NetOpcode.RelationChanged, selfRelation));
        }
    }

    void AppendFollowUps(List<NetFrame> dest, int peerObjectId, ZoneEntity entity, EntityId id)
    {
        var rented = ArrayPool<PresenceWireSlot>.Shared.Rent(NetEnterWorldProjector.MaxPresenceFollowUps);
        try
        {
            int followUps = NetEnterWorldProjector.WritePresenceFollowUps(
                rented.AsSpan(0, NetEnterWorldProjector.MaxPresenceFollowUps), entity, id, _world);
            for (int i = 0; i < followUps; i++)
            {
                byte[] payload = EnterWire.EncodePresence(rented[i]);
                dest.Add(peerObjectId == 0
                    ? NetFrame.ToSelf(rented[i].Opcode, payload)
                    : new NetFrame(peerObjectId, rented[i].Opcode, payload));
            }
        }
        finally
        {
            rented.AsSpan(0, NetEnterWorldProjector.MaxPresenceFollowUps).Clear();
            ArrayPool<PresenceWireSlot>.Shared.Return(rented);
        }
    }
}