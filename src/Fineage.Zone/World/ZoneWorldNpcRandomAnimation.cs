using Fineage.Protocol;
using Fineage.Zone.Simulation;

namespace Fineage.Zone.World;

/// <summary>Mobius <c>RandomAnimationTaskManager</c>: periodic idle <c>SocialAction</c> for NPCs in active regions.</summary>
public sealed partial class ZoneWorld
{
    long _lastNpcRandomAnimationTickMs;

    int NpcAnimationRndInclusive(ZoneEntity npc, int origin, int bound) =>
        origin >= bound ? origin : Rng(_npcAnimationRandom, npc).Next(origin, bound + 1);

    internal void SyncRandomAnimationTrack(ZoneEntity npc)
    {
        if (npc.Kind != ZoneEntityKind.Npc)
            return;
        bool member = NpcRandomAnimationRules.HasRandomAnimation(npc) && npc.CurHp > 0 && NpcRegionAwake(npc);
        Track(npc, ActiveSets.RandomAnimation, member);
        if (member && npc.NextRandomAnimationMs <= 0)
            ScheduleNextNpcRandomAnimation(npc, NowUnixMs());
    }

    void ScheduleNextNpcRandomAnimation(ZoneEntity npc, long now)
    {
        var (minSec, maxSec) = NpcRandomAnimationRules.IntervalSeconds(npc);
        if (maxSec <= 0)
        {
            npc.NextRandomAnimationMs = long.MaxValue;
            return;
        }

        int min = Math.Max(1, minSec);
        int max = Math.Max(min, maxSec);
        npc.NextRandomAnimationMs = now + NpcAnimationRndInclusive(npc, min, max) * 1000L;
    }

    void TickNpcRandomAnimations(long now)
    {
        if (ZoneNpcSettings.MaxNpcAnimation <= 0 && ZoneNpcSettings.MaxMonsterAnimation <= 0)
            return;
        if (now - _lastNpcRandomAnimationTickMs < 1000)
            return;
        _lastNpcRandomAnimationTickMs = now;

        if (_byId.CountOf(ActiveSets.RandomAnimation) == 0)
            return;

        foreach (int id in Active(ActiveSets.RandomAnimation))
        {
            if (!_byId.TryGetValue(id, out var npc))
                continue;
            if (!NpcRegionAwake(npc))
            {
                SyncRandomAnimationTrack(npc);
                continue;
            }

            if (now < npc.NextRandomAnimationMs)
                continue;

            ScheduleNextNpcRandomAnimation(npc, now);
            if (NpcRandomAnimationRules.CanPlay(npc, now))
                TryNpcIdleRandomSocial(npc, now);
        }
    }

    /// <summary>Mobius <c>Npc.onRandomAnimation</c> with <c>MINIMUM_SOCIAL_INTERVAL</c>.</summary>
    void TryNpcIdleRandomSocial(ZoneEntity npc, long now)
    {
        if (NetBridge == null)
            return;
        if (npc.LastSocialBroadcastMs > 0
            && now - npc.LastSocialBroadcastMs <= NpcRandomAnimationRules.MinimumSocialIntervalMs)
            return;

        if (!NpcRandomAnimationRules.TryPickIdleWire(npc, (a, b) => NpcAnimationRndInclusive(npc, a, b), out var wire))
            return;

        npc.LastSocialBroadcastMs = now;
        BroadcastSocial(npc, wire);
    }

    /// <summary>Mobius <c>NpcClick</c> greeting: <c>onRandomAnimation(Rnd.get(8))</c> when the chat window opens.</summary>
    void TryNpcTalkGreetingAnimation(ZoneEntity npc, long now)
    {
        if (NetBridge == null || !NpcRandomAnimationRules.CanPlay(npc, now))
            return;
        if (npc.LastSocialBroadcastMs > 0
            && now - npc.LastSocialBroadcastMs <= NpcRandomAnimationRules.MinimumSocialIntervalMs)
            return;
        if (!NpcRandomAnimationRules.TryPickTalkGreetingWire(npc, (a, b) => NpcAnimationRndInclusive(npc, a, b), out var wire))
            return;
        npc.LastSocialBroadcastMs = now;
        BroadcastSocial(npc, wire);
    }

    /// <summary>
    /// Mobius <c>WalkingTaskManager.stopMoving</c> for dialogue: halt patrol movement so the NPC can turn to face the player.
    /// </summary>
    void StopNpcMovementForTalk(ZoneEntity npc)
    {
        if (npc.Kind != ZoneEntityKind.Npc)
            return;
        if (npc.MoveActive)
        {
            StopTimedMove(npc);
            BroadcastNpcMove(npc, npc.X, npc.Y, npc.Z);
        }

        if (npc.WalkingRouteName != null)
            npc.WalkingSuspendedForTalk = true;
    }

    void BeginNpcTalkSession(ZoneEntity player, ZoneEntity npc)
    {
        if (player.Kind != ZoneEntityKind.Player || npc.Kind != ZoneEntityKind.Npc)
            return;
        if (player.Intent.ActiveTalkNpcObjectId is int prior && prior != npc.ObjectId)
            ResumeWalkingAfterTalkIfNeeded(prior);
        player.Intent.ActiveTalkNpcObjectId = npc.ObjectId;
        StopNpcMovementForTalk(npc);
    }

    void EndNpcTalkSession(ZoneEntity player)
    {
        if (player.Kind != ZoneEntityKind.Player)
            return;
        int npcId = player.Intent.ActiveTalkNpcObjectId;
        player.Intent.ActiveTalkNpcObjectId = 0;
        if (npcId > 0)
            ResumeWalkingAfterTalkIfNeeded(npcId);
    }

    bool NpcHasActiveTalkParticipant(ZoneEntity npc)
    {
        foreach (var player in _inWorldPlayers)
        {
            if (player.Session is not { InWorld: true } || player.CurHp <= 0)
                continue;
            if (player.InstanceId != npc.InstanceId)
                continue;
            if (player.Intent.ActiveTalkNpcObjectId != npc.ObjectId)
                continue;
            if (!InTalkRange(player, npc))
                continue;
            return true;
        }

        return false;
    }

    void TickNpcTalkSessions(long now)
    {
        foreach (var player in Players().ToList())
        {
            if (player.Intent.ActiveTalkNpcObjectId <= 0)
                continue;
            if (player.Session is not { InWorld: true } || player.CurHp <= 0)
            {
                EndNpcTalkSession(player);
                continue;
            }

            if (!_byId.TryGetValue(player.Intent.ActiveTalkNpcObjectId, out var npc)
                || npc.Kind != ZoneEntityKind.Npc
                || !InTalkRange(player, npc))
            {
                EndNpcTalkSession(player);
            }
        }

        foreach (int id in Active(ActiveSets.Walking))
        {
            if (!_byId.TryGetValue(id, out var npc) || !npc.WalkingSuspendedForTalk)
                continue;
            ResumeWalkingAfterTalkIfNeeded(npc);
        }
    }

    internal void ResumeWalkingAfterTalkIfNeeded(ZoneEntity npc)
    {
        if (npc.Kind != ZoneEntityKind.Npc || !npc.WalkingSuspendedForTalk)
            return;
        if (NpcHasActiveTalkParticipant(npc))
            return;
        npc.WalkingSuspendedForTalk = false;
    }

    void ResumeWalkingAfterTalkIfNeeded(int npcObjectId)
    {
        if (_byId.TryGetValue(npcObjectId, out var npc))
            ResumeWalkingAfterTalkIfNeeded(npc);
    }
}