using Fineage.Accounts;
using Fineage.Login;
using Xunit;

namespace Fineage.Login.Tests;

[Collection("Zone handoff environment")]
public sealed class LoginCliHandoffTests
{
    [Fact]
    public async Task CliPlay_PrintsHandoff()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int code = await Cli.RunAsync(
            ["play", "alice", "secretsecret1", "Aria", "mystic"],
            output,
            error,
            MemoryAccountStore.InMemory());
        Assert.Equal(0, code);
        string text = output.ToString();
        Assert.Contains("HANDOFF", text);
        Assert.Contains("character=Aria", text);
        Assert.Contains("classId=10", text);
        Assert.Contains("zone=127.0.0.1:9777", text);
        Assert.Contains("ZONE_AUTH account=alice password=", text);
        Assert.DoesNotContain("password=fa1.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("error", error.ToString(), StringComparison.OrdinalIgnoreCase);
    }
}