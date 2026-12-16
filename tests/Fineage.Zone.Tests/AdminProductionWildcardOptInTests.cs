using Fineage.Game;
using Fineage.Zone;
using Fineage.Zone.Security;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>#1307: wildcard and legacy opt-in are rejected at load time in every environment.</summary>
public sealed class AdminProductionWildcardOptInTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "fineage-admin-prod-wildcard-" + Guid.NewGuid().ToString("N"));

    public AdminProductionWildcardOptInTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    void LoadExpectReject(string json, FineageDeployment env = FineageDeployment.Production)
    {
        File.WriteAllText(Path.Combine(_dir, ZoneAdminPolicy.CharactersFileName), json);
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ZoneAdminPolicy.LoadFromEnvironment(adminEnvText: "1", environment: env, dataDir: _dir));
        Assert.Contains("allowlist rejected", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Production_rejects_wildcard_accounts_list() =>
        LoadExpectReject("""{ "accounts": ["*"] }""");

    [Fact]
    public void Development_rejects_wildcard_accounts_list() =>
        LoadExpectReject("""{ "accounts": ["*"] }""", FineageDeployment.Development);

    [Fact]
    public void Production_rejects_legacy_opt_in_property()
    {
        File.WriteAllText(Path.Combine(_dir, ZoneAdminPolicy.CharactersFileName),
            """{ "accounts": ["*"], "allowWildcardInProduction": true }""");
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ZoneAdminPolicy.LoadFromEnvironment(adminEnvText: "1", environment: FineageDeployment.Production, dataDir: _dir));
        Assert.Contains("allowWildcardInProduction", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Production_rejects_wildcard_in_roles_map() =>
        LoadExpectReject("""{ "roles": { "*": "gm" } }""");

    [Fact]
    public void Shipped_repo_allowlist_has_no_wildcard()
    {
        string root = RepoRoot();
        string shipped = File.ReadAllText(Path.Combine(root, "data", ZoneAdminPolicy.CharactersFileName));
        Assert.DoesNotContain("\"*\"", shipped, StringComparison.Ordinal);
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Fineage.Backend.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException($"Fineage.Backend.slnx not found above {AppContext.BaseDirectory}");
    }
}