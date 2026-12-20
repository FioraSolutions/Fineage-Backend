namespace Fineage.Security.Gameplay;

/// <summary>Combat abuse heuristics that complement normal attack refusal / approach logic.</summary>
public static class GameplayCombatGuard
{
    /// <summary>Mobius surrounding-region span; attacks beyond this cannot be legitimate swing initiation.</summary>
    public const int MaxLegitimateEngageDistance = 4096;

    /// <summary>Unreachable path spam: refuse approach and still be far outside melee reach.</summary>
    public const int UnreachableSpamDistanceBeyondReach = 1200;

    public static bool TryCreateAttackAnomaly(
        long unixMilliseconds,
        int characterObjectId,
        string? account,
        int targetObjectId,
        int distanceXy,
        int attackReach,
        bool approachFailed,
        out GameplaySecurityEvent securityEvent)
    {
        securityEvent = default;
        if (distanceXy > MaxLegitimateEngageDistance)
        {
            securityEvent = new GameplaySecurityEvent(
                unixMilliseconds,
                characterObjectId,
                account,
                GameplaySecurityEventKind.CombatAnomaly,
                reasonCode: "attack_out_of_region",
                detail: $"target={targetObjectId} dist={distanceXy} reach={attackReach}",
                command: "attack_request");
            return true;
        }

        if (approachFailed && distanceXy > attackReach + UnreachableSpamDistanceBeyondReach)
        {
            securityEvent = new GameplaySecurityEvent(
                unixMilliseconds,
                characterObjectId,
                account,
                GameplaySecurityEventKind.CombatAnomaly,
                reasonCode: "unreachable_attack_spam",
                detail: $"target={targetObjectId} dist={distanceXy} reach={attackReach}",
                command: "attack_request");
            return true;
        }

        return false;
    }
}