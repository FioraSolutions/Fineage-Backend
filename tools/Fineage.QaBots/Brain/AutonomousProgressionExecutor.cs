using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Motors;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Director;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Brain;

/// <summary>
/// One autonomous slice: motor priorities (dead → defense → loot → rest → supply → goal) via <see cref="MotorArbiter"/>.
/// </summary>
public sealed class AutonomousProgressionExecutor
{
    public const string SliceDetail = "autonomous_progression_slice";
    public const string SliceZeroProgressDetail = "autonomous_progression_slice_zero_progress";

    public async Task<QaActionResult> RunSliceAsync(
        QaBehaviorContext ctx,
        QaAutonomousBrainPolicyState state,
        DateTimeOffset sliceEndsAt,
        CancellationToken ct)
    {
        var channel = ctx.Channel as QaActionChannel
            ?? throw new InvalidOperationException("autonomous_progression requires QaActionChannel");
        QaWorldSnapshot snap = await channel.ObserveAsync(ct);
        var config = BuildConfig(ctx, snap, state);
        long requiredBuyAdena = ComputeRequiredBuyAdena(config);
        Random timingRng = QaHumanTiming.CreateTimingRng(ctx.Scenario.Seed, ctx.Bot.BotId);
        DateTimeOffset runDeadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(ctx.Scenario.DurationSeconds);
        DateTimeOffset deadline = sliceEndsAt < runDeadline ? sliceEndsAt : runDeadline;

        var fight = new FightNpcBehavior();
        var buy = new BuyMerchantSupplyBehavior();
        var newbieShots = new NewbieSoulshotQuestBehavior();
        var relocate = new QaLoadtestRelocateBehavior();
        BeginSliceProgress(ctx, state, channel);

        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            snap = await channel.ObserveAsync(ct);
            config = BuildConfig(ctx, snap, state);
            requiredBuyAdena = ComputeRequiredBuyAdena(config);

            BotPerceptionSnapshot perception = BotPerceptionProjector.Project(
                ctx,
                snap,
                "motor_slice",
                plan: state.LastMode?.ToString());

            QaDirectorTriggerPolicy.SyncObservedState(snap, config, state, perception, ctx.RunTime.GetUtcNow());

            if (await TryPriorityMotorsAsync(ctx, channel, snap, ct))
                continue;

            state.LastExp = snap.Exp;
            state.LastShotStack = QaShotSupply.CountShotStack(snap, config);
            QaDirectorGoalApplicator.MaybeMarkGoalCompleted(state, snap, config, perception);

            if (ctx.DirectorHost is not null)
            {
                if (ctx.DirectorHost is QaDirectorDeferredHost deferred)
                {
                    deferred.ExpireGoalsIfNeeded(snap, config, state);
                    if (deferred.TryTakePendingGoal(snap, perception, config, state, out QaDirectorGoal? pending)
                        && pending is not null)
                    {
                        QaDirectorGoalApplicator.Apply(state, pending, perception, ctx.RunTime.GetUtcNow());
                        config = BuildConfig(ctx, snap, state);
                        requiredBuyAdena = ComputeRequiredBuyAdena(config);
                    }
                }

                await ctx.DirectorHost.TryRequestGoalAsync(
                    ctx,
                    snap,
                    perception,
                    config,
                    state,
                    ct).ConfigureAwait(false);
            }

            var decision = QaAutonomousBrainPolicy.Decide(snap, config, state, requiredBuyAdena, out QaActionResult? terminal);
            QaAutonomousBrainPolicy.RecordDecision(state, decision);

            if (terminal is not null)
                return AppendBrainLog(terminal, state);

            if (decision.Mode == QaAutonomousBrainMode.StopRun)
                return AppendBrainLog(new QaActionResult.Ok("autonomous loop stop"), state);

            ctx.AutonomousState.ActiveActionLabel = decision.Mode.ToString();
            ctx.ActionDeadline = deadline;
            QaActionResult stepResult = await ExecuteBrainModeAsync(
                ctx,
                config,
                state,
                decision,
                channel,
                fight,
                buy,
                newbieShots,
                relocate,
                ct);

            if (stepResult is QaActionResult.ConfigurationError or QaActionResult.Stopped or QaActionResult.Refused
                or QaActionResult.Timeout)
                return AppendBrainLog(stepResult, state);

            await QaHumanTiming.DelayAsync(
                timingRng,
                decision.Mode == QaAutonomousBrainMode.Hunt ? QaHumanTiming.AfterCombat : QaHumanTiming.BetweenDecisions,
                ct);
        }

