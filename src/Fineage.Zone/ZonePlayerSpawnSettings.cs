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

    static bool _initialized;
    static int _spawnProtectionSeconds;

    /// <summary>Unit tests may override without touching the environment (same pattern as <see cref="ZoneCombatSettings"/>).</summary>
    internal static int? TestOverrideSpawnProtectionSeconds { get; set; }

    /// <summary>Seconds of spawn protection granted on <see cref="World.ZoneWorld.CompletePlayerTeleport"/> (0 = off).</summary>
    public static int SpawnProtectionSeconds
    {
        get
        {
            if (TestOverrideSpawnProtectionSeconds is { } overridden)
                return Math.Max(0, overridden);
            EnsureInitialized();
            return _spawnProtectionSeconds;
        }
    }

    static void EnsureInitialized()
    {
        if (_initialized)
            return;
        string? raw = Environment.GetEnvironmentVariable(SpawnProtectionSecondsVariable);
        _spawnProtectionSeconds = int.TryParse(raw, out int parsed) && parsed > 0 ? parsed : 0;
        _initialized = true;
    }
}