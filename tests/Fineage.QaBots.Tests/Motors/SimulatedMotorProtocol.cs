using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Tests.Supervisor;

namespace Fineage.QaBots.Tests.Motors;

internal sealed class SimulatedMotorProtocol : IMotorProtocol
{
    readonly FakeTimeProvider _time;
    int _frameCount;
    bool _sitting;
    int _selfHp = 400;
    int _selfMaxHp = 400;
    int _kills;
    long _adena = 100;
    int _itemCount;
    readonly List<MoveCommand> _moves = [];
    readonly Queue<SimAttack> _attacks = new();
    readonly HashSet<ulong> _damagedTargets = [];
    readonly Dictionary<int, SimEntity> _entities = new();
    readonly HashSet<int> _groundItems = [];
    readonly Dictionary<int, DateTimeOffset> _ignoredGroundLoot = [];
    readonly Dictionary<int, (int X, int Y, int Z)> _groundPositions = [];
    readonly List<DateTimeOffset> _pickupSendTimes = [];
    readonly QaGroundLootIgnore? _sessionLootIgnore;
    readonly QaUnreachableHuntTargetIgnore _unreachableHuntTargets = new();
    readonly QaFailedMoveCoordinateIgnore _failedMoveCoordinates;
    int _lastRejectFrame;
    bool _respondToMoves = true;
    readonly Queue<MoveLeg> _pendingLegs = new();
    int _lastMoveStateFrame;
    int _hpRegenPerTick = 8;

    public SimulatedMotorProtocol(
        FakeTimeProvider time,
        QaGroundLootIgnore? sessionLootIgnore = null,
        QaFailedMoveCoordinateIgnore? failedMoveCoordinates = null)
    {
        _time = time;
        _sessionLootIgnore = sessionLootIgnore;
        _failedMoveCoordinates = failedMoveCoordinates ?? new QaFailedMoveCoordinateIgnore();
        SelfObjectId = 1001;
        _entities[SelfObjectId] = new SimEntity(SelfObjectId, -71350, 258298, -3104, true, false);
        _entities[2002] = new SimEntity(2002, -71300, 258280, -3104, true, true);
    }

    public int SelfObjectId { get; }
    public TimeProvider Time => _time;
    public QaFailedMoveCoordinateIgnore FailedMoveCoordinates => _failedMoveCoordinates;
    public float MoveSpeed => MotorGeometry.DefaultMoveSpeed;
    public bool IsDisconnected { get; set; }
    public int FrameCount => _frameCount;
    public int KillsBySelf => _kills;
    public bool IsSitting => _sitting;
    public IReadOnlyList<MoveCommand> Moves => _moves;

    public void SetPosition(int x, int y, int z)
    {
        var self = _entities[SelfObjectId];
        _entities[SelfObjectId] = self with { X = x, Y = y, Z = z };
    }

    public void SetHp(int current, int max)
    {
        _selfHp = current;
        _selfMaxHp = max;
    }

    public void SetSitting(bool sitting) => _sitting = sitting;

    public void SetHpRegenPerTick(int regen) => _hpRegenPerTick = regen;

    public IReadOnlyList<DateTimeOffset> PickupSendTimes => _pickupSendTimes;

    public bool RejectAllPickups { get; set; }
    public bool StuckGroundLoot { get; set; }

    public void AddGroundLoot(params int[] objectIds)
    {
        var self = _entities[SelfObjectId];
        foreach (int id in objectIds)
        {
            _groundItems.Add(id);
            _groundPositions.TryAdd(id, (self.X, self.Y, self.Z));
        }
    }

    public void AddGroundLootAt(int objectId, int x, int y, int z)
    {
        _groundItems.Add(objectId);
        _groundPositions[objectId] = (x, y, z);
    }

    public void SignalKill() => _kills++;

    public void SetRespondToMoves(bool respond) => _respondToMoves = respond;

    public void SetScriptedLegs(IReadOnlyList<MoveLeg> legs)
    {
        _pendingLegs.Clear();
        foreach (var leg in legs)
            _pendingLegs.Enqueue(leg);
    }

    public void EnqueueIncomingAttack(int attackerObjectId) => _attacks.Enqueue(new SimAttack(attackerObjectId));

    public QaWorldSnapshot Observe()
    {
        var self = _entities[SelfObjectId];
        var bag = new QaEquippedSnapshot([], [], _adena, 1);
        return new QaWorldSnapshot(
            SelfObjectId,
            self.X,
            self.Y,
            self.Z,
            _selfHp,
            _selfMaxHp,
            0,
            0,
            1,
            0,
            0,
            0,
            false,
            null,
            bag,
            [],
            _time.GetUtcNow());
    }

    public void NoteObservationFrames()
    {
        _frameCount++;
        if (_sitting && _selfHp < _selfMaxHp)
            _selfHp = Math.Min(_selfMaxHp, _selfHp + _hpRegenPerTick);
    }

    public Task<bool> SendStandAsync(CancellationToken ct)
    {
        _sitting = false;
        return Task.FromResult(true);
    }

    public Task<bool> SendSitAsync(CancellationToken ct)
    {
        _sitting = true;
        return Task.FromResult(true);
    }

