using Fineage.Game.Admin;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AdminHttpBearerAuthTests
{
    [Fact]
    public void Missing_or_invalid_bearer_fails()
    {
        const string token = "abcdefghijklmnop";
        Assert.False(AdminHttpBearerAuth.TryValidate(null, token, out _));
        Assert.False(AdminHttpBearerAuth.TryValidate("Basic x", token, out _));
        Assert.False(AdminHttpBearerAuth.TryValidate("Bearer wrong-token-value", token, out _));
    }

    [Fact]
    public void Valid_bearer_passes()
    {
        const string token = "abcdefghijklmnop";
        Assert.True(AdminHttpBearerAuth.TryValidate($"Bearer {token}", token, out _));
    }
}