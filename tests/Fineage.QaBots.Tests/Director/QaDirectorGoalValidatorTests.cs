using Fineage.QaBots.Brain;
using Fineage.QaBots.Director;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests.Director;

public sealed class QaDirectorGoalValidatorTests
{
    static QaAutonomousBrainConfig Config() => new() { ShotItemId = 1835, BuyListId = 1, BuyItemId = 1835 };

    static BotPerceptionSnapshot Perception(string region, params string[] grounds) =>
        new()
        {
            Id = "t",
            Why = "t",
            Self = new PerceptionSelf(1, 0, 100, 100, "stand", "none", 0, 10, 10, 10),
            Place = new PerceptionPlace(region, "area", "outdoor", null),
            Npcs = [new PerceptionNpc("npc:1", 30001, "merchant", 200)],
            Mobs = [],
            Loot = new PerceptionLoot(0, -1),
            Quests = [],
            Grounds = grounds.Select(g => new PerceptionGround(g, 1, 100, 0)).ToList(),
            Places = [region],
            Plan = "hunt",
            Last10Min = new PerceptionLast10Min(0, 0, 0, 0),
            Failures = [],
        };

    [Fact]
    public void Rejects_hunt_ground_not_in_snap_grounds()
    {
        var perception = Perception("Talking Island", "ti_gremlins");
        var ctx = QaDirectorGoalValidator.BuildContext(perception, Config(), QaDirectorTestFixtures.TiSnap());
        bool ok = QaDirectorGoalValidator.TryParseAndValidate(
            """{"kind":"HuntGround","huntingGroundId":"elven_starting"}""",
            ctx,
            perception,
            out _,
            out string? error);
        Assert.False(ok);
        Assert.Contains("reachable", error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Rejects_quest_and_idle_kinds()
    {
        var perception = Perception("Talking Island", "ti_gremlins");
        var ctx = QaDirectorGoalValidator.BuildContext(perception, Config(), QaDirectorTestFixtures.TiSnap());
        Assert.False(QaDirectorGoalValidator.TryParseAndValidate(
            """{"kind":"Quest","questId":174}""",
            ctx,
            perception,
            out _,
            out _));
        Assert.False(QaDirectorGoalValidator.TryParseAndValidate(
            """{"kind":"Idle"}""",
            ctx,
            perception,
            out _,
            out _));
    }

    [Fact]
    public void Accepts_reachable_ti_ground()
    {
        var perception = Perception("Talking Island", "ti_gremlins");
        var ctx = QaDirectorGoalValidator.BuildContext(perception, Config(), QaDirectorTestFixtures.TiSnap());
        bool ok = QaDirectorGoalValidator.TryParseAndValidate(
            """{"kind":"HuntGround","huntingGroundId":"ti_gremlins"}""",
            ctx,
            perception,
            out var goal,
            out _);
        Assert.True(ok);
        Assert.Equal("ti_gremlins", goal!.HuntingGroundId);
    }
}