using Fineage.Protocol;
using Fineage.Zone.Clan;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    public Task<string?> TryCharacterActionAsync(
        ZoneSession session, int actionId, int targetObjectId, CancellationToken ct)
    {
        if (!IsLive(session))
            return Task.FromResult<string?>("world");

        string? error = TryCharacterAction(session, actionId, targetObjectId);
        return Task.FromResult<string?>(error);
    }

    string? TryCharacterAction(ZoneSession session, int actionId, int targetObjectId)
    {
        if (!_byId.TryGetValue(session.ObjectId, out var player) || player.Session == null)
            return "world";
        if (player.Dead)
            return ActionProtocol.Dead;
        if (RefuseIfClientTeleportPending(player) is { } teleportPending)
            return teleportPending;

        ClearSpawnProtectionOnPlayerAction(player);
        return actionId switch
        {
            ActionProtocol.SitStand => ToggleSitStand(player),
            ActionProtocol.WalkRun => ToggleWalkRun(player),
            ActionProtocol.Attack => RequestAttack(session, targetObjectId, forced: true),
            ActionProtocol.NextTarget => TryNextTarget(session, player),
            ActionProtocol.RideMount => TryRideAction(session, player),
            _ when ActionProtocol.IsPanelSocial(actionId) => UsePanelSocial(player, new RequestActionUseId(actionId)),
            >= 10 and <= 61 => ActionProtocol.Unsupported,
            _ => ActionProtocol.Unknown
        };
    }

    string? ToggleSitStand(ZoneEntity player)
    {
        long now = NowUnixMs();
        // Mobius RequestActionUse case 0 / useSit: a fake-dead pawn is stood up by the sit action
        // (player.stopEffects(FAKE_DEATH)) instead of toggling the seat.
        if (player.FakeDeath)
        {
            WakeUpFromFakeDeath(player, "sit");
            return null;
        }
        // Mobius Player.sitDown: isImmobilized() = ImmobileBuff or fishing. Root is not included.
        if (!player.Sitting && (player.Fishing || HasImmobileBuffEffect(player)))
            return ActionProtocol.Immobilized;
        // Mobius sitDown/standUp: `if (_sittingInProgress) return;` — the seat is locked for the 2500 ms animation.
        if (player.SittingInProgress)
        {
            ZoneLog.Info($"[wait-type] obj={player.ObjectId} refused: sit/stand transition in progress");
            return ActionProtocol.Blocked;
        }
        if (!player.Sitting && ClanRules.IsInCombat(player.CombatUntilUnixMs, now))
            return ActionProtocol.Blocked;
        // Mobius Player.sitDown: isAttackingDisabled() (casting) → no sit.
        if (!player.Sitting && IsCasting(player, now))
            return ActionProtocol.Blocked;
        if (!player.Sitting && player.MoveActive)
        {
            AdvanceMove(player, now);
            ReconcileKnownlistAfterCommandAdvance(player);
            if (player.MoveActive && player.Session != null)
            {
                // Mobius RequestActionUse case 0: moving → NextAction(EVT_ARRIVED) sit on arrival.
                player.Intent.SitOnArrive = true;
                return null;
            }
        }

        if (player.Sitting)
            StandUp(player);
        else
            SitDown(player, checkCast: false);

        return null;
    }

    /// <summary>
    /// Mobius <c>Player.sitDown(checkCast)</c>: set sitting + <c>_sittingInProgress</c>, broadcast ChangeWaitType,
    /// release the lock 2500 ms later (<c>SitDownTask</c>). Combat, sit-on-arrive, and the Fake Death wake-up stay
    /// RequestActionUse gates, not this helper. Relax / ChameleonRest pass <paramref name="checkCast"/> false so the
    /// toggle's own cast window does not refuse the sit.
    /// </summary>
    void SitDown(ZoneEntity player, bool checkCast)
    {
        if (player.SittingInProgress || player.Sitting)
            return;
        long now = NowUnixMs();
        if (checkCast && IsCasting(player, now))
            return;
        // Mobius Player.sitDown keeps the run/walk gait; only ChangeWaitType is broadcast.
        player.Sitting = true;
        if (player.Session != null)
            player.Intent.SitOnArrive = false;
        BeginSitTransition(player, standing: false, now);
        FanoutWaitType(player, ActionProtocol.WaitSitting);
    }

    /// <summary>
    /// Mobius <c>Player.standUp</c>: refuse while <c>_sittingInProgress</c>; otherwise stop EffectType.RELAXING,
    /// broadcast WT_STANDING and keep logical sitting until <c>StandUpTask</c> (2500 ms) clears it.
    /// HP-full Relax exit does not stand the pawn — the effect just ends.
    /// </summary>
    void StandUp(ZoneEntity player)
    {
        if (player.SittingInProgress)
            return;
        // Mobius: standing up ends a private store.
        if (player.PrivateStoreType != PrivateStoreProtocol.TypeNone)
            ClosePrivateStore(player.ObjectId, standUp: false);
        StopRelaxingEffects(player);
        BeginStandTransition(player);
    }

    /// <summary>The shared stand half of <see cref="StandUp"/> (also used when a private store closes standing).</summary>
    void BeginStandTransition(ZoneEntity player)
    {
        if (player.SittingInProgress || !player.Sitting || player.Dead)
            return;
        BeginSitTransition(player, standing: true, NowUnixMs());
        FanoutWaitType(player, ActionProtocol.WaitStanding);
    }

    /// <summary>World stage that runs <see cref="TickSitTransitions"/> on the production scheduler.</summary>
    internal const string SitTransitionsStage = "sit-transitions";

    readonly HashSet<int> _sitTransitions = [];

    void BeginSitTransition(ZoneEntity player, bool standing, long now)
    {
        player.SitTransitionDueMs = now + ActionProtocol.SitTransitionMillis;
        player.SitTransitionStanding = standing;
        _sitTransitions.Add(player.ObjectId);
    }

    /// <summary>Death / despawn: drop the lock without completing it.</summary>
    void CancelSitTransition(ZoneEntity player)
    {
        player.SitTransitionDueMs = 0;
        player.SitTransitionStanding = false;
        _sitTransitions.Remove(player.ObjectId);
    }

    /// <summary>
    /// Mobius <c>SitDownTask</c> / <c>StandUpTask</c> (tasks/player): when the 2500 ms lock ends, clear
    /// <c>_sittingInProgress</c>; a stand also clears logical sitting (AI back to IDLE).
    /// </summary>
    void TickSitTransitions(long now)
    {
        if (_sitTransitions.Count == 0)
            return;
        List<int>? done = null;
        foreach (int id in _sitTransitions)
        {
            if (!_byId.TryGetValue(id, out var e))
            {
                (done ??= []).Add(id);
                continue;
            }
            if (e.SitTransitionDueMs == 0 || e.SitTransitionDueMs > now)
            {
                if (e.SitTransitionDueMs == 0)
                    (done ??= []).Add(id);
                continue;
            }
            if (e.SitTransitionStanding)
                e.Sitting = false;
            e.SitTransitionDueMs = 0;
            e.SitTransitionStanding = false;
            (done ??= []).Add(id);
        }
        if (done != null)
            foreach (int id in done)
                _sitTransitions.Remove(id);
    }

    /// <summary>
    /// Mobius <c>stopEffects(EffectType.RELAXING)</c>: end every Relax / ChameleonRest toggle and fan
    /// AbnormalStatus so the client toggle glow clears.
    /// </summary>
    void StopRelaxingEffects(ZoneEntity player)
    {
        for (int i = player.Abnormals.Count - 1; i >= 0; i--)
        {
            int skillId = player.Abnormals[i].Id;
            if (!IsRelaxingEffect(skillId))
                continue;
            DeactivateToggle(player.Session, player, skillId, _game.Skills.Find(skillId), "stand", sendAbort: false);
        }
    }

    string? ToggleWalkRun(ZoneEntity player)
    {
        if (player.Sitting)
            return ActionProtocol.Blocked;

        // Settle the in-flight segment at the old speed before switching gait (Mobius setWalking/setRunning).
        long now = NowUnixMs();
        AdvanceMove(player, now);
        ReconcileKnownlistAfterCommandAdvance(player);
        UserInfoCombatSlice? visBefore = null;
        if (PlayerHasMovementGatedPassive(player) && MovementGateAffectsUserInfo(player))
            visBefore = VisibleUserInfoSlice(player);
        player.Running = !player.Running;
        ZoneLog.Info($"[move] obj={player.ObjectId} {(player.Running ? "run" : "walk")} speed={MoveSpeedOf(player)}");
        OnMovementGateContextChanged(player, visBefore);
        FanoutMoveType(player);
        if (player.MoveActive && NetBridge != null)
        {
            // Remote Net pawns re-target the remaining leg with the new gait.
            NetBridge.FanoutMoveState(KnownNetPlayersOf(player), player.ObjectId, RequireWireGeneration(player),
                player.X, player.Y, player.Z,
                player.MoveDestX, player.MoveDestY, player.MoveDestZ, player.Running);
        }
        return null;
    }

    string? TryNextTarget(ZoneSession session, ZoneEntity player)
    {
        int current = session.SelectedTargetId;
        ZoneEntity? best = null;
        long bestDistSq = long.MaxValue;

        foreach (int id in player.Knownlist)
        {
            if (id == current)
                continue;
            if (!_byId.TryGetValue(id, out var other))
                continue;
            if (other.Kind != ZoneEntityKind.Npc || !other.Attackable || other.CurHp <= 0)
                continue;

            long dx = (long)player.X - other.X;
            long dy = (long)player.Y - other.Y;
            long distSq = dx * dx + dy * dy;
            if (distSq >= bestDistSq)
                continue;
            bestDistSq = distSq;
            best = other;
        }

        if (best == null)
        {
            foreach (int id in player.Knownlist)
            {
                if (!_byId.TryGetValue(id, out var other))
                    continue;
                if (other.Kind != ZoneEntityKind.Npc || !other.Attackable || other.CurHp <= 0)
                    continue;
                long dx = (long)player.X - other.X;
                long dy = (long)player.Y - other.Y;
                long distSq = dx * dx + dy * dy;
                if (distSq >= bestDistSq)
                    continue;
                bestDistSq = distSq;
                best = other;
            }
        }

        if (best == null)
            return "target";

        session.SelectedTargetId = best.ObjectId;
        PublishTargetSelection(session, player, best);
        return null;
    }

    /// <summary>
    /// Mobius <c>RequestActionUse</c> social case → <c>tryBroadcastSocial(player, wireId)</c> (lines 529–598, 805–817):
    /// translate the panel id to the wire id, gate on <see cref="SocialRefusal"/>, broadcast to self + knownlist.
    /// </summary>
    string? UsePanelSocial(ZoneEntity player, RequestActionUseId panel)
    {
        if (!InterludeSocialTable.TryMap(panel, out var wire))
            return ActionProtocol.Unknown;
        long now = NowUnixMs();
        AdvanceMove(player, now);
        ReconcileKnownlistAfterCommandAdvance(player);
        string? refusal = SocialRefusal(player, now);
        if (refusal != null)
        {
            ZoneLog.Info($"[social] obj={player.ObjectId} panel={panel} wire={wire} refused: {refusal}");
            return ActionProtocol.Blocked;
        }

        BroadcastSocial(player, wire);
        return null;
    }

    /// <summary>
    /// Mobius <c>Player.canMakeSocialAction</c> (entity/actor/Player.java): no private store, no active requester,
    /// not alike-dead, skills not all disabled, not casting, AI intention IDLE. Plus <c>tryBroadcastSocial</c>'s
    /// fishing refusal. Returns the reason, or null when the gesture may play.
    /// </summary>
    string? SocialRefusal(ZoneEntity player, long now)
    {
        if (player.Fishing)
            return "fishing";
        if (player.PrivateStoreType != PrivateStoreProtocol.TypeNone)
            return "private store";
        if (_tradeByPlayer.ContainsKey(player.ObjectId) || IsProcessingRequest(player.ObjectId, now))
            return "active requester";
        if (player.Dead || player.FakeDeath)
            return "alike dead";
        if (IsActionBlocked(player))
            return "all skills disabled";
        if (IsCasting(player, now))
            return "casting";
        return AiIntentionNotIdle(player, now);
    }

    /// <summary>
    /// The Mobius AI intention, derived from live server state (not sticky flags): REST while seated or mid sit/stand,
    /// MOVE_TO while a move is still running after <see cref="AdvanceMove"/>, ATTACK while a swing is in flight or
    /// the auto-attack target is still alive (an approach to pick up / talk / cast is a running move, so MOVE_TO).
    /// </summary>
    string? AiIntentionNotIdle(ZoneEntity player, long now)
    {
        if (player.Sitting || player.SittingInProgress)
            return "intention REST";
        if (player.MoveActive)
            return "intention MOVE_TO";
        if (player.Attack.IsAttackingNow(now))
            return "intention ATTACK (swing)";
        int autoTarget = player.Intent.AutoAttackTargetId;
        if (autoTarget > 0 && _byId.TryGetValue(autoTarget, out var target) && !target.Dead)
            return "intention ATTACK";
        return null;
    }

    /// <summary>
    /// Mobius <c>broadcastPacket(new SocialAction(objectId, id))</c>: self + every player holding the actor in view.
    /// The one server emitter for SocialAction; callers pass the wire id.
    /// </summary>
    void BroadcastSocial(ZoneEntity actor, SocialActionId id)
    {
        NetBridge?.FanoutSocialAction(KnownNetPlayersOf(actor), actor.ObjectId, RequireWireGeneration(actor), id);
    }

    void FanoutWaitType(ZoneEntity player, int waitType)
    {
        // Mobius Player.sitDown/standUp: broadcastPacket(new ChangeWaitType(this, ...)), self included.
        string label = waitType switch
        {
            ActionProtocol.WaitSitting => "sit",
            ActionProtocol.WaitStanding => "stand",
            ActionProtocol.WaitStartFakeDeath => "fakedeath",
            ActionProtocol.WaitStopFakeDeath => "stop-fakedeath",
            _ => waitType.ToString()
        };
        ZoneLog.Info($"[wait-type] obj={player.ObjectId} type={label} x={player.X} y={player.Y} z={player.Z}");
        NetBridge?.FanoutChangeWaitType(KnownNetPlayersOf(player), player.ObjectId, RequireWireGeneration(player), waitType, player.X, player.Y, player.Z);
    }

    void FanoutMoveType(ZoneEntity player) => FanoutNetMoveType(player);

    /// <summary>
    /// Self (players) + live players in the actor's own knownlist. Equals <see cref="NetWatchersOf"/> for a player
    /// actor (player knownlists are symmetric); an NPC's calculator set has no knownlist, so this stays empty for NPCs
    /// (social / wait-type packets on NPCs use the same rule).
    /// </summary>
    SnapshottedWatchers KnownNetPlayersOf(ZoneEntity actor)
    {
        bool self = actor.Session != null;
        var list = new SnapshottedWatchers();
        if (!actor.NetWatcherAudience.IsEmpty && actor.NetWatcherSelf == self)
        {
            list.AddRange(AudienceSnapshots.Watchers(actor.NetWatcherAudience));
            list.Attach(actor, actor.NetWatcherAudience);
            return list;
        }

        if (self)
            list.Add(actor.ObjectId);
        foreach (int id in actor.Knownlist)
        {
            if (id == actor.ObjectId)
                continue;
            if (_byId.TryGetValue(id, out var w) && w.Session != null && w.Kind == ZoneEntityKind.Player)
                list.Add(id);
        }

        if (list.Count == 0)
        {
            if (!actor.NetWatcherAudience.IsEmpty || actor.NetWatcherSelf != self)
                actor.ReplaceNetWatcherAudience(default, self);
            return list;
        }

        var owned = new int[list.Count];
        for (int i = 0; i < owned.Length; i++)
            owned[i] = list[i];
        var snapshot = AudienceSnapshots.Adopt(owned);
        actor.ReplaceNetWatcherAudience(snapshot, self);
        list.Attach(actor, snapshot);
        return list;
    }

    /// <summary>
    /// Indexed live players who should hear an NPC gait change. Does not touch <see cref="ZoneEntity.NetWatcherAudience"/>
    /// (unlike <see cref="KnownNetPlayersOf"/>), so <see cref="BroadcastSocial"/> keeps its player-only audience.
    /// </summary>
    List<int> NpcMoveSpeedNetWatchers(ZoneEntity npc)
    {
        var watchers = CopyNetWatcherIds(npc.ObjectId);
        for (int i = watchers.Count - 1; i >= 0; i--)
        {
            if (!_aoi.CanSee(watchers[i], npc.ObjectId))
                watchers.RemoveAt(i);
        }

        if (npc.Summon?.OwnerObjectId is int ownerId && ownerId != npc.ObjectId
            && _byId.TryGetValue(ownerId, out var owner) && owner.Session != null
            && _aoi.CanSee(ownerId, npc.ObjectId) && !watchers.Contains(ownerId))
            watchers.Add(ownerId);
        return watchers;
    }

    /// <summary>
    /// Net ChangeMoveType (gait + effective run/walk speed, swim-aware) to self + watchers.
    /// Both speeds are the folded <c>runSpd</c> stat (<see cref="RefreshRunSpeed"/>), so walk buffs land too; in water
    /// the swim pair is sent, matching Mobius <c>getSwimRunSpeed()/getSwimWalkSpeed()</c>.
    /// </summary>
    void FanoutNetMoveType(ZoneEntity actor)
    {
        if (NetBridge == null)
            return;
        IReadOnlyList<int> watchers = actor.Kind == ZoneEntityKind.Npc
            ? NpcMoveSpeedNetWatchers(actor)
            : KnownNetPlayersOf(actor);
        if (watchers.Count == 0)
            return;
        float run = actor.InWater ? actor.SwimRunSpeed : actor.RunSpeed;
        float walk = actor.InWater ? actor.SwimWalkSpeed : actor.WalkSpeed;
        NetBridge.FanoutChangeMoveType(watchers, actor.ObjectId, RequireWireGeneration(actor), actor.Running, run, walk, actor.InWater);
    }
}
