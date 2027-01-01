using Fineage.LoadTest.Models;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Soak;

namespace Fineage.QaBots.Panel;

public static class QaPanelFleetBootstrap
{
    public static LoadScenario BuildLoadScenario(
        QaScenario scenario,
        string runId,
        QaPanelAccountMode accountMode,
        IReadOnlyList<QaPanelBotCredential> credentials)
    {
        (LoadScenario load, _) = QaFleetBootstrap.BuildLoadScenario(scenario, runId);
        load.TeleportToSpawnOnEnter = false;
        load.RegisterIfMissing = accountMode == QaPanelAccountMode.LoadTest;
        load.NetClientName = accountMode == QaPanelAccountMode.LoadTest ? "loadtest" : "fineage-qabot";

        if (accountMode == QaPanelAccountMode.LoadTest)
            load.Password = scenario.Password;

        for (int i = 0; i < scenario.BotCount; i++)
        {
            var bot = QaScenarioFleet.ResolveBot(scenario, i);
            var (sx, sy, sz) = QaScenarioFleet.HuntingSpawn(scenario, i);
            if (!load.BotProfiles.TryGetValue(i, out QaBotSpawnProfile? profile))
            {
                profile = new QaBotSpawnProfile();
                load.BotProfiles[i] = profile;
            }

            profile.ClassId = bot.ClassId;
            profile.Race = bot.Race;
            profile.SpawnX = sx;
            profile.SpawnY = sy;
            profile.SpawnZ = sz;
        }

        if (accountMode == QaPanelAccountMode.Production)
        {
            foreach (QaPanelBotCredential cred in credentials)
            {
                if (!load.BotProfiles.TryGetValue(cred.BotId, out QaBotSpawnProfile? profile))
                    throw new InvalidOperationException($"missing bot profile for credential index {cred.BotId}");

                profile.Account = cred.Account;
                profile.Password = cred.Password;
                if (!string.IsNullOrWhiteSpace(cred.CharacterName))
                    profile.CharacterName = cred.CharacterName;
            }
        }

        return load;
    }
}