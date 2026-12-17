using Fineage.LoadTest;
using Xunit;

namespace Fineage.LoadTest.Tests;

[CollectionDefinition("Load test environment", DisableParallelization = true)]
public sealed class LoadTestEnvironmentCollection;

[Collection("Load test environment")]
public sealed class LoadTestEnvironmentTests
{
    [Fact]
    public void RequirePassword_throws_when_env_missing()
    {
        string? prior = Environment.GetEnvironmentVariable(LoadTestEnvironment.PasswordVariable);
        try
        {
            Environment.SetEnvironmentVariable(LoadTestEnvironment.PasswordVariable, null);
            var ex = Assert.Throws<InvalidOperationException>(() => LoadTestEnvironment.RequirePassword());
            Assert.Contains(LoadTestEnvironment.PasswordVariable, ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(LoadTestEnvironment.PasswordVariable, prior);
        }
    }

    [Fact]
    public void ScenarioLoader_requires_password_env()
    {
        string? prior = Environment.GetEnvironmentVariable(LoadTestEnvironment.PasswordVariable);
        try
        {
            Environment.SetEnvironmentVariable(LoadTestEnvironment.PasswordVariable, null);
            var ex = Assert.Throws<InvalidOperationException>(() =>
                ScenarioLoader.Load(Path.Combine("Fixtures", "minimal-scenario.yaml")));
            Assert.Contains(LoadTestEnvironment.PasswordVariable, ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(LoadTestEnvironment.PasswordVariable, prior);
        }
    }

    [Fact]
    public void ScenarioLoader_sets_password_from_env()
    {
        string? prior = Environment.GetEnvironmentVariable(LoadTestEnvironment.PasswordVariable);
        try
        {
            Environment.SetEnvironmentVariable(LoadTestEnvironment.PasswordVariable, HandoffTestSecrets.LoadTestPassword);
            var scenario = ScenarioLoader.Load(Path.Combine("Fixtures", "minimal-scenario.yaml"));
            Assert.Equal(HandoffTestSecrets.LoadTestPassword, scenario.Password);
        }
        finally
        {
            Environment.SetEnvironmentVariable(LoadTestEnvironment.PasswordVariable, prior);
        }
    }
}