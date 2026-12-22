namespace Fineage.Security.Gameplay;

public static class GameplaySecuritySettings
{
    public const string EnabledEnvironmentVariable = "FINEAGE_GAMEPLAY_SECURITY_ENABLED";

    public static bool IsEnabledFromEnvironment() =>
        ParseEnabled(Environment.GetEnvironmentVariable(EnabledEnvironmentVariable));

    public static bool ParseEnabled(string? value) =>
        string.Equals(value, "1", StringComparison.Ordinal)
        || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
}