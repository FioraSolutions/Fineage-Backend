using Fineage.Game.Combat;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Simulation;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>
    /// One AI tick of chase (Mobius moveToPawn). Only (re)issues a MoveToLocation when the chase starts or the
    /// pawn drifted; the actual travel is done by <see cref="TickNpcMovement"/> on the shared speed-tick mover.
    /// </summary>
    /// <summary>Mobius <c>TURN_FLEE</c> / <c>onEvtAfraid</c> — slot comes from skills.json abnormalType.</summary>
    static bool HasAbnormalSlot(ZoneEntity entity, string slot)
    {
        for (int i = 0; i < entity.Abnormals.Count; i++)
        {
            if (string.Equals(entity.Abnormals[i].Slot, slot, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    static bool IsFeared(ZoneEntity entity) => HasAbnormalSlot(entity, "TURN_FLEE");

    /// <summary>
    /// Attackables normally only swing at playables. Distrust / Confuse is the generic exception:
    /// the victim may keep a monster (or any attackable) as <c>AggroTargetId</c> while the slot is up.
    /// </summary>
    bool IsValidMobAttackTarget(ZoneEntity npc, ZoneEntity target)
    {
        if (IsGuard(npc) && target.Kind == ZoneEntityKind.Npc && target.Aggressive && target.Attackable &&
            target.CurHp > 0 && !IsGuard(target) && ZoneCombat.IsCombatNpcType(target.NpcType))
            return true;
        if (IsLivePlayable(target))
        {
            if (IsGuard(npc) && target.Kind == ZoneEntityKind.Player && !GuardHateStillValid(npc, target))
                return false;
            return true;
        }
        if (target.Dead || target.CurHp <= 0 || ReferenceEquals(npc, target))
            return false;
        if (!HasAbnormalSlot(npc, "DISTRUST") && !HasAbnormalSlot(npc, "CONFUSED"))
            return false;
        return target.Kind == ZoneEntityKind.Npc && target.Attackable;
    }

    /// <summary>Mobius <c>CreatureAI.FEAR_RANGE</c> and <c>EffectTickRatio</c> 666 × Fear.getTicks() 5.</summary>
    const int FearRange = 500;
    const int FearStepMs = 5 * 666;

    /// <summary>
    /// Mobius <c>onEvtAfraid</c>: run <see cref="FearRange"/> along the angle from the caster (start)
    /// or along the current heading (later ticks). Geo clips the dest in <see cref="StartTimedMove"/>.
    /// </summary>
    void StartFearFlee(ZoneEntity actor, ZoneEntity? from, bool alongHeading)
    {
        long now = NowUnixMs();
        actor.FearFleeAtUnixMs = now + FearStepMs;
        if (actor.Dead || actor.Sitting || IsImmobilized(actor))
            return;

        double degrees = !alongHeading && from != null && (from.X != actor.X || from.Y != actor.Y)
            ? ZoneCombat.AngleFrom(from.X, from.Y, actor.X, actor.Y)
            : actor.Heading / 182.044444444;
        double rad = degrees * Math.PI / 180.0;
        int destX = (int)Math.Round(actor.X + FearRange * Math.Cos(rad));
        int destY = (int)Math.Round(actor.Y + FearRange * Math.Sin(rad));
        actor.Heading = ZoneCombat.HeadingFrom(actor.X, actor.Y, destX, destY);
        if (!actor.Running)
        {
            actor.Running = true;
            FanoutMoveType(actor);
        }

        if (actor.Kind == ZoneEntityKind.Npc)
        {
            actor.Chasing = false;
            StartNpcMove(actor, destX, destY, actor.Z, now);
            return;
        }

        if (actor.Session is not { } live)
            return;
        AbortAttack(actor, "forced-move");
        StartTimedMove(actor, live, new MoveToMsg
        {
            ObjectId = actor.ObjectId,
            DestX = destX,
            DestY = destY,
            DestZ = actor.Z,
            OriginX = actor.X,
            OriginY = actor.Y,
            OriginZ = actor.Z
        });
    }

    /// <summary>Mobius Fear <c>onActionTime</c>: keep fleeing along the heading while TURN_FLEE is up.</summary>
    void TickFear(long now)
    {
        foreach (var player in Players().ToList())
        {
            var session = player.Session;
            if (session == null || !IsFeared(player) || now < player.FearFleeAtUnixMs)
                continue;
            StartFearFlee(player, from: null, alongHeading: true);
        }
    }

    /// <summary>Mobius <c>Fear.onStart</c>: abort only when <c>canAbortCast</c> (magic / static).</summary>
    void AbortInterruptibleCast(ZoneEntity actor)
    {
        var hit = actor.PendingHit;
        if (hit == null)
            return;
        bool interruptible = hit.Combat != null
            ? CastRules.Interruptible(hit.Combat.Magic)
            : CastRules.Interruptible(hit.MagicType);
        if (interruptible)
            AbortCast(actor, "fear", notify: false);
    }


    void BroadcastNpcMove(ZoneEntity npc, int destX, int destY, int destZ)
    {
        if (npc.IsBoat)
        {
            BroadcastBoatMove(npc, destX, destY, destZ);
            return;
        }

        var netWatchers = NetWatchersOfPeers(npc);
        if (netWatchers is { Count: > 0 } && NetBridge != null)
        {
            NetBridge.FanoutMoveState(
                netWatchers,
                npc.ObjectId,
                RequireWireGeneration(npc),
                npc.X, npc.Y, npc.Z,
                destX, destY, destZ,
                npc.Running);
        }
    }

    /// <summary>Mobius DecayTaskManager: corpse stays (death animation) then DeleteObject + respawn timer.</summary>
    void TickCorpseDecay(long now)
    {
        if (_byId.CountOf(ActiveSets.Decaying) == 0)
            return;
        foreach (int id in Active(ActiveSets.Decaying))
        {
            if (!_byId.TryGetValue(id, out var npc))
                continue;
            if (npc.Kind != ZoneEntityKind.Npc || npc.DecayAtMs <= 0)
            {
                _byId.Leave(npc, ActiveSets.Decaying);
                continue;
            }
            if (npc.DecayAtMs > now)
                continue;
            SetDecayAtMs(npc, 0);
            DespawnNpc(npc);
        }
    }
}
