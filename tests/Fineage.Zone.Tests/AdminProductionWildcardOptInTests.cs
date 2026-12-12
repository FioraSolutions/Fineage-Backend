using Fineage.Zone;
using Fineage.Zone.Security;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Red-proof for "homeserver accepts admin commands from every character". The shipped allowlist is
/// <c>{"names":["*"]}</c>, but a production Zone rejects <c>*</c>, so on the live host nobody is admin.
/// The fix adds an explicit per-file opt-in (<c>allowWildcardInProduction</c>) that only the homeserver
/// deploy artifact sets. Without the fix the unknown property is ignored and <c>*</c> is rejected, so
/// the first test fails; the fail-closed cases must keep passing before and after.
/// </summary>
public sealed class AdminProductionWildcardOptInTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "fineage-admin-prod-wildcard-" + Guid.NewGuid().ToString("N"));

    public AdminProductionWildcardOptInTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    ZoneAdminPolicy Load(string json, DeploymentEnvironment env = DeploymentEnvironment.Production)
    {
        File.WriteAllText(Path.Combine(_dir, ZoneAdminPolicy.CharactersFileName), json);
        return ZoneAdminPolicy.LoadFromEnvironment(adminEnvText: "1", environment: env, dataDir: _dir);
    }

    [Fact]
    public void Production_accepts_the_wildcard_only_with_the_explicit_file_opt_in()
    {
        ZoneAdminPolicy gate = Load("""{ "names": ["*"], "allowWildcardInProduction": true }""");

        Assert.True(gate.IsAdminCharacter("AnyCharacterName"));
        Assert.True(gate.IsGmCharacter("AnotherCharacter"));
        Assert.Contains("wildcard=True", gate.DescribePolicy());
    }

    [Fact]
    public void Production_still_rejects_the_wildcard_without_the_opt_in()
    {
        ZoneAdminPolicy gate = Load("""{ "names": ["*"] }""");

        Assert.False(gate.IsAdminCharacter("AnyCharacterName"));
    }

    [Fact]
    public void Production_still_rejects_the_wildcard_when_the_opt_in_is_false()
    {
        ZoneAdminPolicy gate = Load("""{ "names": ["*"], "allowWildcardInProduction": false }""");

        Assert.False(gate.IsAdminCharacter("AnyCharacterName"));
    }

    [Fact]
    public void Production_opt_in_with_a_non_boolean_value_fails_closed()
    {
        ZoneAdminPolicy gate = Load("""{ "names": ["*"], "allowWildcardInProduction": "yes" }""");

        Assert.False(gate.IsAdminCharacter("AnyCharacterName"));
    }

    [Fact]
    public void Production_opt_in_in_the_roles_form_grants_the_wildcard_role()
    {
        ZoneAdminPolicy gate = Load("""{ "roles": { "*": "gm" }, "allowWildcardInProduction": true }""");

        Assert.True(gate.IsGmCharacter("AnyCharacterName"));
        Assert.False(gate.IsAdminCharacter("AnyCharacterName"));
        Assert.Equal(AdminRole.Gm, gate.EveryCharacterRole);
    }

    [Fact]
    public void Shipped_repo_allowlist_has_no_production_opt_in_and_the_homeserver_deploy_allowlist_has_it()
    {
        string root = RepoRoot();
        string shipped = File.ReadAllText(Path.Combine(root, "data", ZoneAdminPolicy.CharactersFileName));
        string homeserver = File.ReadAllText(Path.Combine(root, "deploy", "homeserver", ZoneAdminPolicy.CharactersFileName));

        File.WriteAllText(Path.Combine(_dir, ZoneAdminPolicy.CharactersFileName), shipped);
        ZoneAdminPolicy repo = ZoneAdminPolicy.LoadFromEnvironment(adminEnvText: "1", environment: DeploymentEnvironment.Production, dataDir: _dir);
        Assert.False(repo.GrantsEveryCharacter);

        File.WriteAllText(Path.Combine(_dir, ZoneAdminPolicy.CharactersFileName), homeserver);
        ZoneAdminPolicy live = ZoneAdminPolicy.LoadFromEnvironment(adminEnvText: "1", environment: DeploymentEnvironment.Production, dataDir: _dir);
        Assert.True(live.GrantsEveryCharacter);
        Assert.Equal(AdminRole.Admin, live.EveryCharacterRole);
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Fineage.Backend.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException($"Fineage.Backend.slnx not found above {AppContext.BaseDirectory}");
    }
}
