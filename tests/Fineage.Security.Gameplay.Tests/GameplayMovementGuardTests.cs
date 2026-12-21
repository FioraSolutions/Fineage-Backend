using Fineage.Security.Gameplay;
using Xunit;

namespace Fineage.Security.Gameplay.Tests;

public sealed class GameplayMovementGuardTests
{
    [Fact]
    public void Moderate_lag_drift_does_not_emit_extreme_anomaly()
    {
        double allowed = 150 + 120 * 1.2;
        bool flagged = GameplayMovementGuard.TryCreateExtremeDriftAnomaly(
            1_000,
            7,
            "hero",
            serverX: 0,
            serverY: 0,
            serverZ: 0,
            clientX: 250,
            clientY: 0,
            clientZ: 0,
            measuredDriftXy: 250,
            measuredDriftZ: 0,
            allowedDriftXy: allowed,
            out _);
        Assert.False(flagged);
    }

    [Fact]
    public void Extreme_drift_emits_movement_anomaly()
    {
        double allowed = 150;
        bool flagged = GameplayMovementGuard.TryCreateExtremeDriftAnomaly(
            2_000,
            7,
            "hero",
            serverX: 0,
            serverY: 0,
            serverZ: 0,
            clientX: 5_000,
            clientY: 0,
            clientZ: 0,
            measuredDriftXy: 5_000,
            measuredDriftZ: 10,
            allowedDriftXy: allowed,
            out GameplaySecurityEvent ev);
        Assert.True(flagged);
        Assert.Equal(GameplaySecurityEventKind.MovementAnomaly, ev.Kind);
        Assert.Equal("extreme_position_drift", ev.ReasonCode);
    }

    [Fact]
    public void Legitimate_run_between_heartbeats_does_not_emit_speed_anomaly()
    {
        GameplayMovementClientSample sample = default;
        Assert.False(GameplayMovementGuard.TryCreateImpliedSpeedAnomaly(
            ref sample,
            unixMilliseconds: 5_000,
            characterObjectId: 1,
            account: "hero",
            clientX: 200,
            clientY: 0,
            clientZ: 0,
            authoritativeMaxRunSpeed: 120,
            globalMaxRunSpeedCap: 250,
            out _));

        bool flagged = GameplayMovementGuard.TryCreateImpliedSpeedAnomaly(
            ref sample,
            unixMilliseconds: 6_500,
            characterObjectId: 1,
            account: "hero",
            clientX: 300,
            clientY: 0,
            clientZ: 0,
            authoritativeMaxRunSpeed: 120,
            globalMaxRunSpeedCap: 250,
            out _);
        Assert.False(flagged);
    }

    [Fact]
    public void Rapid_sub_window_packets_still_evaluate_from_anchor_and_flag_speed_hacks()
    {
        GameplayMovementClientSample sample = default;
        Assert.False(GameplayMovementGuard.TryCreateImpliedSpeedAnomaly(
            ref sample,
            unixMilliseconds: 1_000,
            characterObjectId: 1,
            account: "hero",
            clientX: 0,
            clientY: 0,
            clientZ: 0,
            authoritativeMaxRunSpeed: 120,
            globalMaxRunSpeedCap: 250,
            out _));

        for (int step = 1; step <= 2; step++)
        {
            Assert.False(GameplayMovementGuard.TryCreateImpliedSpeedAnomaly(
                ref sample,
                unixMilliseconds: 1_000 + step * 100,
                characterObjectId: 1,
                account: "hero",
                clientX: step * 100,
                clientY: 0,
                clientZ: 0,
                authoritativeMaxRunSpeed: 120,
                globalMaxRunSpeedCap: 250,
                out _));
        }

        bool flagged = GameplayMovementGuard.TryCreateImpliedSpeedAnomaly(
            ref sample,
            unixMilliseconds: 1_300,
            characterObjectId: 1,
            account: "hero",
            clientX: 8_000,
            clientY: 0,
            clientZ: 0,
            authoritativeMaxRunSpeed: 120,
            globalMaxRunSpeedCap: 250,
            out GameplaySecurityEvent ev);
        Assert.True(flagged);
        Assert.Equal("implied_speed_excess", ev.ReasonCode);
    }

    [Fact]
    public void Global_run_speed_cap_bounds_implied_speed_even_when_authoritative_is_higher()
    {
        GameplayMovementClientSample sample = default;
        GameplayMovementGuard.TryCreateImpliedSpeedAnomaly(
            ref sample,
            unixMilliseconds: 0,
            characterObjectId: 1,
            account: "hero",
            clientX: 0,
            clientY: 0,
            clientZ: 0,
            authoritativeMaxRunSpeed: 400,
            globalMaxRunSpeedCap: 250,
            out _);

        double legitCap = 250 * GameplayMovementGuard.ImpliedSpeedMultiplier;
        int legitDist = (int)(legitCap * 0.5);
        Assert.False(GameplayMovementGuard.TryCreateImpliedSpeedAnomaly(
            ref sample,
            unixMilliseconds: 500,
            characterObjectId: 1,
            account: "hero",
            clientX: legitDist,
            clientY: 0,
            clientZ: 0,
            authoritativeMaxRunSpeed: 400,
            globalMaxRunSpeedCap: 250,
            out _));

        bool flagged = GameplayMovementGuard.TryCreateImpliedSpeedAnomaly(
            ref sample,
            unixMilliseconds: 1_000,
            characterObjectId: 1,
            account: "hero",
            clientX: legitDist + 5_000,
            clientY: 0,
            clientZ: 0,
            authoritativeMaxRunSpeed: 400,
            globalMaxRunSpeedCap: 250,
            out _);
        Assert.True(flagged);
    }

    [Fact]
    public void Teleport_like_client_jump_emits_implied_speed_anomaly()
    {
        GameplayMovementClientSample sample = default;
        GameplayMovementGuard.TryCreateImpliedSpeedAnomaly(
            ref sample,
            unixMilliseconds: 1_000,
            characterObjectId: 1,
            account: "hero",
            clientX: 0,
            clientY: 0,
            clientZ: 0,
            authoritativeMaxRunSpeed: 120,
            globalMaxRunSpeedCap: 250,
            out _);

        bool flagged = GameplayMovementGuard.TryCreateImpliedSpeedAnomaly(
            ref sample,
            unixMilliseconds: 2_000,
            characterObjectId: 1,
            account: "hero",
            clientX: 8_000,
            clientY: 0,
            clientZ: 0,
            authoritativeMaxRunSpeed: 120,
            globalMaxRunSpeedCap: 250,
            out GameplaySecurityEvent ev);
        Assert.True(flagged);
        Assert.Equal("implied_speed_excess", ev.ReasonCode);
    }
}