using Fineage.LoadTest;
using Fineage.QaBots.Sdk;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Fineage.QaBots.Scenarios;

public static class QaScenarioLoader
{
    static readonly IDeserializer Yaml = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    public static QaScenario Load(string path, bool allowRemoteEndpoints = false) =>
        Load(path, allowRemoteEndpoints, requireLoadTestPassword: true);

    public static QaScenario LoadForPanel(string path, bool allowRemoteEndpoints = false) =>
        Load(path, allowRemoteEndpoints, requireLoadTestPassword: false);

    static QaScenario Load(string path, bool allowRemoteEndpoints, bool requireLoadTestPassword)
    {
        var scenario = Yaml.Deserialize<QaScenario>(File.ReadAllText(path))
            ?? throw new InvalidOperationException($"empty scenario: {path}");
        if (string.IsNullOrWhiteSpace(scenario.Name))
            scenario.Name = Path.GetFileNameWithoutExtension(path);
        Validate(scenario, allowRemoteEndpoints, requireLoadTestPassword);
        return scenario;
    }

    public static void Validate(QaScenario scenario, bool allowRemoteEndpoints = false) =>
        Validate(scenario, allowRemoteEndpoints, requireLoadTestPassword: true);

    public static void Validate(QaScenario scenario, bool allowRemoteEndpoints, bool requireLoadTestPassword)
    {
        if (!allowRemoteEndpoints)
            QaLoopbackGuard.RefuseNonLoopback(scenario.LoginHost, $"scenario {scenario.Name}");

        if (scenario.Steps.Count == 0)
        {
            throw new InvalidOperationException(
                $"scenario {scenario.Name}: steps must list at least one behavior step (empty steps is invalid).");
        }

        if (scenario.Waypoints.Count == 0)
        {
            throw new InvalidOperationException(
                $"scenario {scenario.Name}: waypoints must not be empty (fixed path required).");
        }

        foreach (var step in scenario.Steps)
        {
            if (string.IsNullOrWhiteSpace(step.Id) || string.IsNullOrWhiteSpace(step.Behavior))
            {
                throw new InvalidOperationException(
                    $"scenario {scenario.Name}: each step requires id and behavior.");
            }
        }

        if (scenario.Soak && scenario.EffectiveSoakDurationSeconds() < 60)
        {
            throw new InvalidOperationException(
                $"scenario {scenario.Name}: soak duration must be >= 60s (set soakDurationSeconds or FINEAGE_QA_SOAK_SECONDS).");
        }

        if (scenario.BotCount < 1)
            throw new InvalidOperationException($"scenario {scenario.Name}: botCount must be >= 1.");

        if (scenario.Bots.Count > scenario.BotCount)
        {
            throw new InvalidOperationException(
                $"scenario {scenario.Name}: bots[] has {scenario.Bots.Count} entries but botCount={scenario.BotCount}");
        }

        QaScenarioFleet.ValidateUniformStartingLevel(scenario);

        if (requireLoadTestPassword)
            scenario.Password = LoadTestEnvironment.RequirePassword();
        else
            scenario.Password = "";
    }
}