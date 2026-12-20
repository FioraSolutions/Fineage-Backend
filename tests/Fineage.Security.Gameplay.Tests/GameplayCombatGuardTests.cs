using Fineage.Security.Gameplay;
using Xunit;

namespace Fineage.Security.Gameplay.Tests;

public sealed class GameplayCombatGuardTests
{
    [Fact]
    public void Nearby_unreachable_approach_does_not_emit_anomaly()
    {
        bool flagged = GameplayCombatGuard.TryCreateAttackAnomaly(
            1,
            7,
            "hero",
            targetObjectId: 99,
            distanceXy: 400,
            attackReach: 80,
            approachFailed: true,
            out _);
        Assert.False(flagged);
    }

    [Fact]
    public void Far_unreachable_attack_emits_anomaly()
    {
        bool flagged = GameplayCombatGuard.TryCreateAttackAnomaly(
            1,
            7,
            "hero",
            targetObjectId: 99,
            distanceXy: 2_500,
            attackReach: 80,
            approachFailed: true,
            out GameplaySecurityEvent ev);
        Assert.True(flagged);
        Assert.Equal("unreachable_attack_spam", ev.ReasonCode);
    }

    [Fact]
    public void Attack_beyond_surrounding_region_emits_anomaly()
    {
        bool flagged = GameplayCombatGuard.TryCreateAttackAnomaly(
            1,
            7,
            "hero",
            targetObjectId: 99,
            distanceXy: 9_000,
            attackReach: 80,
            approachFailed: false,
            out GameplaySecurityEvent ev);
        Assert.True(flagged);
        Assert.Equal("attack_out_of_region", ev.ReasonCode);
    }
}