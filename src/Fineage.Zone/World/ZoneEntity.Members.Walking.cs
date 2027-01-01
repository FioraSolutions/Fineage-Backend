namespace Fineage.Zone.World;

sealed partial class ZoneEntity
{
    public string? WalkingRouteName { get; set; }
    public int WalkingPointIndex { get; set; }
    public bool WalkingForward { get; set; } = true;
    public long WalkingWaitUntilMs { get; set; }
    /// <summary>Mobius <c>WalkingTaskManager.stopMoving(suspend)</c>: patrol paused while a player is in talk range.</summary>
    public bool WalkingSuspendedForTalk { get; set; }
    public bool IsBoat { get; set; }
    public int BoatDefinitionId { get; set; }

    /// <summary>Mobius <c>Npc._nextRandomAnimationTime</c>.</summary>
    public long NextRandomAnimationMs { get; set; }

    /// <summary>Mobius <c>Npc._lastSocialBroadcast</c> throttle for <see cref="NpcRandomAnimationRules.MinimumSocialIntervalMs"/>.</summary>
    public long LastSocialBroadcastMs { get; set; }

    /// <summary>Set at materialize from <see cref="NpcRandomAnimationRules.ResolveTemplateEnabled"/>; false until then.</summary>
    public bool RandomAnimationEnabled { get; set; }

    /// <summary>aCis template <c>canMove</c> (false = immobile statue, siege door AI, …).</summary>
    public bool CanMove { get; set; } = true;

    /// <summary>aCis <c>setIsNoRndWalk(true)</c> on raid/grand bosses at spawn.</summary>
    public bool IsNoRndWalk { get; set; }
}