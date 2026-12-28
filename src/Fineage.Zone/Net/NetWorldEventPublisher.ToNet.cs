using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.World;

namespace Fineage.Zone.Net;

/// <summary>
/// World → Net presence fanout: Protocol/primitives in, wire encode out (#353 / B2b).
/// Extracted from <see cref="NetZoneServer"/> so the listener stays dispatch + lifecycle.
/// </summary>
sealed partial class NetWorldEventPublisher
{
    internal static UserInfoNetMsg ToNetUserInfo(Fineage.Protocol.UserInfoMsg info)
    {
        var src = info.Paperdoll ?? [];
        var slots = new PaperdollSlotNet[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            slots[i] = new PaperdollSlotNet
            {
                ObjectId = src[i].ObjectId,
                ItemId = src[i].ItemId,
                EnchantLevel = src[i].EnchantLevel
            };
        }

        return new UserInfoNetMsg
        {
            EntityValue = (ulong)(uint)info.ObjectId,
            EntityGeneration = info.WireGeneration,
            Name = info.Name ?? "",
            ClassId = info.ClassId,
            Race = info.Race,
            Sex = info.Sex,
            X = info.X,
            Y = info.Y,
            Z = info.Z,
            RunSpeed = info.RunSpeed,
            WalkSpeed = info.WalkSpeed,
            Running = info.Running,
            Level = info.Level,
            Exp = info.Exp,
            Sp = info.Sp,
            CurHp = info.CurHp,
            MaxHp = info.MaxHp,
            CurMp = info.CurMp,
            MaxMp = info.MaxMp,
            CurCp = info.CurCp,
            MaxCp = info.MaxCp,
            Str = info.Str,
            Dex = info.Dex,
            Con = info.Con,
            Int = info.Int,
            Wit = info.Wit,
            Men = info.Men,
            PAtk = info.PAtk,
            MAtk = info.MAtk,
            PDef = info.PDef,
            MDef = info.MDef,
            PAtkSpd = info.PAtkSpd,
            MAtkSpd = info.MAtkSpd,
            Accuracy = info.Accuracy,
            Evasion = info.Evasion,
            CritRate = info.CritRate,
            WeaponGradePenalty = info.WeaponGradePenalty,
            ArmorGradePenalty = info.ArmorGradePenalty,
            ClanId = info.ClanId,
            CurrentWeight = info.CurrentWeight,
            MaxWeight = info.MaxWeight,
            Paperdoll = slots,
            Karma = info.Karma,
            PvpFlag = info.PvpFlag,
            PvpKills = info.PvpKills,
            PkKills = info.PkKills,
            Title = info.Title ?? "",
            ClanCrestId = info.ClanCrestId,
            LargeCrestId = info.LargeCrestId,
            AllyId = info.AllyId,
            AllyCrestId = info.AllyCrestId,
            ClanPrivileges = info.ClanPrivileges,
            PledgeClass = info.PledgeClass,
            PledgeType = info.PledgeType,
            ClanLeader = info.ClanLeader,
            Noble = info.Noble,
            Hero = info.Hero,
            BaseClassId = info.BaseClassId,
            ClassIndex = info.ClassIndex,
            Cubics = info.Cubics ?? [],
            Team = info.Team
        };
    }

    void IWorldEventPublisher.FanoutCharInfo(IReadOnlyList<int> watcherObjectIds, int objectId) =>
        ((IWorldEventPublisher)this).PrepareCharInfo(watcherObjectIds, objectId)();

