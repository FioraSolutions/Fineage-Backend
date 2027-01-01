using Fineage.LoadTest;
using Fineage.QaBots.Scenarios;

namespace Fineage.QaBots.Panel;

public static class QaPanelStartup
{
    public const string AccountModeVariable = "FINEAGE_QA_PANEL_ACCOUNT_MODE";
    public const string MinBotsVariable = "FINEAGE_QA_PANEL_MIN_BOTS";
    public const string MaxBotsVariable = "FINEAGE_QA_PANEL_MAX_BOTS";

    public static QaPanelAccountMode ResolveAccountMode(QaPanelSecretsStore secrets)
    {
        string? raw = Environment.GetEnvironmentVariable(AccountModeVariable);
        if (!string.IsNullOrWhiteSpace(raw))
        {
            return raw.Trim().ToLowerInvariant() switch
            {
                "loadtest" or "load-test" or "dev" => QaPanelAccountMode.LoadTest,
                "production" or "prod" or "retail" => QaPanelAccountMode.Production,
                _ => throw new InvalidOperationException(
                    $"unknown {AccountModeVariable}='{raw}'; use loadtest or production.")
            };
        }

        return secrets.HasBotCredentials() ? QaPanelAccountMode.Production : QaPanelAccountMode.LoadTest;
    }

    public static void Validate(
        QaPanelAccountMode accountMode,
        QaScenario scenario,
        IReadOnlyList<QaPanelBotCredential> credentials,
        int botCount)
    {
        if (accountMode == QaPanelAccountMode.Production)
        {
            RefusePanelLoadTestEnvironment();
            int min = ReadBotBound(MinBotsVariable, defaultValue: 3);
            int max = ReadBotBound(MaxBotsVariable, defaultValue: 5);
            if (botCount < min || botCount > max)
            {
                throw new InvalidOperationException(
                    $"production QA panel requires {min}..{max} bots (configured {botCount}); " +
                    $"adjust bot count or {MinBotsVariable}/{MaxBotsVariable}.");
            }

            if (credentials.Count < botCount)
            {
                throw new InvalidOperationException(
                    $"production QA panel needs {botCount} bot credential(s) in the secrets file; found {credentials.Count}.");
            }
        }
        else
        {
            _ = LoadTestEnvironment.RequirePassword();
        }

        QaServerValidationResult env = QaServerValidator.ValidateEnvironment(scenario);
        if (!env.Ok)
            throw new InvalidOperationException($"{env.FailureCode}: {env.Detail}");

        if (accountMode == QaPanelAccountMode.Production
            && (scenario.RequireLoadtestSpawnRelocate || scenario.PlaceBotsAtScenarioSpawn))
        {
            throw new InvalidOperationException(
                "production QA panel scenario must not require load-test spawn teleports " +
                "(set placeBotsAtScenarioSpawn: false and requireLoadtestSpawnRelocate: false).");
        }
    }

    public static void RefusePanelLoadTestEnvironment()
    {
        static bool EnvSet(string name) => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name));
        static bool Enabled(string name) =>
            string.Equals(Environment.GetEnvironmentVariable(name), "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Environment.GetEnvironmentVariable(name), "true", StringComparison.OrdinalIgnoreCase);

        string[] forbidden =
        [
            "FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX",
            "FINEAGE_LOGIN_LOADTEST_PASSWORD",
        ];
        foreach (string name in forbidden)
        {
            if (EnvSet(name))
            {
                throw new InvalidOperationException(
                    $"{name} must not be set for production QA panel account mode.");
            }
        }

        if (Enabled("FINEAGE_ZONE_LOADTEST_COMBAT") || Enabled("FINEAGE_ZONE_LOADTEST_TELEPORT"))
        {
            throw new InvalidOperationException(
                "FINEAGE_ZONE_LOADTEST_* must not be set on the QA panel host in production account mode.");
        }
    }

    static int ReadBotBound(string variable, int defaultValue)
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable(variable), out int value) || value <= 0)
            return defaultValue;
        return value;
    }
}