using Fineage.Protocol;
using Fineage.Zone.Simulation;

namespace Fineage.Zone.World;

/// <summary>Mobius <c>RandomAnimationTaskManager</c>: periodic idle <c>SocialAction</c> for NPCs in active regions.</summary>
public sealed partial class ZoneWorld
{
    long _lastNpcRandomAnimationTickMs;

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
        npc.NextRandomAnimationMs = now + RndInclusive(npc, min, max) * 1000L;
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

        if (!NpcRandomAnimationRules.TryPickIdleWire(npc, (a, b) => RndInclusive(npc, a, b), out var wire))
            return;

        npc.LastSocialBroadcastMs = now;
        BroadcastSocial(npc, wire);
    }

    /// <summary>Mobius <c>NpcClick</c> greeting: <c>onRandomAnimation(Rnd.get(8))</c> when the chat window opens.</summary>
    void TryNpcTalkGreetingAnimation(ZoneEntity npc, long now)
    {
        if (NetBridge == null || !NpcRandomAnimationRules.HasRandomAnimation(npc))
            return;
        if (npc.LastSocialBroadcastMs > 0
            && now - npc.LastSocialBroadcastMs <= NpcRandomAnimationRules.MinimumSocialIntervalMs)
            return;
        if (!NpcRandomAnimationRules.TryPickTalkGreetingWire(npc, (a, b) => RndInclusive(npc, a, b), out var wire))
            return;
        npc.LastSocialBroadcastMs = now;
        BroadcastSocial(npc, wire);
    }

    /// <summary>
    /// Mobius <c>WalkingTaskManager.stopMoving</c> for dialogue: halt patrol movement so the NPC can turn to face the player.
    /// </summary>
    void StopNpcForTalk(ZoneEntity npc)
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

    bool AnyPlayerInTalkRange(ZoneEntity npc)
    {
        foreach (var player in _inWorldPlayers)
        {
            if (player.Session is not { InWorld: true } || player.CurHp <= 0)
                continue;
            if (player.InstanceId != npc.InstanceId)
                continue;
            if (InTalkRange(player, npc))
                return true;
        }

        return false;
    }

    internal void ResumeWalkingAfterTalkIfNeeded(ZoneEntity npc)
    {
        if (!npc.WalkingSuspendedForTalk)
            return;
        if (AnyPlayerInTalkRange(npc))
            return;
        npc.WalkingSuspendedForTalk = false;
    }

    internal bool CanNpcRandomAnimationForTests(ZoneEntity npc, long now) =>
        NpcRandomAnimationRules.CanPlay(npc, now);

    internal void TickNpcRandomAnimationsForTests(long now) => TickNpcRandomAnimations(now);

    internal void TryNpcIdleRandomSocialForTests(ZoneEntity npc, long now) =>
        TryNpcIdleRandomSocial(npc, now);
}