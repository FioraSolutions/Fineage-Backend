using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;
using Fineage.Zone.World;

namespace Fineage.Zone.Net;

/// <summary>
/// World → Net presence fanout: Protocol/primitives in, wire encode out (#353 / B2b).
/// Extracted from <see cref="NetZoneServer"/> so the listener stays dispatch + lifecycle.
/// </summary>
sealed partial class NetWorldEventPublisher : IWorldEventPublisher
{
    readonly ZoneWorld _world;
    readonly EntityIdMap _ids;
    readonly NetPresenceHub _presence;
    readonly NetKnownlistFanout _knownlist;
    readonly Func<ZoneEntity, int> _playerSpawnPAtkSpd;
    readonly Func<ZoneEntity, int> _playerSpawnMAtkSpd;
    internal FanoutReliableAdmission ReliableAudienceAdmission { get; }

    /// <summary>EntitySpawn frames prepared on the last knownlist diff (Fineage.Zone.Tests).</summary>
    internal int KnownlistSpawnCountAtDrain { get; private set; }

    public NetWorldEventPublisher(
        ZoneWorld world,
        EntityIdMap ids,
        NetPresenceHub presence,
        NetKnownlistFanout knownlist,
        Func<ZoneEntity, int> playerSpawnPAtkSpd,
        Func<ZoneEntity, int> playerSpawnMAtkSpd)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _ids = ids ?? throw new ArgumentNullException(nameof(ids));
        _presence = presence ?? throw new ArgumentNullException(nameof(presence));
        _knownlist = knownlist ?? throw new ArgumentNullException(nameof(knownlist));
        _playerSpawnPAtkSpd = playerSpawnPAtkSpd ?? throw new ArgumentNullException(nameof(playerSpawnPAtkSpd));
        _playerSpawnMAtkSpd = playerSpawnMAtkSpd ?? throw new ArgumentNullException(nameof(playerSpawnMAtkSpd));
        ReliableAudienceAdmission = new FanoutReliableAdmission(presence.CaptureAudience);
    }

    void IWorldEventPublisher.FanoutMoveState(
        IReadOnlyList<int> watcherObjectIds,
        int moverObjectId,
        uint moverGeneration,
        int originX,
        int originY,
        int originZ,
        int destX,
        int destY,
        int destZ,
        bool running)
    {
        if (EntityWireEncodeGuard.ShouldDrop(moverGeneration, "MoveState", moverObjectId))
            return;
        var mover = EntityWireRefs.FromObject(moverObjectId, moverGeneration);
        var payload = NetCodec.EncodeMoveState(new MoveStateMsg
        {
            EntityValue = mover.Value,
            EntityGeneration = mover.Generation,
            OriginX = originX,
            OriginY = originY,
            OriginZ = originZ,
            DestX = destX,
            DestY = destY,
            DestZ = destZ,
            Running = running
        });
        _presence.TryBroadcast(watcherObjectIds, NetOpcode.MoveState, payload);
    }

    void IWorldEventPublisher.FanoutKnownlistDiff(int selfObjectId, IReadOnlyList<int> added, IReadOnlyList<int> removed)
    {
        var prepared = ((IWorldEventPublisher)this).PrepareKnownlistDiff(selfObjectId, added, removed);
        prepared.Send();
    }

    PreparedFanout IWorldEventPublisher.PrepareKnownlistDiff(int selfObjectId, IReadOnlyList<int> added, IReadOnlyList<int> removed)
    {
        var prepared = _knownlist.PrepareKnownlistDiff(
            selfObjectId,
            added,
            KnownlistRemoval.Capture(_world, removed));
        KnownlistSpawnCountAtDrain = _knownlist.LastSpawnCount;
        return new PreparedFanout(
            () => prepared.Send(),
            prepared.AudienceIds);
    }

    void IWorldEventPublisher.FanoutChangeMoveType(IReadOnlyList<int> watcherObjectIds, int moverObjectId, uint moverGeneration, bool running, float runSpeed, float walkSpeed, bool inWater)
    {
        var mover = EntityWireRefs.FromObject(moverObjectId, moverGeneration);
        var payload = NetCodec.EncodeChangeMoveType(new ChangeMoveTypeNetMsg
        {
            EntityValue = mover.Value,
            EntityGeneration = mover.Generation,
            Running = running,
            RunSpeed = runSpeed,
            WalkSpeed = walkSpeed,
            InWater = inWater
        });
        _presence.TryBroadcast(watcherObjectIds, NetOpcode.ChangeMoveType, payload);
    }

    void IWorldEventPublisher.FanoutPositionCorrection(IReadOnlyList<int> watcherObjectIds, int objectId, uint entityGeneration, int x, int y, int z, int heading)
    {
        var id = EntityWireRefs.FromObject(objectId, entityGeneration);
        var payload = NetCodec.EncodePositionCorrection(new PositionCorrectionMsg
        {
            EntityValue = id.Value,
            EntityGeneration = id.Generation,
            X = x,
            Y = y,
            Z = z,
            Heading = heading
        });
        _presence.TryBroadcast(watcherObjectIds, NetOpcode.PositionCorrection, payload);
    }

    void IWorldEventPublisher.FanoutAttackStance(IReadOnlyList<int> watcherObjectIds, int objectId, uint entityGeneration, bool inStance)
    {
        var id = EntityWireRefs.FromObject(objectId, entityGeneration);
        var payload = NetCodec.EncodeAttackStance(new AttackStanceNetMsg { EntityValue = id.Value, EntityGeneration = id.Generation });
        ushort opcode = inStance ? NetOpcode.AutoAttackStart : NetOpcode.AutoAttackStop;
        _presence.TryBroadcastCombat(watcherObjectIds, opcode, payload, objectId, allRecipientsReliable: false);
    }

    void IWorldEventPublisher.FanoutAutoSoulShot(IReadOnlyList<int> watcherObjectIds, int itemId, bool enabled)
    {
        var payload = NetCodec.EncodeAutoSoulShot(new AutoSoulShotNetMsg { ItemId = itemId, Enabled = enabled });
        _presence.TryBroadcast(watcherObjectIds, NetOpcode.AutoSoulShot, payload);
    }

    void IWorldEventPublisher.FanoutUserInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.UserInfoMsg info)
    {
        if (EntityWireEncodeGuard.ShouldDrop(info.WireGeneration, "UserInfo", info.ObjectId))
            return;
        var payload = NetCodec.EncodeUserInfo(ToNetUserInfo(info));
        _presence.TryBroadcastCritical(watcherObjectIds, NetOpcode.UserInfo, payload);
    }
}