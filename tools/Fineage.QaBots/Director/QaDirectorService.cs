using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Brain;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Director;

public interface IQaDirectorBudget
{
    bool TryAcquireCall(int maxCallsPerHour, long maxTokensPerHour, int maxCallsPerDay, long maxTokensPerDay, int estimatedTokens, out string? reason);
    void RecordActualTokens(int promptTokens, int completionTokens);
}

public sealed class QaDirectorService
{
    readonly IQaLlmDirector _director;
    readonly IQaDirectorBudget _budget;
    readonly Func<QaDirectorRuntimeSettings> _settings;
    readonly TimeProvider _time;

    public QaDirectorService(
        IQaLlmDirector director,
        IQaDirectorBudget budget,
        Func<QaDirectorRuntimeSettings> settings,
        TimeProvider? time = null)
    {
        _director = director;
        _budget = budget;
        _settings = settings;
        _time = time ?? TimeProvider.System;
    }

    public async ValueTask<QaDirectorGoal?> TryRequestGoalAsync(
        QaBehaviorContext ctx,
        QaWorldSnapshot snap,
        BotPerceptionSnapshot perception,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        CancellationToken ct)
    {
        QaDirectorRuntimeSettings settings = _settings();
        if (!settings.Enabled)
            return null;

        DateTimeOffset now = _time.GetUtcNow();
        if (!QaDirectorTriggerPolicy.ShouldRequestGoal(
                snap,
                config,
                state,
                perception,
                now,
                out QaDirectorTrigger trigger,
                out string triggerDetail))
        {
            return null;
        }

        string compact = QaDirectorCompactJson.Build(perception, trigger, triggerDetail);
        int estimatedTokens = QaDirectorCompactJson.EstimateTokens(compact) + 200;
        if (!_budget.TryAcquireCall(
                settings.MaxCallsPerHour,
                settings.MaxTokensPerHour,
                settings.MaxCallsPerDay,
                settings.MaxTokensPerDay,
                estimatedTokens,
                out _))
        {
            return null;
        }

        state.DirectorLastCallUtc = now;
        state.DirectorLastLevel = snap.Level;
        state.DirectorRegionHash = QaDirectorTriggerPolicy.ComputeRegionHash(snap, perception);
        if (trigger == QaDirectorTrigger.PeriodicFallback)
            state.DirectorLastPeriodicUtc = now;
        state.DirectorSliceStallSignal = false;

        string? raw;
        try
        {
            raw = await _director.RequestGoalJsonAsync(compact, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[qa-director] bot {ctx.Bot.BotId} HTTP failed: {ex.Message}");
            return null;
        }

        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var validationContext = QaDirectorGoalValidator.BuildContext(snap, perception);
        if (!QaDirectorGoalValidator.TryParseAndValidate(raw, validationContext, snap, out QaDirectorGoal? goal, out string? error))
        {
            Console.Error.WriteLine($"[qa-director] bot {ctx.Bot.BotId} rejected goal: {error}");
            return null;
        }

        return goal;
    }
}

public sealed record QaDirectorRuntimeSettings(
    bool Enabled,
    int MaxCallsPerHour,
    long MaxTokensPerHour,
    int MaxCallsPerDay,
    long MaxTokensPerDay);