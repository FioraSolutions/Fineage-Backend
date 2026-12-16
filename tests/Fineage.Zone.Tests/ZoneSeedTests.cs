using Fineage.Accounts;
using Fineage.Zone;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class ZoneSeedTests
{
    [Fact]
    public async Task Login_handoff_enters_talking_island_and_moves_onto_a_gremlin()
    {
        string? prior = Environment.GetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable, HandoffTestSecrets.Primary);
            await ZoneAcceptance.RunAsync();
        }
        finally
        {
            Environment.SetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable, prior);
        }
    }
}