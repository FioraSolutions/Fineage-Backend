using Fineage.Zone.Spawns;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class MobSpawnRespawnTests
{
    [Theory]
    [InlineData(60, 0, 60, 60)]
    [InlineData(60, 10, 50, 70)]
    [InlineData(12, 5, 7, 17)]
    public void Delay_bounds_match_symmetric_jitter(int delay, int random, int min, int max)
    {
        var (lo, hi) = MobSpawnRespawn.DelayBounds(delay, random);
        Assert.Equal(min, lo);
        Assert.Equal(max, hi);
    }

    [Fact]
    public void Symmetric_jitter_stays_within_bounds_over_many_rolls()
    {
        const int delay = 40;
        const int random = 12;
        var (min, max) = MobSpawnRespawn.DelayBounds(delay, random);
        var rng = new Random(10_392);
        for (int i = 0; i < 5_000; i++)
        {
            int rolled = MobSpawnRespawn.ComputeDelaySeconds(delay, random, rng);
            Assert.InRange(rolled, min, max);
        }
    }

    [Fact]
    public void Symmetric_jitter_can_reduce_delay_below_base()
    {
        var rng = new Random(10_392);
        bool seenBelow = false;
        for (int i = 0; i < 500; i++)
        {
            if (MobSpawnRespawn.ComputeDelaySeconds(40, 12, rng) < 40)
                seenBelow = true;
        }

        Assert.True(seenBelow);
    }
}