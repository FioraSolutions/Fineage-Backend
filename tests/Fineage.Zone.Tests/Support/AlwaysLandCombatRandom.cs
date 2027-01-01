namespace Fineage.Zone.Tests.Support;

/// <summary>
/// Combat RNG for integration tests that need debuffs and magic to land under normal metadata.
/// Debuff chance uses <c>Next(100) &lt; chance</c> or <c>&gt;= chance</c> with low rolls; aCis
/// <c>calcMagicSuccess</c> uses <c>Next(10000) &gt; failRate</c> (fail rate never above 9900).
/// </summary>
public sealed class AlwaysLandCombatRandom : Random
{
    public override int Next(int maxValue) =>
        maxValue == 10_000 ? 9_999 : 0;

    public override int Next(int minValue, int maxValue) =>
        maxValue == 10_000 ? 9_999 : minValue;
}