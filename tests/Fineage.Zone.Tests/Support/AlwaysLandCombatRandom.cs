namespace Fineage.Zone.Tests.Support;

/// <summary>Combat RNG that always picks the lowest roll so debuff land checks succeed when metadata is valid.</summary>
public sealed class AlwaysLandCombatRandom : Random
{
    public override int Next(int maxValue) => 0;

    public override int Next(int minValue, int maxValue) => minValue;
}