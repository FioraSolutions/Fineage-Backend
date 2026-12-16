using Fineage.Game;
using Fineage.Zone;
using Fineage.Zone.Security;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>External review #1331: boot throw on bad allowlist, empty grants, duplicate accounts.</summary>
[Collection("Zone admin gate")]
public sealed class AdminExternalReviewTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "fineage-admin-ext-review-" + Guid.NewGuid().ToString("N"));

    public AdminExternalReviewTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));

    [Fact]
    public void Missing_allowlist_file_throws_when_admin_gate_enabled()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ZoneAdminPolicy.LoadFromEnvironment(FineageDeployment.Development, _dir, adminEnvText: "1"));
        Assert.Contains("missing", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(_dir, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_allowlist_file_is_ok_when_admin_gate_disabled()
    {
        ZoneAdminPolicy policy = ZoneAdminPolicy.LoadFromEnvironment(
            FineageDeployment.Development,
            _dir,
            adminEnvText: "0");
        Assert.False(policy.Enabled);
    }

    [Fact]
    public void Unreadable_allowlist_throws_when_admin_gate_enabled()
    {
        string path = Path.Combine(_dir, ZoneAdminPolicy.CharactersFileName);
        File.WriteAllText(path, "{ not json");
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ZoneAdminPolicy.LoadFromEnvironment(FineageDeployment.Development, _dir, adminEnvText: "1"));
        Assert.Contains("unreadable", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(path, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unreadable_allowlist_throws_when_admin_gate_disabled()
    {
        string path = Path.Combine(_dir, ZoneAdminPolicy.CharactersFileName);
        File.WriteAllText(path, "{ not json");
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ZoneAdminPolicy.LoadFromEnvironment(FineageDeployment.Development, _dir, adminEnvText: "0"));
        Assert.Contains("unreadable", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(path, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Empty_allowlist_throws_on_load_when_admin_enabled()
    {
        File.WriteAllText(Path.Combine(_dir, ZoneAdminPolicy.CharactersFileName), """{ "accounts": [] }""");
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ZoneAdminPolicy.LoadFromEnvironment(FineageDeployment.Development, _dir, adminEnvText: "1"));
        Assert.Contains("no explicit account grants", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Duplicate_account_in_accounts_list_is_rejected()
    {
        File.WriteAllText(
            Path.Combine(_dir, ZoneAdminPolicy.CharactersFileName),
            """{ "accounts": ["alice", "ALICE"] }""");
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ZoneAdminPolicy.LoadFromEnvironment(FineageDeployment.Development, _dir, adminEnvText: "1"));
        Assert.Contains("duplicate account grant", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Account_listed_in_accounts_and_roles_is_rejected()
    {
        File.WriteAllText(
            Path.Combine(_dir, ZoneAdminPolicy.CharactersFileName),
            """{ "accounts": ["alice"], "roles": { "ALICE": "gm" } }""");
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ZoneAdminPolicy.LoadFromEnvironment(FineageDeployment.Development, _dir, adminEnvText: "1"));
        Assert.Contains("duplicate account grant", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Repo_data_admin_characters_json_loads_with_admin_enabled()
    {
        string dataDir = Path.Combine(RepoRoot(), "data");
        ZoneAdminPolicy policy = ZoneAdminPolicy.LoadFromEnvironment(
            FineageDeployment.Development,
            dataDir,
            adminEnvText: "1");
        Assert.True(policy.IsAdminAccount("local-gm"));
        Assert.True(policy.IsAdminAccount("localplay"));
    }

    [Fact]
    public void Packaged_homeserver_admin_characters_json_loads_with_admin_enabled()
    {
        string dataDir = Path.Combine(RepoRoot(), "deploy", "homeserver");
        ZoneAdminPolicy policy = ZoneAdminPolicy.LoadFromEnvironment(
            FineageDeployment.Development,
            dataDir,
            adminEnvText: "1");
        Assert.True(policy.IsAdminAccount("localplay"));
    }
}