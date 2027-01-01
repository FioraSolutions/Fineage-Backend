using Fineage.LoadTest.Metrics;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots;

public sealed record QaServerValidationResult(bool Ok, string? FailureCode, string? Detail);

public static class QaServerValidator
{
    public const string LoadTestCombatEnv = "FINEAGE_ZONE_LOADTEST_COMBAT";
    public const string LoadTestTeleportEnv = "FINEAGE_ZONE_LOADTEST_TELEPORT";
    public const int LoadTestCombatLevel = 77;
    public const int WarlordClassId = 3;

    static bool EnvEnabled(string name) =>
        string.Equals(Environment.GetEnvironmentVariable(name), "1", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Environment.GetEnvironmentVariable(name), "true", StringComparison.OrdinalIgnoreCase);

    public static QaServerValidationResult ValidateEnvironment(QaScenario scenario)
    {
        if (scenario.ForbidLoadtestCombat && EnvEnabled(LoadTestCombatEnv))
        {
            return new QaServerValidationResult(
                false,
                "loadtest_combat_enabled",
                $"{LoadTestCombatEnv} is set; QA scenarios require retail progression.");
        }

        // Zone may have load-test teleport enabled for a later scenario in the same CI net session;
        // only scenarios with RequireLoadtestSpawnRelocate send TeleportToLocation on enter.
        if (scenario.RequireLoadtestSpawnRelocate && !EnvEnabled(LoadTestTeleportEnv))
        {
            return new QaServerValidationResult(
                false,
                "loadtest_teleport_required",
                $"{LoadTestTeleportEnv}=1 required for {scenario.Name} (spawn relocate / clan AOI co-spawn); start zone with load-test teleport enabled.");
        }

        if (scenario.PlaceBotsAtScenarioSpawn && !EnvEnabled(LoadTestTeleportEnv))
        {
            return new QaServerValidationResult(
                false,
                "spawn_placement_teleport_required",
                $"scenario places bots at spawn coordinates; start the zone with {LoadTestTeleportEnv}=1 " +
                "(harness spawn placement only, not combat teleports).");
        }

        return new QaServerValidationResult(true, null, null);
    }

    public static QaServerValidationResult ValidateScenarioSpawn(
        QaScenario scenario,
        QaWorldSnapshot snapshot,
        int expectedX,
        int expectedY,
        int arrivalRadius = 350)
    {
        if (!scenario.PlaceBotsAtScenarioSpawn)
            return new QaServerValidationResult(true, null, null);

        long dx = snapshot.X - (long)expectedX;
        long dy = snapshot.Y - (long)expectedY;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist > arrivalRadius)
        {
            return new QaServerValidationResult(
                false,
                "spawn_placement_failed",
                $"expected near {expectedX},{expectedY} (radius {arrivalRadius}), observed {snapshot.X},{snapshot.Y},{snapshot.Z} ({dist:0} units away); " +
                "check FINEAGE_ZONE_LOADTEST_TELEPORT=1 and FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX");
        }

        return new QaServerValidationResult(true, null, null);
    }

    public static QaServerValidationResult ValidateCharacterState(
        QaScenario scenario,
        QaWorldSnapshot snapshot,
        bool allowPanelResumeAboveExpectedLevel = false)
    {
        if (!allowPanelResumeAboveExpectedLevel && snapshot.Level != scenario.ExpectedStartingLevel)
        {
            return new QaServerValidationResult(
                false,
                "starting_level_mismatch",
                $"expected level {scenario.ExpectedStartingLevel}, observed {snapshot.Level}");
        }

        if (allowPanelResumeAboveExpectedLevel && snapshot.Level < scenario.ExpectedStartingLevel)
        {
            return new QaServerValidationResult(
                false,
                "starting_level_mismatch",
                $"expected at least level {scenario.ExpectedStartingLevel}, observed {snapshot.Level}");
        }

        if (scenario.ForbidLoadtestCombat)
        {
            if (snapshot.Level >= LoadTestCombatLevel - 5)
            {
                return new QaServerValidationResult(
                    false,
                    "loadtest_combat_profile",
                    $"level {snapshot.Level} looks like load-test combat promotion");
            }

            if (snapshot.ClassId == WarlordClassId && scenario.ClassId == 0)
            {
                return new QaServerValidationResult(
                    false,
                    "loadtest_warlord_class",
                    "observed Warlord class on a Human Fighter scenario");
            }
        }

        return new QaServerValidationResult(true, null, null);
    }

    public static long ReadLedgerViolations(PrometheusSample? sample) =>
        sample?.LedgerInvariantViolations ?? 0;
}