    public Task<SendMoveOutcome> SendMoveAsync(int destX, int destY, int destZ, CancellationToken ct)
    {
        if (_sitting)
            return Task.FromResult(SendMoveOutcome.Refused);
        if (HasPendingCombatApproach())
            return Task.FromResult(SendMoveOutcome.Refused);

        _moves.Add(new MoveCommand(destX, destY, destZ));
        if (_respondToMoves)
        {
            if (_pendingLegs.Count == 0)
            {
                var self = _entities[SelfObjectId];
                _entities[SelfObjectId] = self with { X = destX, Y = destY, Z = destZ };
            }
            else
                DrainOneLeg();
            _lastMoveStateFrame = ++_frameCount;
        }

        return Task.FromResult(SendMoveOutcome.Sent);
    }

    void DrainOneLeg()
    {
        if (_pendingLegs.Count == 0)
            return;
        var leg = _pendingLegs.Dequeue();
        var self = _entities[SelfObjectId];
        _entities[SelfObjectId] = self with { X = leg.X, Y = leg.Y, Z = leg.Z };
    }

    public Task<bool> SendUnstuckAsync(CancellationToken ct) => Task.FromResult(true);

    public bool AutoKillOnAttack { get; set; }

    public bool InvulnerableTarget { get; set; }

    public Task<bool> SendSelectAndAttackAsync(int targetObjectId, CancellationToken ct)
    {
        _frameCount++;
        if (!InvulnerableTarget)
            _damagedTargets.Add((ulong)targetObjectId);
        if (AutoKillOnAttack)
        {
            SignalKill();
            SetTargetAlive(targetObjectId, alive: false);
        }

        return Task.FromResult(true);
    }

    public Task<bool> SendPickupAsync(int groundObjectId, CancellationToken ct)
    {
        int? gx = null, gy = null, gz = null;
        if (_groundPositions.TryGetValue(groundObjectId, out var pos))
        {
            gx = pos.X;
            gy = pos.Y;
            gz = pos.Z;
        }

        if (_sessionLootIgnore is not null)
        {
            if (_sessionLootIgnore.IsPickupBlocked(groundObjectId, _time))
                return Task.FromResult(false);
            if (!_sessionLootIgnore.TryRegisterPickupSend(groundObjectId, _time, out _, gx, gy, gz))
                return Task.FromResult(false);
        }

        _pickupSendTimes.Add(_time.GetUtcNow());
        _frameCount++;
        if (RejectAllPickups)
        {
            _lastRejectFrame = _frameCount;
            return Task.FromResult(true);
        }

        if (StuckGroundLoot)
            return Task.FromResult(true);

        if (_groundItems.Remove(groundObjectId))
        {
            _groundPositions.Remove(groundObjectId);
            _itemCount++;
            _sessionLootIgnore?.RecordPickupGain(groundObjectId);
        }

        return Task.FromResult(true);
    }

    public bool ContainsPositionCorrectionAfter(int frameMark) => false;

    public void NotifyGroundLootPickupGain(int groundObjectId)
    {
    }

    public bool ContainsMoveStateAfter(int frameMark)
    {
        if (_frameCount <= frameMark)
            return false;
        if (_pendingLegs.Count > 0)
        {
            DrainOneLeg();
            _lastMoveStateFrame = ++_frameCount;
            return true;
        }

        return _lastMoveStateFrame > frameMark;
    }

    public bool ContainsRejectAfter(int frameMark, out string? code)
    {
        if (_lastRejectFrame > frameMark)
        {
            code = "pickup_rejected";
            return true;
        }

        code = null;
        return false;
    }

    public bool TryGetGroundItemPosition(int groundObjectId, out int x, out int y, out int z)
    {
        if (_groundPositions.TryGetValue(groundObjectId, out var pos))
        {
            x = pos.X;
            y = pos.Y;
            z = pos.Z;
            return true;
        }

        x = y = z = 0;
        return false;
    }

    public bool PollIncomingAttack(out int attackerObjectId)
    {
        if (_attacks.Count > 0)
        {
            attackerObjectId = _attacks.Dequeue().AttackerObjectId;
            return true;
        }

        attackerObjectId = 0;
        return false;
    }

    public bool PollSelfHpDrop() => PollIncomingAttack(out _);

    public bool ObserveKillAfter(int killsBefore) => KillsBySelf > killsBefore;

    public bool ObserveHitOnTargetAfter(int frameMark, int targetObjectId)
    {
        _ = frameMark;
        return _damagedTargets.Contains((ulong)targetObjectId);
    }

    public int? PickNearestGroundLoot(int maxRange)
    {
        var list = ListGroundLootInRange(maxRange);
        return list.Count > 0 ? list[0] : null;
    }

    public IReadOnlyList<int> ListGroundLootInRange(int maxRange)
    {
        _ = maxRange;
        PruneIgnoredLoot();
        return _groundItems
            .Where(id => !_ignoredGroundLoot.ContainsKey(id))
            .Where(id => _sessionLootIgnore?.IsIgnored(id, _time) != true)
            .OrderBy(static id => id)
            .ToList();
    }

