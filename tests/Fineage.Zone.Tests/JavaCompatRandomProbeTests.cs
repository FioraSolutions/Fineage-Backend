using Xunit;

namespace Fineage.Zone.Tests;

public sealed class JavaCompatRandomProbeTests
{
    [Theory]
    [InlineData(7, 164236, 249164)]
    [InlineData(42, 431130, 392763)]
    public void NextInt_matches_java_util_Random(int seed, int first, int second)
    {
        var r = new JavaCompatRandom(seed);
        Assert.Equal(first, r.Next(1_000_000));
        Assert.Equal(second, r.Next(1_000_000));
    }
}