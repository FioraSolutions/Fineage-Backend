namespace Fineage.Security.Gameplay;

/// <summary>
/// False-positive-safe movement abuse heuristics. Correction thresholds on Zone remain authoritative;
/// anomalies fire only on extreme drift or impossible implied client speed.
/// </summary>
public static class GameplayMovementGuard
{
    /// <summary>Drift beyond this multiple of the legit ValidatePosition allowance is treated as evidence.</summary>
    public const double AbuseDriftMultiplier = 4.0;

    /// <summary>Floor for extreme XY drift (~11 m) so low-speed corrections never flag abuse alone.</summary>
    public const int MinExtremeDriftXy = 600;

    /// <summary>Allow burst above template cap for buffs / minor desync; stays below obvious speed hacks.</summary>
    public const double ImpliedSpeedMultiplier = 1.45;

    /// <summary>Ignore implied-speed checks on very short intervals (jitter / batching).</summary>
    public const long MinImpliedSpeedIntervalMs = 250;

    public static bool TryCreateExtremeDriftAnomaly(
        long unixMilliseconds,
        int characterObjectId,
        string? account,
        int serverX,
        int serverY,
        int serverZ,
        int clientX,
        int clientY,
        int clientZ,
        int measuredDriftXy,
        int measuredDriftZ,
        double allowedDriftXy,
        out GameplaySecurityEvent securityEvent)
    {
        securityEvent = default;
        if (measuredDriftXy <= allowedDriftXy)
            return false;

        double abuseThreshold = Math.Max(MinExtremeDriftXy, allowedDriftXy * AbuseDriftMultiplier);
        if (measuredDriftXy < abuseThreshold)
            return false;

        securityEvent = new GameplaySecurityEvent(
            unixMilliseconds,
            characterObjectId,
            account,
            GameplaySecurityEventKind.MovementAnomaly,
            reasonCode: "extreme_position_drift",
            detail: $"dxy={measuredDriftXy} dz={measuredDriftZ} allowXy={allowedDriftXy:F0} srv={serverX},{serverY},{serverZ} cli={clientX},{clientY},{clientZ}",
            command: "validate_position");
        return true;
    }

    public static bool TryCreateImpliedSpeedAnomaly(
        ref GameplayMovementClientSample previous,
        long unixMilliseconds,
        int characterObjectId,
        string? account,
        int clientX,
        int clientY,
        int clientZ,
        float authoritativeMaxRunSpeed,
        float globalMaxRunSpeedCap,
        out GameplaySecurityEvent securityEvent)
    {
        securityEvent = default;
        if (!previous.HasValue)
        {
            previous = new GameplayMovementClientSample
            {
                HasValue = true,
                UnixMilliseconds = unixMilliseconds,
                X = clientX,
                Y = clientY,
                Z = clientZ,
            };
            return false;
        }

        long dt = unixMilliseconds - previous.UnixMilliseconds;
        // Keep the anchor sample until the evaluation window elapses so rapid movement packets cannot
        // slide the baseline forward and evade implied-speed checks.
        if (dt < MinImpliedSpeedIntervalMs)
            return false;

        double dx = clientX - previous.X;
        double dy = clientY - previous.Y;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        double impliedSpeed = dist / (dt / 1000.0);
        double cappedRunSpeed = Math.Min(authoritativeMaxRunSpeed, globalMaxRunSpeedCap);
        double cap = cappedRunSpeed * ImpliedSpeedMultiplier;

        previous.UnixMilliseconds = unixMilliseconds;
        previous.X = clientX;
        previous.Y = clientY;
        previous.Z = clientZ;

        if (impliedSpeed <= cap || dist < MinExtremeDriftXy / 2)
            return false;

        securityEvent = new GameplaySecurityEvent(
            unixMilliseconds,
            characterObjectId,
            account,
            GameplaySecurityEventKind.MovementAnomaly,
            reasonCode: "implied_speed_excess",
            detail: $"impliedSpeed={impliedSpeed:F0} cap={cap:F0} dist={dist:F0} dtMs={dt}",
            command: "validate_position");
        return true;
    }
}