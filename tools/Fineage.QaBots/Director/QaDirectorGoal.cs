namespace Fineage.QaBots.Director;

public sealed record QaDirectorGoal(
    QaDirectorGoalKind Kind,
    string? HuntingGroundId = null,
    int? QuestId = null,
    int? NpcTemplateId = null,
    int? TownGatekeeperNpcId = null,
    string? Mode = null,
    int? BuyListId = null,
    int? BuyItemId = null);