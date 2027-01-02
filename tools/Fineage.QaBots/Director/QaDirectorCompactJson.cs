using System.Text.Json;
using Fineage.QaBots.Perception;

namespace Fineage.QaBots.Director;

public static class QaDirectorCompactJson
{
    public const int MaxCompactChars = 4800;
    static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Build(BotPerceptionSnapshot perception, QaDirectorTrigger trigger, string triggerDetail)
    {
        var dto = new
        {
            trigger = trigger.ToString(),
            triggerDetail,
            perception.Id,
            perception.Why,
            self = perception.Self,
            place = perception.Place,
            npcs = perception.Npcs.Take(4),
            mobs = perception.Mobs.Take(4),
            perception.Loot,
            quests = perception.Quests.Take(4),
            grounds = perception.Grounds.Take(4),
            places = perception.Places.Take(4),
            perception.Plan,
            perception.Last10Min,
            events = perception.Failures.TakeLast(3),
        };

        string json = JsonSerializer.Serialize(dto, Options);
        if (json.Length <= MaxCompactChars)
            return json;

        return TruncateToFit(json, MaxCompactChars);
    }

    static string TruncateToFit(string json, int maxChars)
    {
        if (json.Length <= maxChars)
            return json;

        const string suffix = "\"}";
        int keep = maxChars - suffix.Length;
        if (keep < 32)
            keep = Math.Max(0, maxChars - 1);

        return json[..keep] + suffix;
    }

    public static int EstimateTokens(string compactJson) =>
        Math.Max(1, compactJson.Length / 4);
}