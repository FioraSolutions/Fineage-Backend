namespace Fineage.Security.Behavior;

public static class BehavioralObservationSettings
{
    public const string EnabledEnvironmentVariable = "FINEAGE_BEHAVIORAL_OBSERVE_ENABLED";

    public static bool IsEnabledFromEnvironment() =>
        ParseEnabled(Environment.GetEnvironmentVariable(EnabledEnvironmentVariable));

    public static bool ParseEnabled(string? value) =>
        string.Equals(value, "1", StringComparison.Ordinal)
        || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
}