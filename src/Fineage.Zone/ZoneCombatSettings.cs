namespace Fineage.Zone;

/// <summary>
/// Combat fan-out toggles (env). Extended polearm splash on <see cref="Fineage.Net.Contract.NetOpcode.AttackState"/>
/// stays off until operators and clients are ready (<see cref="EnableExtendedAttackSplashVariable"/>).
/// </summary>
public static class ZoneCombatSettings
{
    public const string EnableExtendedAttackSplashVariable = "FINEAGE_ENABLE_EXTENDED_ATTACK_SPLASH";

    static bool _initialized;
    static bool _cachedEnableExtendedAttackSplash;
    static bool? _testOverrideEnableExtendedAttackSplash;

    /// <summary>
    /// When true, polearm swings attach per-target splash rows on the Attack extended wire tail (CL-6).
    /// Default false: same 53-byte single-hit frame as legacy production.
    /// </summary>
    public static bool EnableExtendedAttackSplash
    {
        get
        {
            if (_testOverrideEnableExtendedAttackSplash is { } overridden)
                return overridden;
            EnsureInitialized();
            return _cachedEnableExtendedAttackSplash;
        }
    }

    public static bool ParseEnableFlag(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var token = text.Trim();
        return token == "1"
               || token.Equals("true", StringComparison.OrdinalIgnoreCase)
               || token.Equals("yes", StringComparison.OrdinalIgnoreCase);
    }

    static void EnsureInitialized()
    {
        if (_initialized)
            return;
        _cachedEnableExtendedAttackSplash =
            ParseEnableFlag(Environment.GetEnvironmentVariable(EnableExtendedAttackSplashVariable));
        _initialized = true;
    }

    /// <summary>Overrides <see cref="EnableExtendedAttackSplash"/> for tests in the extended-splash collection.</summary>
    internal static void SetEnableExtendedAttackSplashForTests(bool? value) =>
        _testOverrideEnableExtendedAttackSplash = value;

    internal static void ResetEnableExtendedAttackSplashForTests()
    {
        _testOverrideEnableExtendedAttackSplash = null;
        _initialized = false;
        _cachedEnableExtendedAttackSplash = false;
    }
}