using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.LoadTest.Travel;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Soak;

internal static class QaFleetBootstrap
{
    public static (LoadScenario Scenario, BotPeerDirectory Peers) BuildLoadScenario(QaScenario scenario, string runId)
    {
        string prefix = QaAccountPrefix.ForRun(
            scenario.AccountPrefix,
            runId,
            scenario.AppendRunIdToAccountPrefix);

        var loadScenario = new LoadScenario
        {
            Name = scenario.Name,
            BotCount = scenario.BotCount,
            RampUpSeconds = scenario.RampUpSeconds,
            DurationSeconds = scenario.DurationSeconds,
            SpawnX = scenario.SpawnX,
            SpawnY = scenario.SpawnY,
            SpawnZ = scenario.SpawnZ,
            ClassId = scenario.ClassId,
            Race = scenario.Race,
            AccountPrefix = prefix,
            Password = scenario.Password,
            LoginHost = scenario.LoginHost,
            LoginPort = scenario.LoginPort,
            ZonePort = scenario.ZonePort,
            // QA bots use scripted behaviors, not load-test gatekeeper travel (DefaultGatekeeperTravelShare=0.2).
            GatekeeperTravelShare = 0,
            ActionWeights = new Dictionary<string, double> { ["sit"] = 1 },
            TeleportToSpawnOnEnter = scenario.PlaceBotsAtScenarioSpawn || scenario.RequireLoadtestSpawnRelocate,
        };

        for (int i = 0; i < scenario.BotCount; i++)
        {
            var profile = QaScenarioFleet.ResolveBot(scenario, i);
            var (sx, sy, sz) = QaScenarioFleet.HuntingSpawn(scenario, i);
            loadScenario.BotProfiles[i] = new QaBotSpawnProfile
            {
                ClassId = profile.ClassId,
                Race = profile.Race,
                SpawnX = sx,
                SpawnY = sy,
                SpawnZ = sz
            };
        }

        return (loadScenario, new BotPeerDirectory());
    }

    public static GatekeeperDirectory? ResolveGatekeepers(LoadScenario scenario) =>
        scenario.ResolvedGatekeeperTravelShare > 0
            ? GatekeeperDirectory.Load(GatekeeperDirectory.ResolveDataDir(scenario.DataDir))
            : null;
}