using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Brain;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Director;

public interface IQaDirectorBudget
{
    bool TryBeginCall(
        int maxCallsPerHour,
        long maxTokensPerHour,
        int maxCallsPerDay,
        long maxTokensPerDay,
        int estimatedTokens,
        out string? reason);

    void CompleteSuccessfulCall(int promptTokens, int completionTokens);

    void AddTokenUsage(int promptTokens, int completionTokens);

    void AbortCall();

    void AcknowledgeHttpCall();
}

public sealed class QaDirectorService
{
    public static readonly TimeSpan ActiveGoalTtl = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan HttpFailureBackoffBase = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan HttpFailureBackoffCap = TimeSpan.FromMinutes(30);

    readonly Func<IQaLlmDirector?> _directorFactory;
    readonly IQaDirectorBudget _budget;
    readonly Func<QaDirectorRuntimeSettings> _settings;
    readonly TimeProvider _time;
    readonly Action<QaDirectorTelemetry>? _telemetry;

    public QaDirectorService(
        Func<IQaLlmDirector?> directorFactory,
        IQaDirectorBudget budget,
        Func<QaDirectorRuntimeSettings> settings,
        TimeProvider? time = null,
        Action<QaDirectorTelemetry>? telemetry = null)
    {
        _directorFactory = directorFactory;
        _settings = settings;
        _budget = budget;
        _time = time ?? TimeProvider.System;
        _telemetry = telemetry;
    }

    public QaDirectorRuntimeSettings CurrentSettings() => _settings();

    public DateTimeOffset GetUtcNow() => _time.GetUtcNow();

    public bool ShouldScheduleCall(
        QaWorldSnapshot snap,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        BotPerceptionSnapshot perception,
        out QaDirectorTrigger trigger,
        out string triggerDetail)
    {
        QaDirectorRuntimeSettings settings = _settings();
        QaDirectorGoalApplicator.ExpireActiveGoalIfNeeded(state, snap, config, settings, _time.GetUtcNow());

        DateTimeOffset now = _time.GetUtcNow();
        QaDirectorTriggerPolicy.SyncObservedState(snap, config, state, perception, now);

        if (!settings.Enabled)
        {
            trigger = QaDirectorTrigger.None;
            triggerDetail = "";
            return false;
        }

        return QaDirectorTriggerPolicy.TryBuildTrigger(
            snap,
            config,
            state,
            perception,
            now,
            out trigger,
            out triggerDetail);
    }

