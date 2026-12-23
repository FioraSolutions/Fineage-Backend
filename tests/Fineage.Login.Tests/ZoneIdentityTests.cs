using Fineage.Accounts;
using Fineage.Game;
using Xunit;

namespace Fineage.Login.Tests;

[Collection(nameof(ZoneIdentityEnvCollection))]
public sealed class ZoneIdentityTests
{
    [Fact]
    public void Resolve_requires_explicit_zone_id()
    {
        string? savedZone = Environment.GetEnvironmentVariable(ZoneIdentity.Variable);
        string? savedEnv = Environment.GetEnvironmentVariable(FineageEnvironment.Variable);
        try
        {
            Environment.SetEnvironmentVariable(ZoneIdentity.Variable, null);
            Environment.SetEnvironmentVariable(FineageEnvironment.Variable, "development");
            var ex = Assert.Throws<InvalidOperationException>(ZoneIdentity.Resolve);
            Assert.Contains(ZoneIdentity.Variable, ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ZoneIdentity.Variable, savedZone ?? "zone-test");
            Environment.SetEnvironmentVariable(FineageEnvironment.Variable, savedEnv ?? "development");
        }
    }
}