using Fineage.QaBots.Navigation;

namespace Fineage.QaBots.Motors;

/// <summary>Serializes movement/combat/sit/loot so only one motor commands the protocol client at a time.</summary>
public sealed class MotorArbiter
{
    readonly IMotorProtocol _protocol;
    readonly MoveToMotor _move;
    readonly FightMotor _fight;
    readonly SemaphoreSlim _gate = new(1, 1);
    volatile int _activeGeneration;
    CancellationTokenSource? _preemptCts;
    MotorPriority _runningPriority = MotorPriority.Goal;

    public MotorArbiter(
        IMotorProtocol protocol,
        IWorldRouteGatekeeperTravel? worldGatekeepers = null,
        StuckLocationTracker? hotspotTracker = null)
    {
        _protocol = protocol;
        _move = new MoveToMotor(protocol, worldGatekeepers, hotspotTracker: hotspotTracker);
        _fight = new FightMotor(protocol, _move);
    }

    public StuckPositionLog StuckLog => _move.StuckLog;

    public IMotorProtocol Protocol => _protocol;

    public async Task<MoveResult> MoveApproachHopAsync(int x, int y, int z, CancellationToken ct)
    {
        MoveResult result = await RunExclusiveAsync(
            MotorPriority.Goal,
            preempt => _move.RunSingleHopAsync(x, y, z, preempt),
            ct);
        if (result.Kind is MoveResultKind.Blocked or MoveResultKind.Refused)
            await Task.Delay(MoveToMotor.FailureBackoff, ct);
        return result;
    }

    public async Task<MoveResult> MoveToAsync(int x, int y, int z, CancellationToken ct, MotorPriority priority = MotorPriority.Goal)
    {
        MoveResult result = await RunExclusiveAsync(
            priority,
            async preempt => await _move.RunAsync(x, y, z, preempt, OnMoveInterruptedAsync),
            ct);
        if (result.Kind is MoveResultKind.Blocked or MoveResultKind.Refused)
            await Task.Delay(MoveToMotor.FailureBackoff, ct);
        return result;
    }

    public async Task<MoveResult> HuntOnceAsync(
        int? fightTemplateId,
        CancellationToken ct,
        (int X, int Y, int Z)? approachAnchor = null) =>
        await RunExclusiveAsync(
            MotorPriority.Goal,
            preempt => _fight.HuntOnceAsync(fightTemplateId, preempt, approachAnchor),
            ct);

    public async Task<MoveResult> HuntOnceAsync(QaHuntSliceContext hunt, CancellationToken ct) =>
        await RunExclusiveAsync(
            MotorPriority.Goal,
            preempt => _fight.HuntOnceAsync(hunt, preempt),
            ct);

    public Task<RestMotorOutcome> RunRestAsync(RestThresholds thresholds, CancellationToken ct) =>
        RunExclusivePassiveAsync(
            MotorPriority.Rest,
            async token => await new RestMotor(_protocol).RunRestSessionAsync(thresholds, token),
            ct);

    public Task<int> RunLootAsync(CancellationToken ct) =>
        RunExclusivePassiveAsync(
            MotorPriority.LootOwnDrops,
            async token => await new LootMotor(_protocol, _move).LootOwnDropsAsync(token),
            ct);

    public Task<bool> RunReactiveDefenseAsync(int? attackerObjectId, CancellationToken ct) =>
        RunExclusivePassiveBoolAsync(
            MotorPriority.ReactiveDefense,
            async token => await new ReactiveDefenseMotor(_protocol).DefendAsync(attackerObjectId, token),
            ct);

    async Task<bool> RunExclusivePassiveBoolAsync(
        MotorPriority priority,
        Func<CancellationToken, Task<bool>> motor,
        CancellationToken outerCt)
    {
        bool result = false;
        await RunExclusiveAsync(
            priority,
            async token =>
            {
                result = await motor(token);
                return MoveResult.Arrived($"defense={result}");
            },
            outerCt);
        return result;
    }

    async Task<RestMotorOutcome> RunExclusivePassiveAsync(
        MotorPriority priority,
        Func<CancellationToken, Task<RestMotorOutcome>> motor,
        CancellationToken outerCt)
    {
        RestMotorOutcome result = RestMotorOutcome.Timeout;
        await RunExclusiveAsync(
            priority,
            async token =>
            {
                result = await motor(token);
                return MoveResult.Arrived($"rest={result}");
            },
            outerCt);
        return result;
    }

    async Task<int> RunExclusivePassiveAsync(
        MotorPriority priority,
        Func<CancellationToken, Task<int>> motor,
        CancellationToken outerCt)
    {
        int result = 0;
        await RunExclusiveAsync(
            priority,
            async token =>
            {
                result = await motor(token);
                return MoveResult.Arrived($"loot={result}");
            },
            outerCt);
        return result;
    }

    async Task<MoveResult?> OnMoveInterruptedAsync(CancellationToken ct)
    {
        var defense = new ReactiveDefenseMotor(_protocol);
        await defense.DefendAsync(null, ct);
        return MoveResult.Interrupted("reactive defense engaged");
    }

    async Task<MoveResult> RunExclusiveAsync(
        MotorPriority priority,
        Func<CancellationToken, Task<MoveResult>> motor,
        CancellationToken outerCt)
    {
        await _gate.WaitAsync(outerCt);
        try
        {
            int generation = Interlocked.Increment(ref _activeGeneration);
            _runningPriority = priority;
            _preemptCts?.Cancel();
            _preemptCts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
            var ct = _preemptCts.Token;
            try
            {
                return await motor(ct);
            }
            catch (OperationCanceledException) when (!outerCt.IsCancellationRequested)
            {
                return MoveResult.Interrupted("preempted by higher-priority motor");
            }
            finally
            {
                if (generation == _activeGeneration)
                {
                    _runningPriority = MotorPriority.Goal;
                    _preemptCts.Dispose();
                    _preemptCts = null;
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>For tests: second caller should block until the first completes, or return Interrupted when preempted.</summary>
    public async Task<MoveResult> RunSerializedProbeAsync(
        MotorPriority priority,
        Func<CancellationToken, Task<MoveResult>> motor,
        CancellationToken ct) =>
        await RunExclusiveAsync(priority, motor, ct);

    public bool TryPreemptForTest(MotorPriority higherPriority)
    {
        if (higherPriority <= _runningPriority)
            return false;
        _preemptCts?.Cancel();
        return true;
    }
}