    Action IWorldEventPublisher.PrepareCharInfo(IReadOnlyList<int> watcherObjectIds, int objectId)
    {
        var frames = new PreparedFrames(_presence);
        if (watcherObjectIds.Count == 0 || !_world.TryGetEntityById(objectId, out var entity) ||
            entity.Kind != ZoneEntityKind.Player)
            return frames.Send;
        var id = EntityWireRefs.FromEntity(entity);
        var payload = NetCodec.EncodeEntitySpawn(NetEnterWorldProjector.BuildRemoteSpawn(
            entity, id, _playerSpawnPAtkSpd(entity), _playerSpawnMAtkSpd(entity)));
        // A re-sent CharInfo rebuilds the remote pawn; keep it sitting / running instead of snapping to idle.
        var followUps = NetEnterWorldProjector.BuildPresenceFollowUps(entity, id, _world);
        foreach (int watcher in watcherObjectIds)
        {
            frames.Critical(watcher, NetOpcode.EntitySpawn, payload);
            if (watcher == objectId)
                continue;
            foreach (var (opcode, frame) in followUps)
                frames.Critical(watcher, opcode, frame);
            if (_world.TryGetEntityById(watcher, out var viewer) && _world.SpawnRelationFrame(entity, viewer) is { } relation)
                frames.Critical(watcher, NetOpcode.RelationChanged, relation);
        }

        return frames.Send;
    }

    void IWorldEventPublisher.FanoutAttackState(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.AttackMsg attack)
    {
        if (EntityWireEncodeGuard.ShouldDrop(attack.AttackerWireGeneration, "AttackState(attacker)", attack.AttackerObjectId)
            || EntityWireEncodeGuard.ShouldDrop(attack.TargetWireGeneration, "AttackState(target)", attack.TargetObjectId))
            return;
        var payload = NetCodec.EncodeAttackState(new AttackStateMsg
        {
            AttackerValue = (ulong)(uint)attack.AttackerObjectId,
            AttackerGeneration = attack.AttackerWireGeneration,
            TargetValue = (ulong)(uint)attack.TargetObjectId,
            TargetGeneration = attack.TargetWireGeneration,
            Damage = attack.Damage,
            Flags = attack.Flags,
            AttackerX = attack.AttackerX,
            AttackerY = attack.AttackerY,
            AttackerZ = attack.AttackerZ,
            TargetX = attack.TargetX,
            TargetY = attack.TargetY,
            TargetZ = attack.TargetZ,
            ExtraHits = BuildAttackExtraHits(attack)
        });
        _presence.TryBroadcastCombat(watcherObjectIds, NetOpcode.AttackState, payload, attack.AttackerObjectId, allRecipientsReliable: false);
    }

    void IWorldEventPublisher.FanoutMagicSkillLaunched(IReadOnlyList<int> watcherObjectIds, int casterObjectId, int skillId, int skillLevel, int[] targetObjectIds,
        SkillHitRow[] hits)
    {
        var payload = NetCodec.EncodeMagicSkillLaunched(new MagicSkillLaunchedNetMsg
        {
            CasterObjectId = casterObjectId,
            SkillId = skillId,
            SkillLevel = skillLevel,
            TargetObjectIds = targetObjectIds,
            Hits = hits.Select(h => new SkillHitNet { TargetObjectId = h.TargetObjectId, Damage = h.Damage, Flags = h.Flags }).ToArray()
        });
        _presence.TryBroadcastCombat(watcherObjectIds, NetOpcode.MagicSkillLaunched, payload, casterObjectId, allRecipientsReliable: false);
    }

    void IWorldEventPublisher.FanoutMagicSkillCanceled(IReadOnlyList<int> watcherObjectIds, int objectId)
    {
        var payload = NetCodec.EncodeMagicSkillCanceled(new MagicSkillCanceledNetMsg { ObjectId = objectId });
        _presence.TryBroadcastCombat(watcherObjectIds, NetOpcode.MagicSkillCanceled, payload, objectId, allRecipientsReliable: true);
    }

    void IWorldEventPublisher.FanoutPlaySound(IReadOnlyList<int> watcherObjectIds, int type, string file, int objectId, int x, int y, int z, int delayMs)
    {
        var payload = NetCodec.EncodePlaySound(new PlaySoundNetMsg
        {
            Type = type,
            File = file,
            ObjectId = objectId,
            X = x,
            Y = y,
            Z = z,
            DelayMs = delayMs
        });
        _presence.TryBroadcast(watcherObjectIds, NetOpcode.PlaySound, payload);
    }

