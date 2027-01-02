using Fineage.QaBots.Director;
using Xunit;

namespace Fineage.QaBots.Tests.Director;

public sealed class QaDirectorAssistantJsonTests
{
    [Fact]
    public void Strips_markdown_fences_and_parses_kind()
    {
        string raw = """
            ```json
            {"kind":"HuntGround","huntingGroundId":"elven_starting","reason":"test"}
            ```
            """;
        string normalized = QaDirectorAssistantJson.Normalize(raw);
        Assert.True(QaDirectorAssistantJson.TryExtractKind(normalized, out string? kind));
        Assert.Equal("HuntGround", kind);
    }

    [Fact]
    public void Goal_validator_accepts_fenced_json()
    {
        var perception = new Fineage.QaBots.Perception.BotPerceptionSnapshot
        {
            Id = "t",
            Why = "t",
            Self = new Fineage.QaBots.Perception.PerceptionSelf(6, 0, 100, 100, "stand", "none", 0, 10, 10, 50),
            Place = new Fineage.QaBots.Perception.PerceptionPlace("Elven Village", "area", "outdoor", null),
            Npcs = [],
            Mobs = [],
            Loot = new Fineage.QaBots.Perception.PerceptionLoot(0, -1),
            Quests = [],
            Grounds = [new Fineage.QaBots.Perception.PerceptionGround("elven_starting", 6, 100, 0)],
            Places = ["Elven Village"],
            Plan = "hunt",
            Last10Min = new Fineage.QaBots.Perception.PerceptionLast10Min(0, 0, 0, 0),
            Failures = [],
        };

        string fenced = """```{"kind":"HuntGround","huntingGroundId":"elven_starting"}```""";
        var ctx = QaDirectorGoalValidator.BuildContext(
            perception,
            new Fineage.QaBots.Brain.QaAutonomousBrainConfig(),
            QaDirectorTestFixtures.TiSnap(6));
        bool ok = QaDirectorGoalValidator.TryParseAndValidate(fenced, ctx, perception, out _, out _);
        Assert.True(ok);
    }
}