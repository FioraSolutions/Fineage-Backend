using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Brain;

/// <summary>
/// Deterministic autonomous grind loop composing Phase 2c behaviors (zero LLM).
/// </summary>
public sealed class AutonomousProgressionBehavior : IQaBehavior
{
    public string Name => "autonomous_progression";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        var config = BuildConfig(ctx);
        long requiredBuyAdena = ComputeRequiredBuyAdena(config);
        var state = new QaAutonomousBrainPolicyState();
        Random timingRng = QaHumanTiming.CreateTimingRng(ctx.Scenario.Seed, ctx.Bot.BotId);

        DateTimeOffset deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(ctx.Scenario.DurationSeconds);
        var fight = new FightNpcBehavior();
        var buy = new BuyMerchantSupplyBehavior();
        var newbieShots = new NewbieSoulshotQuestBehavior();
        var relocate = new QaLoadtestRelocateBehavior();
        QaWorldSnapshot snap;

        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            snap = await ctx.Channel.ObserveAsync(ct);
            state.LastExp = snap.Exp;
            state.LastShotStack = QaShotSupply.CountShotStack(snap, config);

            var decision = QaAutonomousBrainPolicy.Decide(snap, config, state, requiredBuyAdena, out QaActionResult? terminal);
            QaAutonomousBrainPolicy.RecordDecision(state, decision);

            if (terminal is not null)
                return AppendBrainLog(terminal, state);

            if (decision.Mode == QaAutonomousBrainMode.StopRun)
                return AppendBrainLog(new QaActionResult.Ok("autonomous loop stop"), state);

            QaActionResult stepResult = decision.Mode switch
            {
                QaAutonomousBrainMode.Respawn => await RunRespawnAsync(ctx, state, ct),
                QaAutonomousBrainMode.Recover => await RunRecoverAsync(ctx, config, state, ct),
                QaAutonomousBrainMode.ReturnToHunt => await RunReturnAsync(ctx, config, relocate, ct),
                QaAutonomousBrainMode.Rest => await RunRestSliceAsync(ctx, ct),
                QaAutonomousBrainMode.BuySoulshots => await RunBuyAsync(ctx, config, buy, ct),
                QaAutonomousBrainMode.NewbieSoulshotQuest => await newbieShots.ExecuteAsync(ctx, ct),
                QaAutonomousBrainMode.EnsureSoulshots => await RunEnsureShotsAsync(ctx, config, state, ct),
                QaAutonomousBrainMode.ChangeHuntingGround => await RunReturnAsync(ctx, config, relocate, ct),
                QaAutonomousBrainMode.Hunt => await RunHuntOnceAsync(ctx, config, fight, ct),
                _ => new QaActionResult.Ok($"skip {decision.Mode}"),
            };

            if (stepResult is QaActionResult.ConfigurationError or QaActionResult.Stopped or QaActionResult.Refused
                or QaActionResult.Timeout)
                return AppendBrainLog(stepResult, state);

