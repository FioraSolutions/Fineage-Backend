namespace Fineage.Game;

/// <summary>
/// Pinned aCis Interlude C6 PvP flag timing and karma wash divisors (382 stable defaults).
/// </summary>
/// <remarks>
/// <para>
/// <c>PVP_NORMAL_TIME</c> / <c>PVP_PVP_TIME</c>:
/// <c>ref/acis-382-stable</c> upstream
/// <c>Config.loadPlayers()</c> — <c>PVP_NORMAL_TIME = players.getProperty("PvPVsNormalTime", 15000)</c>;
/// <c>PVP_PVP_TIME = players.getProperty("PvPVsPvPTime", 30000)</c>.
/// </para>
/// <para>
/// Blink window: <c>PvpFlagTaskManager</c> (382 stable) — <c>currentTime &gt; (timeLeft - 5000)</c> → flag 2.
/// </para>
/// <para>
/// Karma wash divisor: <c>Formulas.calculateKarmaLost</c> — <c>exp / karmaMods[level] / 15</c>.
/// </para>
/// </remarks>
public static class AcisPvpKarmaDefaults
{
    /// <summary>aCis <c>Config.PVP_NORMAL_TIME</c> default (ms).</summary>
    public const int PvpNormalTimeMs = 15_000;

    /// <summary>aCis <c>Config.PVP_PVP_TIME</c> default (ms).</summary>
    public const int PvpVsPvpTimeMs = 30_000;

    /// <summary>aCis <c>PvpFlagTaskManager</c> blink lead (ms).</summary>
    public const int PvpBlinkMs = 5_000;

    /// <summary>aCis <c>Formulas.calculateKarmaLost</c> divisor (not Mobius /30).</summary>
    public const int KarmaLostDivisor = 15;
}