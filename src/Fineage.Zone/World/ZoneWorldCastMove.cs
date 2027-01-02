using Fineage.Game.AntiBot;
using Fineage.Protocol;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius Interlude cast ↔ movement rules (CreatureAI.thinkCast / PlayerAI.onIntentionMoveTo / Player.useMagic):
/// <list type="bullet">
/// <item>Starting a cast stops the run (<c>clientStopMoving(null)</c>) and turns the caster to the target.</item>
/// <item>A move order while casting is not dropped: it is saved as the next intention and runs when the cast ends.</item>
/// <item>A skill used while casting is queued (<c>setQueuedSkill</c>) and fires when the current cast ends.</item>
/// <item>Sit is refused while casting; sit while running sits on arrival (RequestActionUse NextAction EVT_ARRIVED).</item>
/// </list>
/// </summary>
public sealed partial class ZoneWorld
{
    bool IsCasting(ZoneEntity player, long now) => player.CastingUntilMs > now;

    /// <summary>
    /// Mobius onMagicHitTimer always runs before the cast ends (hitTime &lt;= cast time). The zone resolves pending hits
    /// on its step, so a hit can still be waiting when the cast window has closed and the next UseSkill arrives; the new
    /// cast's SetPendingHit then replaced it and the hit was lost without a trace (no damage, no MagicSkillLaunched, no
    /// FocusEnergy charge: Sonic Rage spam). A due hit is resolved before a new cast may start.
    /// </summary>
    void ResolveDuePendingHit(ZoneEntity player, long now)
    {
        if (player.PendingHit is { } hit && hit.DueUnixMs <= now)
            ResolvePendingHit(player, now);
    }

    /// <summary>Mobius thinkCast: clientStopMoving(null) + doCast heading. Watchers get a zero-length move = stop.</summary>
    void StopForCast(ZoneEntity player, ZoneEntity target, long now)
    {
        var session = player.Session;
        if (session != null)
        {
            player.Intent.ClearApproach();
            player.Intent.SitOnArrive = false;
        }
        if (target.ObjectId != player.ObjectId)
            player.Heading = ZoneCombat.HeadingFrom(player.X, player.Y, target.X, target.Y);
        AdvanceMove(player, now);
        if (session != null)
            RecordAntiBotAction(session, BotSuspicionActionKind.Skill, target.ObjectId);
        if (!player.MoveActive)
            return;
        StopTimedMove(player);
        if (session != null)
            SyncSession(player, session);
        ZoneHotPathLogs.CastStopMove(player.ObjectId, player.X, player.Y);
        FanoutStopInPlace(player);
    }

    /// <summary>
    /// Mobius / aCis <c>Player.doPickupItem</c>: <c>sendPacket(new StopMove(this))</c> to the owner and watchers
    /// before <c>pickupMe</c> / GetItem. Mirrors <see cref="ApplyImmobileBuffMovementStop"/> (advance, halt, peer + owner stop).
    /// </summary>
    void StopForGroundPickup(ZoneEntity player, ZoneSession session, long now)
    {
        AdvanceMove(player, now);
        player.Intent.ClearApproach();
        player.Intent.SitOnArrive = false;
        bool wasMoving = player.MoveActive;
        StopTimedMove(player);
        if (session != null)
            SyncSession(player, session);
        if (!wasMoving || NetBridge == null)
            return;
        FanoutStopInPlace(player);
        NotifyOwnerStopInPlace(player);
    }

    /// <summary>Mobius <c>stopMove</c> before <c>doAttack</c>: halt the run and tell watchers, all weapons.</summary>
    void StopForAttack(ZoneEntity player, ZoneSession session)
    {
        if (session != null)
        {
            player.Intent.ClearApproach();
            player.Intent.SitOnArrive = false;
        }
        if (!player.MoveActive)
            return;
        StopTimedMove(player);
        if (session != null)
            SyncSession(player, session);
        FanoutStopInPlace(player);
    }

    /// <summary>Tell remote Net watchers the pawn halted here (origin == dest). The caster's own client stops on MagicSkillUse.</summary>
    void FanoutStopInPlace(ZoneEntity player)
    {
        if (NetBridge == null)
            return;
        var watchers = KnownNetPlayersOf(player);
        watchers.Remove(player.ObjectId);
        if (watchers.Count == 0)
            return;
        NetBridge.FanoutMoveState(watchers, player.ObjectId, RequireWireGeneration(player), player.X, player.Y, player.Z,
            player.X, player.Y, player.Z, player.Running);
    }

    /// <summary>Mobius Player.useMagic while isCastingNow(): queue the skill for when the current cast ends.</summary>
    void QueueSkillAfterCast(ZoneSession session, ZoneEntity player, SkillUseIntent request)
    {
        player.Intent.PendingCastSkillId = request.SkillId;
        player.Intent.PendingCastTargetId = request.TargetObjectId > 0 ? request.TargetObjectId : session.SelectedTargetId;
        player.Intent.PendingCastCtrlPressed = request.CtrlPressed;
        player.Intent.PendingCastAtUnixMs = player.CastingUntilMs;
        ZoneHotPathLogs.CastQueued(request.SkillId, player.ObjectId, player.CastingUntilMs);
    }

    /// <summary>PlayerAI.onIntentionMoveTo while casting: saveNextIntention(MOVE_TO) and run it after the cast.</summary>
    void TickQueuedMoves(long now)
    {
        foreach (var player in Players().ToList())
        {
            var session = player.Session;
            if (session == null)
                continue;
            if (player.Intent.QueuedMove != null)
            {
                if (IsImmobilized(player))
                {
                    player.Intent.QueuedMove = null;
                }
                else if (!IsCasting(player, now) && !player.Attack.IsAttackingNow(now))
                {
                    var move = player.Intent.QueuedMove;
                    player.Intent.QueuedMove = null;
                    if (!player.Dead)
                        TryMove(session, move.DestX, move.DestY, move.DestZ);
                }
            }
            if (player.Intent.SitOnArrive && !player.MoveActive)
            {
                player.Intent.SitOnArrive = false;
                if (!player.Sitting && !player.Dead)
                    ToggleSitStand(player);
            }
        }
    }
}
