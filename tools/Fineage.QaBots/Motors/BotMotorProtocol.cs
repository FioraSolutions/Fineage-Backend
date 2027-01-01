using Fineage.LoadTest.Bot;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Motors;

public sealed class BotMotorProtocol : IMotorProtocol
{
    readonly FineageBotClient _bot;
    readonly QaTraceRingBuffer _trace;
    readonly MotorWorldMonitor _monitor;
    int _observedFrameMark;

    readonly QaGroundLootIgnore _groundLootIgnore;
    readonly QaUnreachableHuntTargetIgnore _unreachableHuntTargets;
    readonly QaFailedMoveCoordinateIgnore _failedMoveCoordinates;
    readonly QaPickupRequestPacer _pickupPacer;

    public BotMotorProtocol(
        FineageBotClient bot,
        QaTraceRingBuffer trace,
        TimeProvider? time = null,
        QaGroundLootIgnore? groundLootIgnore = null,
        QaUnreachableHuntTargetIgnore? unreachableHuntTargets = null,
        QaPickupRequestPacer? pickupPacer = null,
        QaFailedMoveCoordinateIgnore? failedMoveCoordinates = null)
    {
        _bot = bot;
        _trace = trace;
        Time = time ?? TimeProvider.System;
        _groundLootIgnore = groundLootIgnore ?? new QaGroundLootIgnore();
        _unreachableHuntTargets = unreachableHuntTargets ?? new QaUnreachableHuntTargetIgnore();
        _failedMoveCoordinates = failedMoveCoordinates ?? new QaFailedMoveCoordinateIgnore();
        _pickupPacer = pickupPacer ?? new QaPickupRequestPacer(Time);
        _monitor = new MotorWorldMonitor(bot.ObservationLog);
    }

    public QaFailedMoveCoordinateIgnore FailedMoveCoordinates => _failedMoveCoordinates;

    public FineageBotClient Bot => _bot;
    public TimeProvider Time { get; }
    public int SelfObjectId => _bot.SelfObjectId;
    public bool IsDisconnected => _bot.Stats.Disconnected;
    public float MoveSpeed => MotorGeometry.DefaultMoveSpeed;
    public int FrameCount => _bot.ObservationLog.FrameCount;
    public int KillsBySelf => _bot.ObservationLog.Tracker.KillsBySelf;

    public bool IsSitting => _monitor.IsSitting;

    public void NoteObservationFrames() => _observedFrameMark = FrameCount;

    public QaWorldSnapshot Observe() => QaWorldProjector.Project(_bot);

    public async Task<bool> SendStandAsync(CancellationToken ct)
    {
        if (!IsSitting)
            return true;
        return await SendToggleSitStandAsync(ct);
    }

    public Task<bool> SendSitAsync(CancellationToken ct) => SendToggleSitStandAsync(ct);

    async Task<bool> SendToggleSitStandAsync(CancellationToken ct)
    {
        int mark = FrameCount;
        _trace.Record("out", nameof(NetOpcode.RequestActionUse), "action=sit/stand", Time.GetUtcNow());
        await _bot.SendZoneAsync(
            NetOpcode.RequestActionUse,
            NetCodec.EncodeActionUse(new ActionUseNetMsg { ActionId = 0 }),
            ct);
        DateTimeOffset deadline = Time.GetUtcNow() + TimeSpan.FromSeconds(4);
        while (Time.GetUtcNow() < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (ContainsOpcodeAfter(mark, NetOpcode.ChangeWaitType, NetOpcode.SocialAction))
                return true;
            if (ContainsRejectAfter(mark, out _))
                return false;
            await DelayAsync(TimeSpan.FromMilliseconds(100), ct);
        }

        return false;
    }

    public async Task<SendMoveOutcome> SendMoveAsync(int destX, int destY, int destZ, CancellationToken ct)
    {
        if (HasPendingCombatApproach())
        {
            if (!await WaitForCombatPendingClearAsync(TimeSpan.FromSeconds(4), ct).ConfigureAwait(false))
                return SendMoveOutcome.Refused;
        }

        int mark = FrameCount;
        _trace.Record("out", nameof(NetOpcode.MoveInput), $"dest={destX},{destY},{destZ}", Time.GetUtcNow());
        await _bot.SendTrackedZoneAsync(
            NetOpcode.MoveInput,
            NetCodec.EncodeMoveInput(new MoveInputMsg { DestX = destX, DestY = destY, DestZ = destZ }),
            ct);
        if (ContainsRejectAfter(mark, out _))
            return SendMoveOutcome.Refused;
        return SendMoveOutcome.Sent;
    }

