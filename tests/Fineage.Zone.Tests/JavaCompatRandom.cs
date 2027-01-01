namespace Fineage.Zone.Tests;

/// <summary>java.util.Random-compatible stream for aCis oracle parity tests (distinct from <see cref="Random"/>).</summary>
public sealed class JavaCompatRandom : Random
{
    ulong _seed;

    public JavaCompatRandom(int seed) =>
        _seed = (ulong)(((long)seed ^ 0x5DEECE66DL) & ((1L << 48) - 1));

    protected override double Sample() => NextBits(26) / (double)(1 << 26);

    public override int Next() => NextBits(31);

    public override int Next(int maxValue)
    {
        if (maxValue <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxValue));
        if ((maxValue & -maxValue) == maxValue)
            return (int)((maxValue * (long)NextBits(31)) >> 31);
        int bits;
        int val;
        do
        {
            bits = NextBits(31);
            val = bits % maxValue;
        } while (bits - val + (maxValue - 1) < 0);
        return val;
    }

    public override int Next(int minValue, int maxValue)
    {
        if (minValue >= maxValue)
            throw new ArgumentOutOfRangeException(nameof(minValue));
        int n = maxValue - minValue;
        return minValue + Next(n);
    }

    public override long NextInt64(long maxValue) => throw new NotSupportedException("Use Next(int) for aCis drop rolls.");

    int NextBits(int bits)
    {
        _seed = (_seed * 0x5DEECE66DL + 0xBUL) & ((1UL << 48) - 1);
        return (int)(_seed >> (48 - bits));
    }
}