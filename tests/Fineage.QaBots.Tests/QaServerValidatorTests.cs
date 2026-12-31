using Fineage.QaBots;
using Fineage.QaBots.Scenarios;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class QaServerValidatorTests
{
    [Fact]
    public void Ambient_loadtest_teleport_env_does_not_fail_smoke_1b()
    {
        string? previous = Environment.GetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv);
        try
        {
            Environment.SetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv, "1");
            var scenario = new QaScenario
            {
                Name = "smoke-1b",
                ForbidLoadtestCombat = true,
                RequireLoadtestSpawnRelocate = false
            };
            var result = QaServerValidator.ValidateEnvironment(scenario);
            Assert.True(result.Ok, result.Detail);
        }
        finally
        {
            Environment.SetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv, previous);
        }
    }

    [Fact]
    public void Require_relocate_without_teleport_env_fails()
    {
        string? previous = Environment.GetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv);
        try
        {
            Environment.SetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv, null);
            var scenario = new QaScenario
            {
                Name = "smoke-2c-mini",
                RequireLoadtestSpawnRelocate = true
            };
            var result = QaServerValidator.ValidateEnvironment(scenario);
            Assert.False(result.Ok);
            Assert.Equal("loadtest_teleport_required", result.FailureCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv, previous);
        }
    }

    [Fact]
    public void Require_relocate_with_teleport_env_passes()
    {
        string? previous = Environment.GetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv);
        try
        {
            Environment.SetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv, "1");
            var scenario = new QaScenario
            {
                Name = "smoke-2c-mini",
                RequireLoadtestSpawnRelocate = true
            };
            var result = QaServerValidator.ValidateEnvironment(scenario);
            Assert.True(result.Ok, result.Detail);
        }
        finally
        {
            Environment.SetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv, previous);
        }
    }
}