    public async Task<bool> SendUnstuckAsync(CancellationToken ct)
    {
        int mark = FrameCount;
        _trace.Record("out", nameof(NetOpcode.BypassUserCmd), "unstuck", Time.GetUtcNow());
        await _bot.SendZoneAsync(
            NetOpcode.BypassUserCmd,
            NetCodec.EncodeBypassUserCmd(new BypassUserCmdNetMsg { CommandId = UserCommandProtocol.Unstuck }),
            ct);
        DateTimeOffset deadline = Time.GetUtcNow() + TimeSpan.FromSeconds(8);
        while (Time.GetUtcNow() < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (ContainsOpcodeAfter(mark, NetOpcode.MagicSkillUse, NetOpcode.TeleportToLocation))
                return true;
            if (ContainsRejectAfter(mark, out _))
                return false;
            await DelayAsync(TimeSpan.FromMilliseconds(200), ct);
        }

        return false;
    }

    public async Task<bool> SendSelectAndAttackAsync(int targetObjectId, CancellationToken ct)
    {
        _trace.Record("out", nameof(NetOpcode.SelectTarget), $"target={targetObjectId}", Time.GetUtcNow());
        await _bot.SendZoneAsync(
            NetOpcode.SelectTarget,
            NetCodec.EncodeSelectTarget(new SelectTargetNetMsg { TargetObjectId = targetObjectId }),
            ct);
        _trace.Record("out", nameof(NetOpcode.AttackRequest), $"target={targetObjectId}", Time.GetUtcNow());
        await _bot.SendTrackedZoneAsync(
            NetOpcode.AttackRequest,
            NetCodec.EncodeAttackRequest(new AttackRequestNetMsg { TargetObjectId = targetObjectId }),
            ct,
            targetObjectId);
        return true;
    }

    public async Task<bool> SendPickupAsync(int groundObjectId, CancellationToken ct)
    {
        int? gx = null, gy = null, gz = null;
        if (TryGetGroundItemPosition(groundObjectId, out int px, out int py, out int pz))
        {
            gx = px;
            gy = py;
            gz = pz;
        }

        if (_bot.IsSessionPickupBlocked(groundObjectId, Time.GetUtcNow()))
        {
            _groundLootIgnore.ApplySessionWireBlock(groundObjectId, Time, gx, gy, gz);
            return false;
        }

        if (!_groundLootIgnore.TryRegisterPickupSend(groundObjectId, Time, out _, gx, gy, gz))
            return false;

        if (_bot.IsSessionPickupBlocked(groundObjectId, Time.GetUtcNow()))
        {
            _groundLootIgnore.ApplySessionWireBlock(groundObjectId, Time, gx, gy, gz);
            return false;
        }

        await _pickupPacer.WaitForSlotAsync(ct).ConfigureAwait(false);
        _trace.Record("out", nameof(NetOpcode.PickupRequest), $"ground={groundObjectId}", Time.GetUtcNow());
        await _bot.SendZoneAsync(
            NetOpcode.PickupRequest,
            NetCodec.EncodePickupRequest(new PickupRequestNetMsg { GroundObjectId = groundObjectId }),
            ct).ConfigureAwait(false);
        return true;
    }

    public void NotifyGroundLootPickupGain(int groundObjectId) =>
        _groundLootIgnore.RecordPickupGain(groundObjectId);

    public void NotifySessionPickupWireBlocked(int groundObjectId)
    {
        int? gx = null, gy = null, gz = null;
        if (TryGetGroundItemPosition(groundObjectId, out int px, out int py, out int pz))
        {
            gx = px;
            gy = py;
            gz = pz;
        }

        _groundLootIgnore.ApplySessionWireBlock(groundObjectId, Time, gx, gy, gz);
    }

    public bool ContainsMoveStateAfter(int frameMark) =>
        _bot.ObservationLog.ContainsOpcodeAfter(frameMark, NetOpcode.MoveState);

    public bool ContainsPositionCorrectionAfter(int frameMark) =>
        _bot.ObservationLog.ContainsOpcodeAfter(frameMark, NetOpcode.PositionCorrection);

    public bool ContainsRejectAfter(int frameMark, out string? code) =>
        _bot.ObservationLog.ContainsRejectAfter(frameMark, out code);

    public bool PollIncomingAttack(out int attackerObjectId)
    {
        _monitor.Refresh(_bot.ObservationLog, _observedFrameMark);
        return _monitor.TryTakeIncomingAttack(out attackerObjectId);
    }

    public bool PollSelfHpDrop()
    {
        _monitor.Refresh(_bot.ObservationLog, _observedFrameMark);
        return _monitor.TryTakeSelfHpDrop();
    }

    public bool ObserveKillAfter(int killsBefore) => KillsBySelf > killsBefore;

    public bool ObserveHitOnTargetAfter(int frameMark, int targetObjectId)
    {
        _monitor.Refresh(_bot.ObservationLog, frameMark);
        return _monitor.SawDamageToTarget(targetObjectId);
    }

    public int? PickNearestGroundLoot(int maxRange)
    {
        foreach (int objectId in ListGroundLootInRange(maxRange))
            return objectId;
        return null;
    }

    public IReadOnlyList<int> ListGroundLootInRange(int maxRange)
    {
        _groundLootIgnore.Prune(Time);
        DateTimeOffset now = Time.GetUtcNow();
        return _bot.ObservationLog.ListGroundItemsInRange(maxRange)
            .Where(id => !_groundLootIgnore.IsPickupBlocked(id, now))
            .Where(id => !_bot.IsSessionPickupBlocked(id, now))
            .Where(id => !IsGroundLootPositionIgnored(id))
            .ToList();
    }