    void IWorldEventPublisher.FanoutStatusUpdate(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.StatusUpdateMsg status)
    {
        if (EntityWireEncodeGuard.ShouldDrop(status.WireGeneration, "StatusUpdate", status.ObjectId))
            return;
        var payload = NetCodec.EncodeStatusUpdate(new StatusUpdateNetMsg
        {
            EntityValue = (ulong)(uint)status.ObjectId,
            EntityGeneration = status.WireGeneration,
            AttributeIds = status.AttributeIds ?? [],
            Values = status.Values ?? [],
            HpIsSkillCost = status.HpIsSkillCost
        });
        _presence.TryBroadcast(watcherObjectIds, NetOpcode.StatusUpdate, payload);
    }

    void IWorldEventPublisher.FanoutDie(IReadOnlyList<int> watcherObjectIds, int objectId, uint entityGeneration, int killerObjectId, int restartFlags)
    {
        if (EntityWireEncodeGuard.ShouldDrop(entityGeneration, "EntityDie", objectId))
            return;
        var payload = NetCodec.EncodeEntityDie(new EntityDieMsg
        {
            EntityValue = (ulong)(uint)objectId,
            EntityGeneration = entityGeneration,
            KillerObjectId = killerObjectId,
            RestartFlags = restartFlags
        });
        _presence.TryBroadcastCritical(watcherObjectIds, NetOpcode.EntityDie, payload);
    }

    void IWorldEventPublisher.FanoutDropItem(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.DropItemMsg drop)
    {
        if (EntityWireEncodeGuard.ShouldDrop(drop.WireGeneration, "DropItem", drop.ObjectId))
            return;
        var payload = NetCodec.EncodeDropItem(new DropItemNetMsg
        {
            DropperObjectId = drop.CharObjectId,
            EntityValue = (ulong)(uint)drop.ObjectId,
            EntityGeneration = drop.WireGeneration,
            ItemId = drop.ItemId,
            X = drop.X,
            Y = drop.Y,
            Z = drop.Z,
            Stackable = drop.Stackable,
            Count = drop.Count
        });
        _presence.TryBroadcastCritical(watcherObjectIds, NetOpcode.DropItem, payload);
    }

    void IWorldEventPublisher.FanoutGetItem(IReadOnlyList<int> watcherObjectIds, int pickerObjectId, int itemObjectId, int x, int y, int z)
    {
        var payload = NetCodec.EncodeGetItem(new GetItemNetMsg
        {
            PickerObjectId = pickerObjectId,
            ItemObjectId = itemObjectId,
            X = x,
            Y = y,
            Z = z
        });
        _presence.TryBroadcastCritical(watcherObjectIds, NetOpcode.GetItem, payload);
    }

    void IWorldEventPublisher.FanoutEntityDespawn(IReadOnlyList<int> watcherObjectIds, int objectId, uint entityGeneration)
    {
        if (EntityWireEncodeGuard.ShouldDrop(entityGeneration, "EntityDespawn", objectId))
            return;
        var payload = NetCodec.EncodeEntityDespawn(new EntityDespawnMsg
        {
            EntityValue = (ulong)(uint)objectId,
            EntityGeneration = entityGeneration
        });
        _presence.TryBroadcastCritical(watcherObjectIds, NetOpcode.EntityDespawn, payload);
    }

    void IWorldEventPublisher.FanoutMonRaceInfo(IReadOnlyList<int> watcherObjectIds, MonRaceInfoNetMsg packet)
    {
        var payload = NetCodec.EncodeMonRaceInfo(packet);
        _presence.TryBroadcast(watcherObjectIds, NetOpcode.MonRaceInfo, payload);
    }

    void IWorldEventPublisher.FanoutVehicleInfo(IReadOnlyList<int> watcherObjectIds, VehicleInfoNetMsg info) =>
        SendAll(watcherObjectIds, NetOpcode.VehicleInfo, NetCodec.EncodeVehicleInfo(info));

    void IWorldEventPublisher.FanoutVehicleDeparture(IReadOnlyList<int> watcherObjectIds, VehicleDepartureNetMsg departure) =>
        SendAll(watcherObjectIds, NetOpcode.VehicleDeparture, NetCodec.EncodeVehicleDeparture(departure));

    static AttackHitNet[] BuildAttackExtraHits(AttackMsg attack)
    {
        if (attack.SecondHit is not { } second)
            return [];
        return [new AttackHitNet { Damage = second.Damage, Flags = second.Flags }];
    }
}