        snap = await channel.ObserveAsync(ct);
        if (snap.Level >= config.TargetLevel)
            return AppendBrainLog(new QaActionResult.Ok($"level {snap.Level} >= {config.TargetLevel}"), state);

        if (deadline < runDeadline)
        {
            snap = await channel.ObserveAsync(ct);
            return SliceEndResult(ctx, state, snap);
        }

        return AppendBrainLog(
            new QaActionResult.Timeout(
                $"autonomous progression ended before target level {config.TargetLevel} (L{snap.Level})"),
            state);
    }

    static void BeginSliceProgress(QaBehaviorContext ctx, QaAutonomousBrainPolicyState state, QaActionChannel channel)
    {
        var tracker = ctx.Bot.ObservationLog.Tracker;
        state.SliceStartKills = tracker.KillsBySelf;
        state.SliceStartExp = tracker.SelfExp;
        state.SliceStartProgress = ctx.ProgressCounter;
    }

    static QaActionResult SliceEndResult(QaBehaviorContext ctx, QaAutonomousBrainPolicyState state, QaWorldSnapshot snap)
    {
        if (SliceHadProgress(ctx, state, snap))
            return new QaActionResult.Ok(SliceDetail);
        return new QaActionResult.Timeout(SliceZeroProgressDetail);
    }

    static bool SliceHadProgress(QaBehaviorContext ctx, QaAutonomousBrainPolicyState state, QaWorldSnapshot snap)
    {
        var tracker = ctx.Bot.ObservationLog.Tracker;
        return tracker.KillsBySelf > state.SliceStartKills
            || tracker.SelfExp > state.SliceStartExp
            || ctx.ProgressCounter > state.SliceStartProgress;
    }

    static async Task<bool> TryPriorityMotorsAsync(
        QaBehaviorContext ctx,
        QaActionChannel channel,
        QaWorldSnapshot snap,
        CancellationToken ct)
    {
        var motors = channel.Motors;
        if (QaAutonomousBrainPolicy.IsPlayerDead(snap))
            return false;

        channel.RefreshMotorMonitor();
        if (channel.PollIncomingAttack(out int attacker))
        {
            ctx.AutonomousState.ActiveActionLabel = "reactive_defense";
            await motors.RunReactiveDefenseAsync(attacker > 0 ? attacker : null, ct);
            return true;
        }

        if (channel.PickNearestLootTarget(350) is int lootId)
        {
            if (channel.IsLootPickupBlocked(lootId))
            {
                await Task.Delay(100, ct);
                return false;
            }

            ctx.AutonomousState.ActiveActionLabel = "loot";
            int picked = await motors.RunLootAsync(ct);
            if (picked > 0)
                return true;

            channel.RecordFailedGroundLoot(lootId);
            if (channel.IsLootPickupBlocked(lootId))
                return false;
            if (channel.TryGetGroundItemPosition(lootId, out int gx, out int gy, out int gz))
                channel.GroundLootIgnore.IgnorePosition(gx, gy, gz, channel.Time);
            return false;
        }

        double hp = QaAutonomousBrainPolicy.HpFraction(snap);
        if (hp < RestMotor.MotorDefaults.SitHpFraction)
        {
            ctx.AutonomousState.ActiveActionLabel = "rest";
            await motors.RunRestAsync(RestMotor.MotorDefaults, ct);
            return true;
        }

        if (channel.IsSitting && hp < RestMotor.MotorDefaults.StandHpFraction)
        {
            ctx.AutonomousState.ActiveActionLabel = "rest";
            await motors.RunRestAsync(RestMotor.MotorDefaults, ct);
            return true;
        }

        return false;
    }

    static async Task<QaActionResult> ExecuteBrainModeAsync(
        QaBehaviorContext ctx,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        QaAutonomousBrainDecision decision,
        QaActionChannel channel,
        FightNpcBehavior fight,
        BuyMerchantSupplyBehavior buy,
        NewbieSoulshotQuestBehavior newbieShots,
        QaLoadtestRelocateBehavior relocate,
        CancellationToken ct) =>
        decision.Mode switch
        {
            QaAutonomousBrainMode.Respawn => await RunRespawnAsync(ctx, state, channel, ct),
            QaAutonomousBrainMode.Recover => await RunRecoverAsync(ctx, config, state, channel, ct),
            QaAutonomousBrainMode.ReturnToHunt => await RunReturnAsync(ctx, config, relocate, ct),
            QaAutonomousBrainMode.Rest => await RunRestSliceAsync(ctx, channel, ct),
            QaAutonomousBrainMode.BuySoulshots => await RunBuyAsync(ctx, config, buy, ct),
            QaAutonomousBrainMode.NewbieSoulshotQuest => await newbieShots.ExecuteAsync(ctx, ct),
            QaAutonomousBrainMode.EnsureSoulshots => await RunEnsureShotsAsync(ctx, config, state, channel, ct),
            QaAutonomousBrainMode.ChangeHuntingGround => await RunReturnAsync(ctx, config, relocate, ct),
            QaAutonomousBrainMode.Hunt => await RunHuntOnceAsync(ctx, config, fight, channel, ct),
            _ => new QaActionResult.Ok($"skip {decision.Mode}"),
        };

    static QaAutonomousBrainConfig BuildConfig(
        QaBehaviorContext ctx,
        QaWorldSnapshot snap,
        QaAutonomousBrainPolicyState state)
    {
        var step = ctx.CurrentStep;
        int shotItemId = step?.ShotItemId ?? step?.BuyItemId ?? 1835;
        string? preferredGround = QaDirectorGoalApplicator.ResolvePreferredGroundId(
            state,
            step?.HuntingGroundId ?? ctx.Scenario.HuntingGroundId);
        var config = new QaAutonomousBrainConfig
        {
            PreferredHuntingGroundId = preferredGround,
            TargetLevel = step?.TargetLevel ?? ctx.Scenario.TargetLevel ?? 6,
            ShotItemId = shotItemId,
            MinShotStack = 50,
            BuyCount = step?.BuyCount ?? 200,
            MerchantNpcTemplateId = step?.MerchantNpcTemplateId,
            BuyListId = step?.BuyListId,
            BuyItemId = shotItemId,
        };

        int? directorMerchant = state.DirectorMerchantNpcTemplateId;
        int? directorBuyList = state.DirectorMerchantBuyListId;
        if (directorMerchant is int forcedMerchant
            && QaSpawnNpcAnchorIndex.TryGetNearest(
                forcedMerchant,
                snap.X,
                snap.Y,
                QaSoulshotMerchantResolver.MaxReach2d,
                out _,
                out _,
                out _))
        {
            return new QaAutonomousBrainConfig
            {
                PreferredHuntingGroundId = config.PreferredHuntingGroundId,
                TargetLevel = config.TargetLevel,
                ShotItemId = config.ShotItemId,
                MinShotStack = config.MinShotStack,
                BuyCount = config.BuyCount,
                MerchantNpcTemplateId = forcedMerchant,
                BuyListId = directorBuyList ?? config.BuyListId,
                BuyItemId = shotItemId,
            };
        }

        if (QaSoulshotMerchantResolver.TryResolveNearest(
                snap.X,
                snap.Y,
                shotItemId,
                QaSoulshotMerchantResolver.MaxReach2d,
                out QaSoulshotMerchantOffer offer))
        {
            return new QaAutonomousBrainConfig
            {
                PreferredHuntingGroundId = config.PreferredHuntingGroundId,
                TargetLevel = config.TargetLevel,
                ShotItemId = config.ShotItemId,
                MinShotStack = config.MinShotStack,
                BuyCount = config.BuyCount,
                MerchantNpcTemplateId = offer.NpcTemplateId,
                BuyListId = offer.BuyListId,
                BuyItemId = shotItemId,
            };
        }

        if (config.MerchantNpcTemplateId is int templateId
            && QaSpawnNpcAnchorIndex.TryGetNearest(
                templateId,
                snap.X,
                snap.Y,
                QaSoulshotMerchantResolver.MaxReach2d,
                out _,
                out _,
                out _))
        {
            return config;
        }

        DateTimeOffset blockUntil = ctx.RunTime.GetUtcNow() + QaResupplyCooldown.BuyFailureCooldown;
        if (state.ResupplyBlockedUntil < blockUntil)
            state.ResupplyBlockedUntil = blockUntil;

        return new QaAutonomousBrainConfig
        {
            PreferredHuntingGroundId = config.PreferredHuntingGroundId,
            TargetLevel = config.TargetLevel,
            ShotItemId = config.ShotItemId,
            MinShotStack = config.MinShotStack,
            BuyCount = config.BuyCount,
            BuyItemId = shotItemId,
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
        QaActionChannel channel,
        CancellationToken ct)
    {
        var result = await channel.ReviveToVillageAsync(ctx.CommandBudget, ct);
        if (result is QaActionResult.Ok)
            state.DeathRecoveryPhase = QaDeathRecoveryPhase.Recovering;
        return result;
    }

    static async Task<QaActionResult> RunRecoverAsync(
        QaBehaviorContext ctx,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        QaActionChannel channel,
        CancellationToken ct)
    {
        QaWorldSnapshot snap = await channel.ObserveAsync(ct);
        if (QaAutonomousBrainPolicy.HpFraction(snap) >= config.RestStopHpFraction)
        {
            state.DeathRecoveryPhase = QaDeathRecoveryPhase.Returning;
            return new QaActionResult.Ok("recovered hp");
        }

        var outcome = await channel.Motors.RunRestAsync(RestMotor.MotorDefaults, ct);
        snap = await channel.ObserveAsync(ct);
        if (QaAutonomousBrainPolicy.HpFraction(snap) >= config.RestStopHpFraction)
            state.DeathRecoveryPhase = QaDeathRecoveryPhase.Returning;
        return outcome == RestMotorOutcome.Dead
            ? new QaActionResult.Ok("recovering while dead")
            : new QaActionResult.Ok($"rest {outcome}");
    }

    static async Task<QaActionResult> RunReturnAsync(
        QaBehaviorContext ctx,
        QaAutonomousBrainConfig config,
        QaLoadtestRelocateBehavior relocate,
        CancellationToken ct)
    {
        QaWorldSnapshot snap = await ctx.Channel.ObserveAsync(ct);
        var (hx, hy, hz) = QaHuntingGroundTravel.ResolveHuntAnchor(ctx.Scenario, config, snap.Level);
        var prior = ctx.CurrentStep;
        ctx.CurrentStep = new QaScenarioStep
        {
            Waypoints = [new QaWaypoint { X = hx, Y = hy, Z = hz }],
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

    static async Task<QaActionResult> RunRestSliceAsync(
        QaBehaviorContext ctx,
        QaActionChannel channel,
        CancellationToken ct)
    {
        ctx.AutonomousState.IsResting = true;
        var outcome = await channel.Motors.RunRestAsync(RestMotor.MotorDefaults, ct);
        var snap = await channel.ObserveAsync(ct);
        if (QaAutonomousBrainPolicy.HpFraction(snap) >= RestMotor.MotorDefaults.StandHpFraction)
            ctx.AutonomousState.IsResting = false;
        return new QaActionResult.Ok($"rest {outcome}");
    }

    static async Task<QaActionResult> RunBuyAsync(
        QaBehaviorContext ctx,
        QaAutonomousBrainConfig config,
        BuyMerchantSupplyBehavior buy,
        CancellationToken ct)
    {
        ctx.AutonomousState.ActiveActionLabel = "buy_soulshots";
        DateTimeOffset? priorDeadline = ctx.ActionDeadline;
        ctx.ActionDeadline = ctx.RunTime.GetUtcNow() + QaResupplyCooldown.BuyActionBudget;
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
            const int maxSingleSliceBuyApproach2d = 5000;
            if (config.MerchantNpcTemplateId is int merchantId
                && ctx.Channel is QaActionChannel channel)
            {
                QaWorldSnapshot snap = await channel.ObserveAsync(ct);
                if (QaNpcAnchorCatalog.TryGetNearest(merchantId, snap.X, snap.Y, out int mx, out int my, out int mz))
                {
                    int merchantDist = MotorGeometry.Distance2d(snap.X, snap.Y, mx, my);
                    if (merchantDist > maxSingleSliceBuyApproach2d)
                    {
                        ctx.AutonomousState.ResupplyBlockedUntil =
                            ctx.RunTime.GetUtcNow() + QaResupplyCooldown.BuyFailureCooldown;
                        return new QaActionResult.Ok(
                            $"buy deferred: merchant {merchantId} too far ({merchantDist}u > {maxSingleSliceBuyApproach2d}u) — hunt first");
                    }

                    if (merchantDist > 300)
                    {
                        using var approachBudget = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        approachBudget.CancelAfter(TimeSpan.FromSeconds(20));
                        try
                        {
                            var move = await channel.Motors.MoveToAsync(mx, my, mz, approachBudget.Token)
                                .ConfigureAwait(false);
                            if (move.Kind is MoveResultKind.Blocked or MoveResultKind.Refused)
                            {
                                ctx.AutonomousState.ResupplyBlockedUntil =
                                    ctx.RunTime.GetUtcNow() + QaResupplyCooldown.BuyFailureCooldown;
                                return new QaActionResult.Ok($"buy deferred: merchant approach blocked ({move.Detail})");
                            }
                        }
                        catch (OperationCanceledException) when (approachBudget.IsCancellationRequested && !ct.IsCancellationRequested)
                        {
                            ctx.AutonomousState.ResupplyBlockedUntil =
                                ctx.RunTime.GetUtcNow() + QaResupplyCooldown.BuyFailureCooldown;
                            return new QaActionResult.Ok("buy deferred: merchant_approach_timeout_20s");
                        }
                    }
                }
            }

            using var buyBudget = CancellationTokenSource.CreateLinkedTokenSource(ct);
            buyBudget.CancelAfter(QaResupplyCooldown.BuyActionBudget);
            try
            {
                QaActionResult result = await buy.ExecuteAsync(ctx, buyBudget.Token);
                if (result is QaActionResult.Ok)
                    return result;

                ctx.AutonomousState.ResupplyBlockedUntil =
                    ctx.RunTime.GetUtcNow() + QaResupplyCooldown.BuyFailureCooldown;
                return new QaActionResult.Ok($"buy deferred: {result}");
            }
            catch (OperationCanceledException) when (buyBudget.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                ctx.AutonomousState.ResupplyBlockedUntil =
                    ctx.RunTime.GetUtcNow() + QaResupplyCooldown.BuyFailureCooldown;
                return new QaActionResult.Ok("buy deferred: buy_action_budget_timeout");
            }
        }
        finally
        {
            ctx.CurrentStep = prior;
            ctx.ActionDeadline = priorDeadline;
        }
    }

    static async Task<QaActionResult> RunEnsureShotsAsync(
        QaBehaviorContext ctx,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        QaActionChannel channel,
        CancellationToken ct)
    {
        QaWorldSnapshot snap = await channel.ObserveAsync(ct);
        int shotItemId = QaShotSupply.ResolveAutoShotItemId(snap, config);
        int shotsInBag = QaAutonomousBrainPolicy.CountItem(snap, shotItemId);
        if (shotsInBag <= 0)
        {
            state.AutoSoulshotEnabled = false;
            state.ResupplyBlockedUntil = ctx.RunTime.GetUtcNow() + TimeSpan.FromMinutes(10);
            return new QaActionResult.Ok("ensure_shots skipped: no matching soulshots in bag");
        }

        var enable = await channel.EnableAutoSoulshotAsync(shotItemId, enable: true, ctx.CommandBudget, ct);
        if (enable is not QaActionResult.Ok)
        {
            state.ResupplyBlockedUntil =
                ctx.RunTime.GetUtcNow() + TimeSpan.FromMinutes(5);
            return new QaActionResult.Refused(
                "ensure_shots_refused",
                enable is QaActionResult.Refused refused ? refused.Detail : enable.ToString() ?? "enable failed");
        }

        state.AutoSoulshotEnabled = true;
        ctx.ProgressCounter++;
        return new QaActionResult.Ok("auto soulshot enabled");
    }

    static async Task<QaActionResult> RunHuntOnceAsync(
        QaBehaviorContext ctx,
        QaAutonomousBrainConfig config,
        FightNpcBehavior fight,
        QaActionChannel channel,
        CancellationToken ct)
    {
        QaWorldSnapshot snap = await channel.ObserveAsync(ct);
        string? groundId = ctx.CurrentStep?.HuntingGroundId
            ?? config.PreferredHuntingGroundId
            ?? ctx.Scenario.HuntingGroundId;
        var huntTarget = HuntingGroundSelector.ResolveHuntTarget(
            snap.X,
            snap.Y,
            snap.Z,
            snap.Level,
            groundId,
            channel.FailedMoveCoordinates,
            channel.Time);
        int mobId = huntTarget.MobTemplateId;

        var prior = ctx.CurrentStep;
        ctx.CurrentStep = new QaScenarioStep
        {
            FightNpcTemplateId = mobId,
            HuntingGroundId = huntTarget.Ground.Id,
        };
        try
        {
            int killsBefore = ctx.Bot.ObservationLog.Tracker.KillsBySelf;
            var approachAnchor = QaHuntApproach.ResolveApproachAnchor(ctx, snap, mobId);
            var huntContext = new QaHuntSliceContext(
                huntTarget.Ground,
                snap.Level,
                mobId,
                approachAnchor);
            var hunt = await channel.Motors.HuntOnceAsync(huntContext, ct);
            var result = hunt.ToActionResult();
            if (ctx.Bot.ObservationLog.Tracker.KillsBySelf > killsBefore)
            {
                ctx.ProgressCounter++;
                ctx.Ledger.Note(QaInventoryChangeCause.Loot, "kill completed");
                await channel.Motors.RunLootAsync(ct);
                return new QaActionResult.Ok("npc kill confirmed");
            }

            if (hunt.Kind is MoveResultKind.Blocked or MoveResultKind.Interrupted
                && !QaHuntApproach.HasAttackTargetInRange(channel, mobId))
            {
                ctx.AutonomousState.ActiveActionLabel = "hunt_approach";
                var approach = await QaHuntApproach.MoveTowardHuntAsync(ctx, channel, mobId, ct)
                    .ConfigureAwait(false);
                if (approach.Kind is MoveResultKind.Arrived)
                    return new QaActionResult.Ok("hunt approach step");
                if (approach.Kind is MoveResultKind.Blocked or MoveResultKind.Interrupted)
                    return approach.ToActionResult();
            }

            return result;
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