            await QaHumanTiming.DelayAsync(
                timingRng,
                decision.Mode == QaAutonomousBrainMode.Hunt ? QaHumanTiming.AfterCombat : QaHumanTiming.BetweenDecisions,
                ct);
        }

        snap = await ctx.Channel.ObserveAsync(ct);
        if (snap.Level >= config.TargetLevel)
            return AppendBrainLog(new QaActionResult.Ok($"level {snap.Level} >= {config.TargetLevel}"), state);

        return AppendBrainLog(
            new QaActionResult.Timeout(
                $"autonomous progression ended before target level {config.TargetLevel} (L{snap.Level})"),
            state);
    }

    static QaAutonomousBrainConfig BuildConfig(QaBehaviorContext ctx)
    {
        var step = ctx.CurrentStep;
        return new QaAutonomousBrainConfig
        {
            PreferredHuntingGroundId = step?.HuntingGroundId ?? ctx.Scenario.HuntingGroundId,
            TargetLevel = step?.TargetLevel ?? ctx.Scenario.TargetLevel ?? 6,
            ShotItemId = step?.ShotItemId ?? 1835,
            MinShotStack = 50,
            BuyCount = step?.BuyCount ?? 200,
            MerchantNpcTemplateId = step?.MerchantNpcTemplateId,
            BuyListId = step?.BuyListId,
            BuyItemId = step?.BuyItemId ?? step?.ShotItemId ?? 1835,
        };
    }

    static long ComputeRequiredBuyAdena(QaAutonomousBrainConfig config)
    {
        if (config.MerchantNpcTemplateId is null || config.BuyListId is null || config.BuyItemId is null)
            return 0;
        var oracle = new AcisShopPriceOracle(AcisClassSkillOracle.FindRepoRoot());
        int unit = oracle.RequirePrice(config.BuyListId.Value, config.BuyItemId.Value);
        return (long)unit * config.BuyCount;
    }

    static async Task<QaActionResult> RunRespawnAsync(
        QaBehaviorContext ctx,
        QaAutonomousBrainPolicyState state,
        CancellationToken ct)
    {
        var channel = ctx.Channel as QaActionChannel
            ?? throw new InvalidOperationException("autonomous_progression requires QaActionChannel");
        var result = await channel.ReviveToVillageAsync(ctx.CommandBudget, ct);
        if (result is QaActionResult.Ok)
            state.DeathRecoveryPhase = QaDeathRecoveryPhase.Recovering;
        return result;
    }

    static async Task<QaActionResult> RunRecoverAsync(
        QaBehaviorContext ctx,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        CancellationToken ct)
    {
        QaWorldSnapshot snap = await ctx.Channel.ObserveAsync(ct);
        if (QaAutonomousBrainPolicy.HpFraction(snap) >= config.RestStopHpFraction)
        {
            state.DeathRecoveryPhase = QaDeathRecoveryPhase.Returning;
            return new QaActionResult.Ok("recovered hp");
        }

        var rest = new RestBehavior();
        var result = await rest.ExecuteAsync(ctx, ct);
        snap = await ctx.Channel.ObserveAsync(ct);
        if (QaAutonomousBrainPolicy.HpFraction(snap) >= config.RestStopHpFraction)
            state.DeathRecoveryPhase = QaDeathRecoveryPhase.Returning;
        return result;
    }

    static async Task<QaActionResult> RunReturnAsync(
        QaBehaviorContext ctx,
        QaAutonomousBrainConfig config,
        QaLoadtestRelocateBehavior relocate,
        CancellationToken ct)
    {
        var prior = ctx.CurrentStep;
        ctx.CurrentStep = new QaScenarioStep
        {
            Waypoints =
            [
                new QaWaypoint
                {
                    X = ctx.Scenario.SpawnX,
                    Y = ctx.Scenario.SpawnY,
                    Z = ctx.Scenario.SpawnZ
                }
            ],
            HuntingGroundId = config.PreferredHuntingGroundId ?? ctx.Scenario.HuntingGroundId,
        };
        try
        {
            QaActionResult result = QaAutonomousReturnPath.PreferLoadtestTeleport(ctx.Scenario)
                ? await relocate.ExecuteAsync(ctx, ct)
                : await new MoveToBehavior().ExecuteAsync(ctx, ct);
            if (result is QaActionResult.Ok)
                ctx.ProgressCounter++;

            return result;
        }
        finally
        {
            ctx.CurrentStep = prior;
        }
    }

    static async Task<QaActionResult> RunRestSliceAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        var rest = new RestBehavior();
        return await rest.ExecuteAsync(ctx, ct);
    }

    static async Task<QaActionResult> RunBuyAsync(
        QaBehaviorContext ctx,
        QaAutonomousBrainConfig config,
        BuyMerchantSupplyBehavior buy,
        CancellationToken ct)
    {
        var prior = ctx.CurrentStep;
        ctx.CurrentStep = new QaScenarioStep
        {
            MerchantNpcTemplateId = config.MerchantNpcTemplateId,
            BuyListId = config.BuyListId,
            BuyItemId = config.BuyItemId,
            BuyCount = config.BuyCount,
        };
        try
        {
            return await buy.ExecuteAsync(ctx, ct);
        }
        finally
        {
            ctx.CurrentStep = prior;
        }
    }

    static async Task<QaActionResult> RunEnsureShotsAsync(
        QaBehaviorContext ctx,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        CancellationToken ct)
    {
        var channel = ctx.Channel as QaActionChannel
            ?? throw new InvalidOperationException("autonomous_progression requires QaActionChannel");
        QaWorldSnapshot snap = await channel.ObserveAsync(ct);
        int shotItemId = QaShotSupply.ResolveAutoShotItemId(snap, config);
        var enable = await channel.EnableAutoSoulshotAsync(shotItemId, enable: true, ctx.CommandBudget, ct);
        if (enable is not QaActionResult.Ok)
            return enable;

        state.AutoSoulshotEnabled = true;
        ctx.ProgressCounter++;
        return new QaActionResult.Ok("auto soulshot enabled");
    }

    static async Task<QaActionResult> RunHuntOnceAsync(
        QaBehaviorContext ctx,
        QaAutonomousBrainConfig config,
        FightNpcBehavior fight,
        CancellationToken ct)
    {
        QaWorldSnapshot snap = await ctx.Channel.ObserveAsync(ct);
        string groundId = ctx.CurrentStep?.HuntingGroundId ?? config.PreferredHuntingGroundId ?? ctx.Scenario.HuntingGroundId
            ?? HuntingGroundSelector.SelectForLevel(snap.Level, null).Id;
        var ground = HuntingGroundSelector.SelectForLevel(snap.Level, groundId);
        int mobId = HuntingGroundSelector.PrimaryMobId(ground);

        var prior = ctx.CurrentStep;
        ctx.CurrentStep = new QaScenarioStep { FightNpcTemplateId = mobId };
        try
        {
            return await fight.ExecuteAsync(ctx, ct);
        }
        finally
        {
            ctx.CurrentStep = prior;
        }
    }

    static QaActionResult AppendBrainLog(QaActionResult result, QaAutonomousBrainPolicyState state)
    {
        string tail = state.ImportantEvents.Count == 0
            ? ""
            : " | brain_events=" + string.Join(
                ";",
                state.ImportantEvents.Select(e => $"{e.Mode}:{e.Reason}"));
        return result switch
        {
            QaActionResult.Ok ok => ok with { Detail = ok.Detail + tail },
            QaActionResult.Stopped s => s with { Detail = s.Detail + tail },
            QaActionResult.ConfigurationError c => c with { Detail = c.Detail + tail },
            QaActionResult.Timeout t => t with { Detail = t.Detail + tail },
            QaActionResult.Refused r => r with { Detail = r.Detail + tail },
            _ => result,
        };
    }
}