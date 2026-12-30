using Fineage.QaBots;
using Fineage.QaBots.Scenarios;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class QaServerValidatorTests : IDisposable
{
    readonly string? _teleport;
    readonly string? _ciSmoke;

    public QaServerValidatorTests()
    {
        _teleport = Environment.GetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv);
        _ciSmoke = Environment.GetEnvironmentVariable(QaServerValidator.CiSmokeEnv);
    }

    public void Dispose()
    {
        Restore(QaServerValidator.LoadTestTeleportEnv, _teleport);
        Restore(QaServerValidator.CiSmokeEnv, _ciSmoke);
    }

    static void Restore(string name, string? value)
    {
        if (value is null)
            Environment.SetEnvironmentVariable(name, null);
        else
            Environment.SetEnvironmentVariable(name, value);
    }

    static QaScenario MinimalScenario() =>
        new()
        {
            Name = "test",
            ForbidLoadtestCombat = true
        };

    [Fact]
    public void Rejects_teleport_without_ci_smoke_flag()
    {
        Environment.SetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv, "1");
        Environment.SetEnvironmentVariable(QaServerValidator.CiSmokeEnv, null);
        var result = QaServerValidator.ValidateEnvironment(MinimalScenario());
        Assert.False(result.Ok);
        Assert.Equal("loadtest_teleport_enabled", result.FailureCode);
    }

    [Fact]
    public void Allows_teleport_when_ci_smoke_flag_set()
    {
        Environment.SetEnvironmentVariable(QaServerValidator.LoadTestTeleportEnv, "1");
        Environment.SetEnvironmentVariable(QaServerValidator.CiSmokeEnv, "1");
        var result = QaServerValidator.ValidateEnvironment(MinimalScenario());
        Assert.True(result.Ok);
    }
}