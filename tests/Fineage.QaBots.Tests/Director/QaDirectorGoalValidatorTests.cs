using Fineage.QaBots.Director;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests.Director;

public sealed class QaDirectorGoalValidatorTests
{
    static QaDirectorValidationContext Ctx(params int[] quests) =>
        new()
        {
            KnownGatekeeperNpcIds = new HashSet<int> { 30006 },
            QuestIdsFromSnapshot = quests.ToHashSet(),
        };

    static QaWorldSnapshot TiSnap() =>
        new(
            1,
            -71338,
            258271,
            -3104,
            80,
            100,
            40,
            50,
            1,
            0,
            0,
            0,
            false,
            null,
            new QaEquippedSnapshot([], [], 0, 1),
            [],
            DateTimeOffset.UtcNow);

    [Fact]
    public void Rejects_unknown_hunting_ground_id()
    {
        bool ok = QaDirectorGoalValidator.TryParseAndValidate(
            """{"kind":"HuntGround","huntingGroundId":"not_a_ground"}""",
            Ctx(),
            TiSnap(),
            out _,
            out string? error);
        Assert.False(ok);
        Assert.Contains("huntingGroundId", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Rejects_hunting_ground_unreachable_coords()
    {
        QaWorldSnapshot far = TiSnap() with { X = 200_000, Y = 200_000 };
        bool ok = QaDirectorGoalValidator.TryParseAndValidate(
            """{"kind":"HuntGround","huntingGroundId":"ti_gremlins"}""",
            Ctx(),
            far,
            out _,
            out string? error);
        Assert.False(ok);
        Assert.Contains("unreachable", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Accepts_known_quest_and_ground()
    {
        bool ok = QaDirectorGoalValidator.TryParseAndValidate(
            """{"kind":"Quest","questId":174}""",
            Ctx(174),
            TiSnap(),
            out var goal,
            out _);
        Assert.True(ok);
        Assert.Equal(QaDirectorGoalKind.Quest, goal!.Kind);
        Assert.Equal(174, goal.QuestId);
    }
}