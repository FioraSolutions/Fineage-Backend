using System.Text.Json;
using Fineage.QaBots.Perception;

namespace Fineage.QaBots.Director;

public static class QaDirectorCompactJson
{
    public const int MaxCompactChars = 4800;
    static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Build(BotPerceptionSnapshot perception, QaDirectorTrigger trigger, string triggerDetail)
    {
        for (int npcTake = 4; npcTake >= 0; npcTake--)
        {
            for (int mobTake = 4; mobTake >= 0; mobTake--)
            {
                for (int questTake = 4; questTake >= 0; questTake--)
                {
                    for (int groundTake = 4; groundTake >= 0; groundTake--)
                    {
                        for (int placeTake = 4; placeTake >= 0; placeTake--)
                        {
                            for (int eventTake = 3; eventTake >= 0; eventTake--)
                            {
                                string json = Serialize(
                                    perception,
                                    trigger,
                                    triggerDetail,
                                    npcTake,
                                    mobTake,
                                    questTake,
                                    groundTake,
                                    placeTake,
                                    eventTake);
                                if (json.Length <= MaxCompactChars)
                                    return json;
                            }
                        }
                    }
                }
            }
        }

        return Serialize(perception, trigger, triggerDetail, 0, 0, 0, 0, 0, 0);
    }

    static string Serialize(
        BotPerceptionSnapshot perception,
        QaDirectorTrigger trigger,
        string triggerDetail,
        int npcTake,
        int mobTake,
        int questTake,
        int groundTake,
        int placeTake,
        int eventTake)
    {
        var dto = new
        {
            trigger = trigger.ToString(),
            triggerDetail,
            perception.Id,
            perception.Why,
            self = perception.Self,
            place = perception.Place,
            npcs = perception.Npcs.Take(npcTake),
            mobs = perception.Mobs.Take(mobTake),
            perception.Loot,
            quests = perception.Quests.Take(questTake),
            grounds = perception.Grounds.Take(groundTake),
            places = perception.Places.Take(placeTake),
            perception.Plan,
            perception.Last10Min,
            events = perception.Failures.TakeLast(eventTake),
        };

        return JsonSerializer.Serialize(dto, Options);
    }

    public static int EstimateTokens(string compactJson) =>
        Math.Max(1, compactJson.Length / 4);
}