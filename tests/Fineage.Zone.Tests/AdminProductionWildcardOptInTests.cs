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
}
