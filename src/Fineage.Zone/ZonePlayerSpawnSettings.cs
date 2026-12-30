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

    /// <summary>Seconds of spawn protection granted on <see cref="World.ZoneWorld.CompletePlayerTeleport"/> (0 = off).</summary>
    public static int SpawnProtectionSeconds
    {
        get
        {
            EnsureInitialized();
            return _spawnProtectionSeconds;
        }
    }

    /// <summary>Test override; does not read the environment.</summary>
    internal static int? TestOverrideSpawnProtectionSeconds { get; set; }

    public static void ResetForTests()
    {
        _initialized = false;
        _spawnProtectionSeconds = 0;
        TestOverrideSpawnProtectionSeconds = null;
    }

    static void EnsureInitialized()
    {
        if (_initialized)
            return;
        if (TestOverrideSpawnProtectionSeconds is { } overridden)
            _spawnProtectionSeconds = Math.Max(0, overridden);
        else
        {
            string? raw = Environment.GetEnvironmentVariable(SpawnProtectionSecondsVariable);
            _spawnProtectionSeconds = int.TryParse(raw, out int parsed) && parsed > 0 ? parsed : 0;
        }
        _initialized = true;
    }
}