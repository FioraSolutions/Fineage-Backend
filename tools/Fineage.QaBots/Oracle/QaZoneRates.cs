namespace Fineage.QaBots.Oracle;

/// <summary>Configured server rates for live oracle checks (matches <c>ZoneRates</c> env names).</summary>
public readonly record struct QaZoneRates(double RateXp, double RateSp)
{
    public const string RateXpEnv = "FINEAGE_RATE_XP";
    public const string RateSpEnv = "FINEAGE_RATE_SP";

    public static QaZoneRates FromEnvironment() =>
        new(ReadPositive(RateXpEnv, 1), ReadPositive(RateSpEnv, 1));

    static double ReadPositive(string name, double defaultValue)
    {
        string? raw = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(raw))
            return defaultValue;
        if (!double.TryParse(raw, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double value) || value <= 0)
        {
            throw new InvalidOperationException(
                $"environment variable {name} must be a positive number, got '{raw}'");
        }

        return value;
    }
}