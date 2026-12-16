using Fineage.Game;
using Fineage.Login;
using Fineage.Zone;
using Fineage.Zone.Security;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>#1307 SEC-2: admin policy fail-closed (environment, wildcard, account binding, production load-test).</summary>
[Collection("Zone admin gate")]
public sealed class AdminFailClosedTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "fineage-admin-fail-closed-" + Guid.NewGuid().ToString("N"));
    readonly Dictionary<string, string?> _saved = [];

    public AdminFailClosedTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
        foreach (var pair in _saved)
        {
            if (pair.Value == null)
                Environment.SetEnvironmentVariable(pair.Key, null);
            else
                Environment.SetEnvironmentVariable(pair.Key, pair.Value);
        }
    }

    void SetEnv(string name, string? value)
    {
        if (!_saved.ContainsKey(name))
            _saved[name] = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value, EnvironmentVariableTarget.Process);
    }

    [Fact]
    public void Missing_FINEAGE_ENV_throws()
    {
        SetEnv(FineageEnvironment.Variable, null);
        Assert.Null(Environment.GetEnvironmentVariable(FineageEnvironment.Variable));
        var ex = Assert.Throws<InvalidOperationException>(() => FineageEnvironment.Resolve());
        Assert.Contains(FineageEnvironment.Variable, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unknown_FINEAGE_ENV_throws_instead_of_defaulting()
    {
        SetEnv(FineageEnvironment.Variable, "staging");
        var ex = Assert.Throws<InvalidOperationException>(() => FineageEnvironment.Resolve());
        Assert.Contains("unknown", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Wildcard_in_allowlist_file_throws_on_load()
    {
        File.WriteAllText(Path.Combine(_dir, ZoneAdminPolicy.CharactersFileName), """{ "accounts": ["*"] }""");
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ZoneAdminPolicy.LoadFromEnvironment(
                FineageDeployment.Development,
                adminEnvText: "1",
                dataDir: _dir));
        Assert.Contains("*", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Empty_role_account_key_throws_on_load()
    {
        File.WriteAllText(Path.Combine(_dir, ZoneAdminPolicy.CharactersFileName), """{ "roles": { "": "gm" } }""");
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ZoneAdminPolicy.LoadFromEnvironment(FineageDeployment.Development, adminEnvText: "1", dataDir: _dir));
        Assert.Contains("roles entry 0", ex.Message, StringComparison.Ordinal);
        Assert.Contains(_dir, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Admin_granted_character_name_on_non_admin_account_is_player()
    {
        var policy = ZoneAdminPolicy.FromGrants(["real-gm-account"]);
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: policy);
        BenchPlayer imposter = await kit.EnterAsync(account: "randomacct", name: "KuK");

        Assert.False(policy.IsAdminAccount(imposter.Session));
        Assert.Equal("forbidden", await imposter.BypassAsync(0, "admin_online"));
    }

    [Fact]
    public void Production_with_zone_load_test_env_throws()
    {
        SetEnv(FineageEnvironment.Variable, "production");
        SetEnv(LoadTestCombatSettings.EnvVar, "1");
        try
        {
            var ex = Assert.Throws<InvalidOperationException>(LoadTestCombatSettings.RefuseIfMisconfiguredForProduction);
            Assert.Contains(LoadTestCombatSettings.EnvVar, ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            SetEnv(LoadTestCombatSettings.EnvVar, null);
        }
    }

    [Fact]
    public void Production_with_login_load_test_prefix_throws()
    {
        SetEnv(FineageEnvironment.Variable, "production");
        SetEnv(LoginLoadTestSettings.PrefixVariable, "loadbot");
        try
        {
            var ex = Assert.Throws<InvalidOperationException>(LoginLoadTestSettings.RefuseIfMisconfiguredForProduction);
            Assert.Contains(LoginLoadTestSettings.PrefixVariable, ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            SetEnv(LoginLoadTestSettings.PrefixVariable, null);
        }
    }
}