using Fineage.QaBots.Director;
using Fineage.QaBots.Perception;
using Xunit;

namespace Fineage.QaBots.Tests.Director;

public sealed class QaDirectorCompactJsonTests
{
    [Fact]
    public void Compact_json_stays_within_size_bound_and_caps_events()
    {
        var failures = Enumerable.Range(0, 10)
            .Select(i => new PerceptionFailure($"c{i}", $"s{i}", null))
            .ToList();
        var perception = new BotPerceptionSnapshot
        {
            Id = "run-b0",
            Why = "motor_slice",
            Self = new PerceptionSelf(5, 0, 90, 80, "stand", "item_120", 500, 40, 40, 30),
            Place = new PerceptionPlace("Talking Island", "Gremlins", "outdoor", null),
            Npcs = Enumerable.Range(0, 8).Select(i => new PerceptionNpc($"n{i}", 30000 + i, "folk", i * 10)).ToList(),
            Mobs = Enumerable.Range(0, 8).Select(i => new PerceptionMobGroup(20001, "mob", 3, 2, i * 20)).ToList(),
            Loot = new PerceptionLoot(1, 50),
            Quests = Enumerable.Range(0, 6).Select(i => new PerceptionQuest(100 + i, 0, "0:0")).ToList(),
            Grounds = Enumerable.Range(0, 8).Select(i => new PerceptionGround($"g{i}", 3, i * 100, 0)).ToList(),
            Places = ["Talking Island", "Gremlins"],
            Plan = "Hunt",
            Last10Min = new PerceptionLast10Min(3, 0, 5, 100),
            Failures = failures,
        };

        string json = QaDirectorCompactJson.Build(perception, QaDirectorTrigger.PeriodicFallback, "periodic_5m");
        Assert.True(json.Length <= QaDirectorCompactJson.MaxCompactChars);
        int tokens = QaDirectorCompactJson.EstimateTokens(json);
        Assert.InRange(tokens, 150, 1200);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(3, doc.RootElement.GetProperty("events").GetArrayLength());
        Assert.True(doc.RootElement.TryGetProperty("npcs", out _));
    }
}