    public async Task<QaDirectorCallResult> ExecuteCallAsync(
        QaBehaviorContext ctx,
        QaWorldSnapshot snap,
        BotPerceptionSnapshot perception,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        QaDirectorTrigger trigger,
        string triggerDetail,
        CancellationToken ct)
    {
        QaDirectorRuntimeSettings settings = _settings();
        DateTimeOffset now = _time.GetUtcNow();

        if (state.DirectorBackoffUntilUtc > now)
        {
            return QaDirectorCallResult.Skipped("backoff");
        }

        if (!settings.Enabled)
            return QaDirectorCallResult.Skipped("disabled");

        IQaLlmDirector? director = _directorFactory();
        if (director is null or OfflineQaLlmDirector)
            return QaDirectorCallResult.Skipped("offline");

        state.DirectorLastCallUtc = now;
        QaDirectorTriggerPolicy.ConsumeTriggerSideEffects(state, trigger, snap, perception, now);
        if (trigger == QaDirectorTrigger.PeriodicFallback)
            state.DirectorLastPeriodicUtc = now;

        string compact = QaDirectorCompactJson.Build(perception, trigger, triggerDetail);
        int estimatedTokens = QaDirectorCompactJson.EstimateTokens(compact) + 512;
        if (!_budget.TryBeginCall(
                settings.MaxCallsPerHour,
                settings.MaxTokensPerHour,
                settings.MaxCallsPerDay,
                settings.MaxTokensPerDay,
                estimatedTokens,
                out string? budgetReason))
        {
            PublishTelemetry(new QaDirectorTelemetry(now, trigger.ToString(), null, null, false, budgetReason));
            return QaDirectorCallResult.Skipped(budgetReason ?? "budget");
        }

        var callStarted = now;
        string? raw;
        try
        {
            raw = await director.RequestGoalJsonAsync(compact, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _budget.AbortCall();
            throw;
        }
        catch (Exception ex)
        {
            _budget.AcknowledgeHttpCall();
            state.DirectorConsecutiveHttpFailures++;
            state.DirectorBackoffUntilUtc = now + ComputeHttpFailureBackoff(state.DirectorConsecutiveHttpFailures);
            string msg = ex.Message;
            Console.Error.WriteLine($"[qa-director] bot {ctx.Bot.BotId} HTTP failed: {msg}");
            PublishTelemetry(new QaDirectorTelemetry(callStarted, trigger.ToString(), null, _time.GetUtcNow() - callStarted, false, msg));
            return QaDirectorCallResult.Failed(msg);
        }

        _budget.AcknowledgeHttpCall();

        if (string.IsNullOrWhiteSpace(raw))
        {
            state.DirectorConsecutiveHttpFailures++;
            state.DirectorBackoffUntilUtc = now + ComputeHttpFailureBackoff(state.DirectorConsecutiveHttpFailures);
            PublishTelemetry(new QaDirectorTelemetry(callStarted, trigger.ToString(), null, _time.GetUtcNow() - callStarted, false, "empty response"));
            return QaDirectorCallResult.Failed("empty response");
        }

        var validationContext = QaDirectorGoalValidator.BuildContext(perception, config, snap);
        if (!QaDirectorGoalValidator.TryParseAndValidate(raw, validationContext, perception, out QaDirectorGoal? goal, out string? error))
        {
            state.DirectorConsecutiveHttpFailures++;
            state.DirectorBackoffUntilUtc = now + ComputeHttpFailureBackoff(state.DirectorConsecutiveHttpFailures);
            Console.Error.WriteLine($"[qa-director] bot {ctx.Bot.BotId} rejected goal: {error}");
            PublishTelemetry(new QaDirectorTelemetry(callStarted, trigger.ToString(), null, _time.GetUtcNow() - callStarted, false, error));
            return QaDirectorCallResult.Failed(error ?? "rejected");
        }

        state.DirectorConsecutiveHttpFailures = 0;
        state.DirectorBackoffUntilUtc = default;
        TimeSpan latency = _time.GetUtcNow() - callStarted;
        PublishTelemetry(new QaDirectorTelemetry(callStarted, trigger.ToString(), goal, latency, true, null));
        return QaDirectorCallResult.Success(goal!, latency);
    }

    public static TimeSpan ComputeHttpFailureBackoff(int consecutiveFailures)
    {
        if (consecutiveFailures <= 0)
            return HttpFailureBackoffBase;

        double scaled = HttpFailureBackoffBase.TotalMilliseconds * Math.Pow(2, consecutiveFailures - 1);
        return TimeSpan.FromMilliseconds(Math.Min(HttpFailureBackoffCap.TotalMilliseconds, scaled));
    }

    void PublishTelemetry(QaDirectorTelemetry t) => _telemetry?.Invoke(t);
}

public sealed record QaDirectorRuntimeSettings(
    bool Enabled,
    int MaxCallsPerHour,
    long MaxTokensPerHour,
    int MaxCallsPerDay,
    long MaxTokensPerDay);

public sealed record QaDirectorTelemetry(
    DateTimeOffset At,
    string Trigger,
    QaDirectorGoal? Goal,
    TimeSpan? Latency,
    bool Ok,
    string? Error);

public sealed class QaDirectorCallResult
{
    public string Outcome { get; init; } = "";
    public QaDirectorGoal? Goal { get; init; }
    public TimeSpan? Latency { get; init; }

    public static QaDirectorCallResult Skipped(string reason) => new() { Outcome = reason };
    public static QaDirectorCallResult Failed(string reason) => new() { Outcome = reason };
    public static QaDirectorCallResult Success(QaDirectorGoal goal, TimeSpan latency) =>
        new() { Outcome = "ok", Goal = goal, Latency = latency };
}