namespace Fineage.Game.AntiBot;

public static class BotSuspicionSettings
{
    public const string EnabledEnvironmentVariable = "FINEAGE_BOT_SUSPICION_TELEMETRY_ENABLED";

    public static bool IsEnabledFromEnvironment() =>
        ParseEnabled(Environment.GetEnvironmentVariable(EnabledEnvironmentVariable));

    public static bool ParseEnabled(string? value) =>
        string.Equals(value, "1", StringComparison.Ordinal)
        || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
}