    public void IgnoreGroundLoot(int groundObjectId, TimeSpan ttl)
    {
        _ignoredGroundLoot[groundObjectId] = _time.GetUtcNow() + ttl;
        _sessionLootIgnore?.Ignore(groundObjectId, ttl, _time);
        if (_groundPositions.TryGetValue(groundObjectId, out var pos))
            _sessionLootIgnore?.IgnorePosition(pos.X, pos.Y, pos.Z, _time, ttl);
    }

    public bool IsGroundLootIgnored(int groundObjectId)
    {
        PruneIgnoredLoot();
        if (_sessionLootIgnore?.IsIgnored(groundObjectId, _time) == true)
            return true;
        return _ignoredGroundLoot.ContainsKey(groundObjectId);
    }

    public bool IsGroundItemVisible(int groundObjectId) => _groundItems.Contains(groundObjectId);

    public void RecordPickupFailed(int groundObjectId, int? x = null, int? y = null, int? z = null) =>
        _sessionLootIgnore?.RecordPickupFailed(groundObjectId, _time, x, y, z);

    void PruneIgnoredLoot()
    {
        DateTimeOffset now = _time.GetUtcNow();
        foreach (int key in _ignoredGroundLoot.Keys.ToList())
        {
            if (_ignoredGroundLoot[key] <= now)
                _ignoredGroundLoot.Remove(key);
        }
    }

    public bool ObserveInventoryGrew(long adenaBefore, int itemsBefore) =>
        ObserveInventoryGrewSince(adenaBefore, itemsBefore);

    public bool ObserveInventoryGrewSince(long adenaBefore, int itemsBefore) =>
        _adena > adenaBefore || _itemCount > itemsBefore;

    public bool TryPickAttackTarget(int? templateId, int maxRange, out int targetObjectId)
    {
        _unreachableHuntTargets.Prune(_time);
        IReadOnlySet<int> ignored = _unreachableHuntTargets.SnapshotIgnoredObjectIds(_time);
        foreach (var (id, ent) in _entities)
        {
            if (id == SelfObjectId || !ent.Attackable || !ent.Alive)
                continue;
            if (ignored.Contains(id))
                continue;
            if (templateId is int tid && id != 2002)
                continue;
            targetObjectId = id;
            return true;
        }

        targetObjectId = 0;
        return false;
    }

    public bool TryPickHuntTarget(HuntingGround ground, int playerLevel, int maxRange, out int targetObjectId)
    {
        if (TryPickAttackTarget(null, maxRange, out targetObjectId) && !IsHuntTargetIgnored(targetObjectId))
            return true;
        targetObjectId = 0;
        return false;
    }

    public bool IsAttackTargetAlive(int targetObjectId) =>
        _entities.TryGetValue(targetObjectId, out var e) && e.Alive;

    public bool SimulatePendingCombatApproach { get; set; }

    public bool HasPendingCombatApproach() => SimulatePendingCombatApproach;

    public void IgnoreHuntTarget(int objectId, TimeSpan ttl) =>
        _unreachableHuntTargets.Ignore(objectId, ttl, _time);

    public void RecordFailedHuntEngagement(int objectId) =>
        _unreachableHuntTargets.RecordFailedEngagement(objectId, _time);

    public void RecordHuntHit(int objectId) => _unreachableHuntTargets.RecordHit(objectId);

    public bool IsHuntTargetIgnored(int objectId) => _unreachableHuntTargets.IsIgnored(objectId, _time);

    public bool HasIgnoredHuntTargetsVisible(QaHuntSliceContext hunt)
    {
        _ = hunt;
        IReadOnlySet<int> ignored = _unreachableHuntTargets.SnapshotIgnoredObjectIds(_time);
        if (ignored.Count == 0)
            return false;

        return TryPickAttackTarget(null, FightMotor.MeleePickRange, out int visible)
            && _unreachableHuntTargets.IsIgnored(visible, _time);
    }

    public void SetAttackReachable(int targetObjectId, bool reachable)
    {
        if (!reachable)
            _unreachableHuntTargets.Ignore(targetObjectId, QaUnreachableHuntTargetIgnore.DefaultIgnoreTtl, _time);
    }

    public void SetTargetAlive(int targetObjectId, bool alive)
    {
        if (_entities.TryGetValue(targetObjectId, out var e))
            _entities[targetObjectId] = e with { Alive = alive };
    }

    public void AddAttackTarget(int objectId, int x, int y, int z, bool attackable = true) =>
        _entities[objectId] = new SimEntity(objectId, x, y, z, true, attackable);

    public async Task DelayAsync(TimeSpan delay, CancellationToken ct)
    {
        _time.Advance(delay);
        await Task.Yield();
        ct.ThrowIfCancellationRequested();
    }

    readonly record struct SimAttack(int AttackerObjectId);
    readonly record struct SimEntity(int ObjectId, int X, int Y, int Z, bool Alive, bool Attackable);

    public readonly record struct MoveCommand(int DestX, int DestY, int DestZ);
    public readonly record struct MoveLeg(int X, int Y, int Z);
}