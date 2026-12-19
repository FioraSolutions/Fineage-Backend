using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius CT0 <c>RandomAnimationTaskManager</c> + <c>Npc.onRandomAnimation</c> eligibility
/// (<c>RandomAnimationTaskManager.java:67</c>, <c>Npc.java:318</c>).
/// </summary>
internal static class NpcRandomAnimationRules
{
    internal const int MinimumSocialIntervalMs = ZoneNpcSettings.MinimumSocialIntervalMs;

    public static bool HasRandomAnimation(ZoneEntity npc)
    {
        if (npc.Kind != ZoneEntityKind.Npc || !npc.RandomAnimationEnabled || npc.IsBoat)
            return false;
        if (!NpcRandomAnimationCatalog.TypeAllowsRandomAnimation(npc.NpcType))
            return false;
        bool attackable = ZoneCombat.IsCombatNpcType(npc.NpcType);
        int max = attackable ? ZoneNpcSettings.MaxMonsterAnimation : ZoneNpcSettings.MaxNpcAnimation;
        return max > 0;
    }

    /// <summary>
    /// Mobius pulse gate: active region, alive, not fighting, not moving, not disabled by control effects or cast.
    /// </summary>
    public static bool CanPlay(ZoneEntity npc, long now)
    {
        if (!HasRandomAnimation(npc) || npc.CurHp <= 0)
            return false;
        if (npc.AggroTargetId > 0 || npc.Chasing || npc.ReturningHome)
            return false;
        if (npc.MoveActive)
            return false;
        if (npc.CastingUntilMs > now || ZoneWorld.IsImmobilized(npc))
            return false;
        return true;
    }

    public static (int MinSec, int MaxSec) IntervalSeconds(ZoneEntity npc)
    {
        bool attackable = npc.Attackable && ZoneCombat.IsCombatNpcType(npc.NpcType);
        return attackable
            ? (ZoneNpcSettings.MinMonsterAnimation, ZoneNpcSettings.MaxMonsterAnimation)
            : (ZoneNpcSettings.MinNpcAnimation, ZoneNpcSettings.MaxNpcAnimation);
    }

    public static bool TryPickIdleWire(ZoneEntity npc, Func<int, int, int> rndInclusive, out SocialActionId wire)
    {
        int id = rndInclusive(2, 3);
        wire = new SocialActionId(id);
        return id is >= 2 and <= 3;
    }

    public static bool TryPickTalkGreetingWire(ZoneEntity npc, Func<int, int, int> rndInclusive, out SocialActionId wire)
    {
        int id = rndInclusive(1, 8);
        wire = new SocialActionId(id);
        return id is >= 1 and <= 8;
    }

    /// <summary>Materialize-time flag from template + Mobius type overrides.</summary>
    public static bool ResolveTemplateEnabled(NpcTemplate template) =>
        NpcRandomAnimationCatalog.TypeAllowsRandomAnimation(template.Type) && template.RandomAnimation;
}