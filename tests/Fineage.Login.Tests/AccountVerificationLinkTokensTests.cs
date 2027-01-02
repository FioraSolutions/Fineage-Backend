using Fineage.Login.Verification;
using Xunit;

namespace Fineage.Login.Tests;

public sealed class AccountVerificationLinkTokensTests
{
    [Fact]
    public void Token_is_single_use()
    {
        var tokens = new AccountVerificationLinkTokens(TimeProvider.System, "pepper-string-16chars!");
        string token = tokens.Issue("acct", TimeSpan.FromMinutes(10));
        Assert.True(tokens.TryConsume(token, out string account, out var failure));
        Assert.Equal("acct", account);
        Assert.Equal(AccountVerificationLinkTokens.LinkTokenFailure.None, failure);
        Assert.False(tokens.TryConsume(token, out _, out failure));
        Assert.Equal(AccountVerificationLinkTokens.LinkTokenFailure.Reused, failure);
    }
}