using Fineage.Zone;
using Xunit;

namespace Fineage.Zone.Tests;

[Collection("Zone load-test gate")]
public sealed class LoadTestCombatSettingsEnvironmentTests
{
    [Fact]
    public void FromEnvironment_leaves_prefix_null_when_unset()
    {
        using var _ = LoadTestEnvScope.Clear(
            LoadTestCombatSettings.EnvVar,
            LoadTestCombatSettings.TeleportEnvVar,
            LoadTestCombatSettings.AccountPrefixVar);
        LoadTestCombatSettings settings = LoadTestCombatSettings.FromEnvironment();
        Assert.Null(settings.AccountPrefix);
        Assert.False(settings.Enabled);
        Assert.False(settings.RequiresHighTcpConnectionFanout);
    }

    [Fact]
    public void FromEnvironment_preserves_prefix_with_combat_profile_disabled()
    {
        using var prefix = LoadTestEnvScope.Set(LoadTestCombatSettings.AccountPrefixVar, "loadbot");
        using var combat = LoadTestEnvScope.Clear(LoadTestCombatSettings.EnvVar);
        LoadTestCombatSettings settings = LoadTestCombatSettings.FromEnvironment();
        Assert.Equal("loadbot", settings.AccountPrefix);
        Assert.False(settings.Enabled);
        Assert.True(settings.RequiresHighTcpConnectionFanout);
    }
}

file static class LoadTestEnvScope
{
    public static IDisposable Set(string name, string value)
    {
        string? previous = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value);
        return new Reset(name, previous);
    }

    public static IDisposable Clear(params string[] names)
    {
        var previous = names.Select(n => (n, Environment.GetEnvironmentVariable(n))).ToArray();
        foreach (string name in names)
            Environment.SetEnvironmentVariable(name, null);
        return new ResetMany(previous);
    }

    sealed class Reset(string name, string? previous) : IDisposable
    {
        public void Dispose() => Environment.SetEnvironmentVariable(name, previous);
    }

    sealed class ResetMany((string Name, string? Previous)[] previous) : IDisposable
    {
        public void Dispose()
        {
            foreach ((string name, string? value) in previous)
                Environment.SetEnvironmentVariable(name, value);
        }
    }
}