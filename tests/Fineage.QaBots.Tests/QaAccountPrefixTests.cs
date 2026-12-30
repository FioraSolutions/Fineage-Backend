using Fineage.Accounts;
using Fineage.LoadTest.Bot;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class QaAccountPrefixTests
{
    [Theory]
    [InlineData("qabot", "ci-1735556445", true)]
    [InlineData("qabot", "00000000-0000-0000-0000-000000000001", true)]
    [InlineData("qabot", "local", false)]
    public void Prefix_yields_login_valid_accounts(string scenarioPrefix, string runId, bool appendRunId)
    {
        string prefix = QaAccountPrefix.ForRun(scenarioPrefix, runId, appendRunId);
        string account = BotIdentity.AccountName(prefix, botId: 0);
        Assert.True(NameRules.IsAccountName(account), account);
        Assert.InRange(account.Length, 3, QaAccountPrefix.MaxAccountLength);
    }

    [Fact]
    public void Different_run_ids_produce_different_prefixes_when_appended()
    {
        string a = QaAccountPrefix.ForRun("qabot", "ci-111", appendRunId: true);
        string b = QaAccountPrefix.ForRun("qabot", "ci-222", appendRunId: true);
        Assert.NotEqual(a, b);
    }
}