    public void IgnoreGroundLoot(int groundObjectId, TimeSpan ttl)
    {
        _groundLootIgnore.Ignore(groundObjectId, ttl, Time);
        if (TryGetGroundItemPosition(groundObjectId, out int x, out int y, out int z))
            _groundLootIgnore.IgnorePosition(x, y, z, Time, ttl);
    }

    public bool IsGroundLootIgnored(int groundObjectId) =>
        _groundLootIgnore.IsPickupBlocked(groundObjectId, Time);

    bool IsGroundLootPositionIgnored(int groundObjectId)
    {
        if (!_bot.ObservationLog.TryGetGroundItemPosition(groundObjectId, out int x, out int y, out int z))
            return false;
        return _groundLootIgnore.IsPositionIgnored(x, y, z, Time);
    }

    public bool TryGetGroundItemPosition(int groundObjectId, out int x, out int y, out int z) =>
        _bot.ObservationLog.TryGetGroundItemPosition(groundObjectId, out x, out y, out z);

    public bool IsGroundItemVisible(int groundObjectId) =>
        _bot.ObservationLog.ListGroundItemsInRange(5000).Contains(groundObjectId);

    public void RecordPickupFailed(int groundObjectId, int? x = null, int? y = null, int? z = null) =>
        _groundLootIgnore.CompletePickupWithoutGain(groundObjectId, Time, x, y, z);

    public bool ObserveInventoryGrew(long adenaBefore, int itemsBefore) =>
        ObserveInventoryGrewSince(adenaBefore, itemsBefore);

    public bool ObserveInventoryGrewSince(long adenaBefore, int itemsBefore) =>
        _bot.Bag.Adena > adenaBefore || _bot.Bag.Items.Count > itemsBefore;

    public bool TryPickAttackTarget(int? templateId, int maxRange, out int targetObjectId)
    {
        _unreachableHuntTargets.Prune(Time);
        IReadOnlySet<int> ignored = _unreachableHuntTargets.SnapshotIgnoredObjectIds(Time);
        return _bot.ObservationLog.TryPickAttackTarget(templateId, maxRange, ignored, out targetObjectId);
    }

    public bool TryPickHuntTarget(HuntingGround ground, int playerLevel, int maxRange, out int targetObjectId)
    {
        _unreachableHuntTargets.Prune(Time);
        IReadOnlySet<int> ignored = _unreachableHuntTargets.SnapshotIgnoredObjectIds(Time);
        return QaHuntTargetPicker.TryPickFromObservation(
            _bot.ObservationLog,
            ground,
            playerLevel,
            maxRange,
            ignored,
            out targetObjectId);
    }

    public bool HasPendingCombatApproach() =>
        _bot.ObservationLog.Tracker.HasPending(NetOpcode.AttackRequest, Time.GetUtcNow());

    async Task<bool> WaitForCombatPendingClearAsync(TimeSpan budget, CancellationToken ct)
    {
        DateTimeOffset deadline = Time.GetUtcNow() + budget;
        while (Time.GetUtcNow() < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (!HasPendingCombatApproach())
                return true;
            await DelayAsync(TimeSpan.FromMilliseconds(100), ct).ConfigureAwait(false);
        }

        return !HasPendingCombatApproach();
    }

    public void IgnoreHuntTarget(int objectId, TimeSpan ttl) =>
        _unreachableHuntTargets.Ignore(objectId, ttl, Time);

    public void RecordFailedHuntEngagement(int objectId) =>
        _unreachableHuntTargets.RecordFailedEngagement(objectId, Time);

    public void RecordHuntHit(int objectId) =>
        _unreachableHuntTargets.RecordHit(objectId);

    public bool IsHuntTargetIgnored(int objectId) =>
        _unreachableHuntTargets.IsIgnored(objectId, Time);

    public bool HasIgnoredHuntTargetsVisible(QaHuntSliceContext hunt)
    {
        _ = hunt;
        _unreachableHuntTargets.Prune(Time);
        IReadOnlySet<int> ignored = _unreachableHuntTargets.SnapshotIgnoredObjectIds(Time);
        if (ignored.Count == 0)
            return false;

        return _bot.ObservationLog.TryPickAttackTarget(
                   requiredTemplateId: null,
                   FightMotor.MeleePickRange,
                   excludedObjectIds: null,
                   out int visible)
            && ignored.Contains(visible);
    }

    public bool IsAttackTargetAlive(int targetObjectId) =>
        _bot.ObservationLog.IsLiveAttackTarget(targetObjectId);

    public Task DelayAsync(TimeSpan delay, CancellationToken ct) => Task.Delay(delay, Time, ct);

    bool ContainsOpcodeAfter(int frameMark, params ushort[] opcodes) =>
        _bot.ObservationLog.ContainsOpcodeAfter(frameMark, opcodes);
}