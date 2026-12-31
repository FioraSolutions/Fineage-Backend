using Fineage.QaBots;
using Fineage.QaBots.Scenarios;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class QaServerValidatorTests
{
    [Fact]
    public void Loadtest_teleport_rejected_when_scenario_forbids_relocate()
    {
        string? prev = Environment.GetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv);
        Environment.SetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv, "1");
        try
        {
            var scenario = new QaScenario
            {
                Name = "retail",
                ForbidLoadtestCombat = true,
                RelocateToSpawnOnEnter = false,
                LoginHost = "127.0.0.1",
                Waypoints = [new QaWaypoint { X = 1, Y = 2, Z = 3 }],
                Steps = [new QaScenarioStep { Id = "x", Behavior = "sit" }]
            };
            var result = QaServerValidator.ValidateEnvironment(scenario);
            Assert.False(result.Ok);
            Assert.Equal("loadtest_teleport_enabled", result.FailureCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv, prev);
        }
    }

    [Fact]
    public void Relocate_scenario_requires_loadtest_teleport_env()
    {
        string? prev = Environment.GetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv);
        Environment.SetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv, null);
        try
        {
            var scenario = new QaScenario
            {
                Name = "relocate",
                ForbidLoadtestCombat = true,
                RelocateToSpawnOnEnter = true,
                LoginHost = "127.0.0.1",
                Waypoints = [new QaWaypoint { X = 1, Y = 2, Z = 3 }],
                Steps = [new QaScenarioStep { Id = "x", Behavior = "sit" }]
            };
            var result = QaServerValidator.ValidateEnvironment(scenario);
            Assert.False(result.Ok);
            Assert.Equal("spawn_relocate_requires_loadtest_teleport", result.FailureCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv, prev);
        }
    }

    [Fact]
    public void Relocate_scenario_allows_loadtest_teleport_env()
    {
        string? prev = Environment.GetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv);
        Environment.SetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv, "1");
        try
        {
            var scenario = new QaScenario
            {
                Name = "relocate",
                ForbidLoadtestCombat = true,
                RelocateToSpawnOnEnter = true,
                LoginHost = "127.0.0.1",
                Waypoints = [new QaWaypoint { X = 1, Y = 2, Z = 3 }],
                Steps = [new QaScenarioStep { Id = "x", Behavior = "sit" }]
            };
            var result = QaServerValidator.ValidateEnvironment(scenario);
            Assert.True(result.Ok);
        }
        finally
        {
            Environment.SetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv, prev);
        }
    }
}