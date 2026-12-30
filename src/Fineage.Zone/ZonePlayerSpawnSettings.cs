namespace Fineage.Zone;

/// <summary>
/// aCis <c>Config.PLAYER_SPAWN_PROTECTION</c> (<c>players.properties</c> / <c>PlayerSpawnProtection</c>).
/// Pinned <c>ref/acis-382-stable</c> has no gameserver config snapshot; the aCis mirror default is
/// <c>players.getProperty("PlayerSpawnProtection", 0)</c> → <b>0</b> (disabled unless operators set it).
/// </summary>
public static class ZonePlayerSpawnSettings
{
    public const string SpawnProtectionSecondsVariable = "FINEAGE_PLAYER_SPAWN_PROTECTION_SECONDS";

    /// <summary>aCis defers player <c>onTeleported</c> until <c>Appearing</c>; fallback if the packet never arrives.</summary>
    public const int ClientTeleportPendingTimeoutMs = 15_000;

    /// <summary>Production default when the env var is unset or empty.</summary>
    public const int DefaultSpawnProtectionSeconds = 0;

    /// <summary>Read spawn-protection seconds from the environment (host startup).</summary>
    public static int SpawnProtectionSecondsFromEnvironment() =>
        ParseSpawnProtectionSeconds(Environment.GetEnvironmentVariable(SpawnProtectionSecondsVariable));

    /// <summary>
    /// Non-negative seconds. Empty/unset → <see cref="DefaultSpawnProtectionSeconds"/>.
    /// Invalid non-empty values throw (no silent fallback).
    /// </summary>
    public static int ParseSpawnProtectionSeconds(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return DefaultSpawnProtectionSeconds;
        if (!int.TryParse(raw, out int parsed) || parsed < 0)
            throw new InvalidOperationException(
                $"{SpawnProtectionSecondsVariable}='{raw}' must be a non-negative integer.");
        return parsed;
    }
}