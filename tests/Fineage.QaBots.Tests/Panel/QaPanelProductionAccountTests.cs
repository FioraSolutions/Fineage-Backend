using Fineage.QaBots.Panel;
using Fineage.QaBots.Scenarios;
using Xunit;

namespace Fineage.QaBots.Tests.Panel;

public sealed class QaPanelProductionAccountTests
{
    [Fact]
    public void Production_mode_refuses_loadtest_env_on_panel_host()
    {
        string? prefix = Environment.GetEnvironmentVariable("FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX");
        try
        {
            Environment.SetEnvironmentVariable("FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX", "forbidden");
            var ex = Assert.Throws<InvalidOperationException>(() => QaPanelStartup.RefusePanelLoadTestEnvironment());
            Assert.Contains("FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX", prefix);
        }
    }

    [Fact]
    public void Production_mode_requires_bot_count_within_bounds()
    {
        string? prefix = Environment.GetEnvironmentVariable("FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX");
        string? password = Environment.GetEnvironmentVariable("FINEAGE_LOGIN_LOADTEST_PASSWORD");
        try
        {
            Environment.SetEnvironmentVariable("FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX", null);
            Environment.SetEnvironmentVariable("FINEAGE_LOGIN_LOADTEST_PASSWORD", null);
            var scenario = new QaScenario
            {
                Name = "test",
                BotCount = 2,
                PlaceBotsAtScenarioSpawn = false,
                RequireLoadtestSpawnRelocate = false,
                Steps = [new QaScenarioStep { Id = "a", Behavior = "autonomous_progression" }],
                Waypoints = [new QaWaypoint { X = 1, Y = 2, Z = 3 }]
            };
            var creds = new List<QaPanelBotCredential>
            {
                new(0, "qa1", "secretsecret12", null),
                new(1, "qa2", "secretsecret12", null)
            };
            var ex = Assert.Throws<InvalidOperationException>(() =>
                QaPanelStartup.Validate(QaPanelAccountMode.Production, scenario, creds, botCount: 2));
            Assert.Contains("requires 3..5 bots", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX", prefix);
            Environment.SetEnvironmentVariable("FINEAGE_LOGIN_LOADTEST_PASSWORD", password);
        }
    }

    [Fact]
    public void Secrets_file_parses_bot_credentials_without_api_key()
    {
        if (OperatingSystem.IsWindows())
            return;

        string dir = Path.Combine(Path.GetTempPath(), "qa-panel-creds-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "secrets.json");
        File.WriteAllText(
            path,
            """
            {
              "bots": [
                { "account": "qa_alpha", "password": "secretsecret12", "characterName": "QaAlpha" }
              ]
            }
            """);

        var store = new QaPanelSecretsStore(path);
        IReadOnlyList<QaPanelBotCredential> bots = store.ReadBotCredentials();
        Assert.Single(bots);
        Assert.Equal("qa_alpha", bots[0].Account);
        Assert.Equal("QaAlpha", bots[0].CharacterName);
        QaPanelSecretsSnapshot snap = store.Read();
        Assert.False(snap.ApiKeyConfigured);
        Assert.Single(snap.Bots);
        Assert.DoesNotContain("secret", snap.Bots[0].AccountHint, StringComparison.OrdinalIgnoreCase);
    }
}