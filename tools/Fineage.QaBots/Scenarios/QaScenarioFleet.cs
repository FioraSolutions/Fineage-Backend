using Fineage.Accounts;
using Fineage.QaBots.Oracle;

namespace Fineage.QaBots.Scenarios;

public static class QaScenarioFleet
{
    public static void ValidateUniformStartingLevel(QaScenario scenario)
    {
        var levels = new HashSet<int> { scenario.ExpectedStartingLevel };
        foreach (var bot in scenario.Bots)
        {
            if (bot.ExpectedStartingLevel is int lvl)
                levels.Add(lvl);
        }

        if (levels.Count > 1)
        {
            throw new InvalidOperationException(
                $"scenario {scenario.Name}: FINEAGE_STARTING_LEVEL is server-wide; " +
                $"expectedStartingLevel must be uniform across bots (saw: {string.Join(", ", levels.Order())})");
        }
    }

    public static IReadOnlyList<QaBotProfile> MaterializeBots(QaScenario scenario)
    {
        if (scenario.Bots.Count > 0)
            return scenario.Bots.OrderBy(b => b.BotId).ToList();
        var list = new List<QaBotProfile>();
        for (int i = 0; i < scenario.BotCount; i++)
        {
            list.Add(new QaBotProfile
            {
                BotId = i,
                ClassId = scenario.ClassId,
                Race = scenario.Race
            });
        }

        return list;
    }

    public static QaBotProfile ResolveBot(QaScenario scenario, int botId)
    {
        foreach (var bot in scenario.Bots)
        {
            if (bot.BotId == botId)
                return bot;
        }

        if (botId == 0)
        {
            return new QaBotProfile
            {
                BotId = 0,
                ClassId = scenario.ClassId,
                Race = scenario.Race
            };
        }

        if (scenario.Bots.Count == 0 && botId < scenario.BotCount)
        {
            var starters = AcisClassSkillOracle.StarterClasses;
            if (botId < starters.Length)
            {
                var (classId, race, _) = starters[botId];
                return new QaBotProfile { BotId = botId, ClassId = classId, Race = race };
            }

            return new QaBotProfile
            {
                BotId = botId,
                ClassId = scenario.ClassId,
                Race = scenario.Race
            };
        }

        throw new InvalidOperationException($"scenario {scenario.Name}: no profile for bot {botId}");
    }

    public static (int x, int y, int z) HuntingSpawn(QaScenario scenario, int botId)
    {
        var profile = ResolveBot(scenario, botId);
        if (profile.SpawnX is int px && profile.SpawnY is int py && profile.SpawnZ is int pz)
            return (px, py, pz);

        int lane = botId % 3;
        int row = botId / 3;
        return (
            scenario.SpawnX + lane * scenario.HuntingLaneSpacingX,
            scenario.SpawnY + row * scenario.HuntingLaneSpacingY,
            scenario.SpawnZ);
    }
}