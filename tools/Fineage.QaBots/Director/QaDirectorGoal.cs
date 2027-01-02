namespace Fineage.QaBots.Director;

public sealed record QaDirectorGoal(
    QaDirectorGoalKind Kind,
    string? HuntingGroundId = null,
    int? NpcTemplateId = null,
    int? BuyListId = null,
    int? BuyItemId = null);