using System.Collections.Concurrent;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Brain;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Director;

/// <summary>Non-blocking director: at most one in-flight LLM call per bot id.</summary>
public sealed class QaDirectorDeferredHost : IQaDirectorHost
{
    readonly Func<QaDirectorService?> _serviceFactory;
    readonly ConcurrentDictionary<int, InFlight> _inFlight = new();

    public QaDirectorDeferredHost(Func<QaDirectorService?> serviceFactory) =>
        _serviceFactory = serviceFactory;

    public void ExpireGoalsIfNeeded(
        QaWorldSnapshot snap,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state)
    {
        QaDirectorService? service = _serviceFactory();
        if (service is null)
        {
            QaDirectorGoalApplicator.ClearDirectorGoal(state);
            state.DirectorPendingGoal = null;
            return;
        }

        QaDirectorGoalApplicator.ExpireActiveGoalIfNeeded(
            state,
            snap,
            config,
            service.CurrentSettings(),
            service.GetUtcNow());
    }

    public ValueTask<QaDirectorGoal?> TryRequestGoalAsync(
        QaBehaviorContext ctx,
        QaWorldSnapshot snap,
        BotPerceptionSnapshot perception,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        CancellationToken ct)
    {
        QaDirectorService? service = _serviceFactory();
        if (service is null)
            return ValueTask.FromResult<QaDirectorGoal?>(null);

        ExpireGoalsIfNeeded(snap, config, state);

        if (_inFlight.ContainsKey(ctx.Bot.BotId))
            return ValueTask.FromResult<QaDirectorGoal?>(null);

        if (!service.ShouldScheduleCall(snap, config, state, perception, out QaDirectorTrigger trigger, out string detail))
            return ValueTask.FromResult<QaDirectorGoal?>(null);

        var inflight = new InFlight();
        if (!_inFlight.TryAdd(ctx.Bot.BotId, inflight))
            return ValueTask.FromResult<QaDirectorGoal?>(null);

        inflight.Task = RunAsync(service, ctx, snap, perception, config, state, trigger, detail);
        return ValueTask.FromResult<QaDirectorGoal?>(null);
    }

    async Task RunAsync(
        QaDirectorService service,
        QaBehaviorContext ctx,
        QaWorldSnapshot snap,
        BotPerceptionSnapshot perception,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        QaDirectorTrigger trigger,
        string detail)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            QaDirectorCallResult result = await service.ExecuteCallAsync(
                ctx,
                snap,
                perception,
                config,
                state,
                trigger,
                detail,
                cts.Token).ConfigureAwait(false);

            if (result.Goal is not null)
                state.DirectorPendingGoal = result.Goal;
        }
        catch
        {
            /* logged in service */
        }
        finally
        {
            _inFlight.TryRemove(ctx.Bot.BotId, out _);
        }
    }

    public bool TryTakePendingGoal(
        QaWorldSnapshot snap,
        BotPerceptionSnapshot perception,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        out QaDirectorGoal? goal)
    {
        goal = state.DirectorPendingGoal;
        if (goal is null)
            return false;

        if (!QaDirectorGoalValidator.IsGoalStillValid(goal, snap, perception, config))
        {
            state.DirectorPendingGoal = null;
            goal = null;
            return false;
        }

        state.DirectorPendingGoal = null;
        return true;
    }

    public bool IsCallInFlight(int botId) => _inFlight.ContainsKey(botId);

    sealed class InFlight
    {
        public Task? Task { get; set; }
    }
}