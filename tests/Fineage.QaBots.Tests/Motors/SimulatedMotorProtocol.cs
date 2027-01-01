using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.QaBots.Motors;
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
    long _adena = 100;
    int _itemCount;
    readonly List<MoveCommand> _moves = [];
    readonly Queue<SimAttack> _attacks = new();
    readonly HashSet<ulong> _damagedTargets = [];
    readonly Dictionary<int, SimEntity> _entities = new();
    bool _respondToMoves = true;
    readonly Queue<MoveLeg> _pendingLegs = new();
    int _lastMoveStateFrame;

    public SimulatedMotorProtocol(FakeTimeProvider time)
    {
        _time = time;
        SelfObjectId = 1001;
        _entities[SelfObjectId] = new SimEntity(SelfObjectId, -71350, 258298, -3104, true, false);
        _entities[2002] = new SimEntity(2002, -71300, 258280, -3104, true, true);
    }

    public int SelfObjectId { get; }
    public TimeProvider Time => _time;
    public float MoveSpeed => MotorGeometry.DefaultMoveSpeed;
    public bool IsDisconnected { get; set; }
    public int FrameCount => _frameCount;
    public int KillsBySelf => 0;
    public bool IsSitting => _sitting;
    public IReadOnlyList<MoveCommand> Moves => _moves;

    public void SetPosition(int x, int y, int z)
    {
        var self = _entities[SelfObjectId];
        _entities[SelfObjectId] = self with { X = x, Y = y, Z = z };
    }

    public void SetRespondToMoves(bool respond) => _respondToMoves = respond;

    public void SetScriptedLegs(IReadOnlyList<MoveLeg> legs)
    {
        _pendingLegs.Clear();
        foreach (var leg in legs)
            _pendingLegs.Enqueue(leg);
    }

    public void EnqueueIncomingAttack(int attackerObjectId) => _attacks.Enqueue(new SimAttack(attackerObjectId));

    public void EnqueueSelfHpDrop() => _attacks.Enqueue(new SimAttack(0));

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

    public void NoteObservationFrames() => _frameCount++;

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

    public Task<bool> SendSelectAndAttackAsync(int targetObjectId, CancellationToken ct)
    {
        _damagedTargets.Add((ulong)targetObjectId);
        _frameCount++;
        return Task.FromResult(true);
    }

    public Task<bool> SendPickupAsync(int groundObjectId, CancellationToken ct)
    {
        _itemCount++;
        return Task.FromResult(true);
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
        code = null;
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
        _ = maxRange;
        return null;
    }

    public bool ObserveInventoryGrew(long adenaBefore, int itemsBefore) =>
        _adena > adenaBefore || _itemCount > itemsBefore;

    public bool TryPickAttackTarget(int? templateId, int maxRange, out int targetObjectId)
    {
        _ = templateId;
        _ = maxRange;
        targetObjectId = 2002;
        return _entities[2002].Alive;
    }

    public bool IsAttackTargetAlive(int targetObjectId) =>
        _entities.TryGetValue(targetObjectId, out var e) && e.Alive;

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