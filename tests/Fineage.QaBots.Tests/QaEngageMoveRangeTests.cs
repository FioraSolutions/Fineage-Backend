using Fineage.QaBots.Behaviors;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class QaEngageMoveRangeTests
{
    [Fact]
    public void Default_move_arrival_wider_than_melee_engage()
    {
        const int defaultMoveArrival = 200;
        Assert.True(defaultMoveArrival > FightNpcBehavior.EngageMoveRange);
    }

    /// <summary>
    /// CI party_xp_equal stall at dist=185: MoveToAsync(200) returned OK while AttackUntilKill needs ≤140.
    /// </summary>
    [Fact]
    public void Engage_gap_requires_melee_arrival_radius()
    {
        int stallDist = 185;
        Assert.InRange(stallDist, FightNpcBehavior.EngageMoveRange + 1, 200);
    }
}