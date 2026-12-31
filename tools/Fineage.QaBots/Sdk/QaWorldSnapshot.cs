namespace Fineage.QaBots.Sdk;

public sealed record QaBagEntry(int ObjectId, int ItemId, int Count, int EquippedSlot, string BodySlot);

public sealed record QaEquippedSnapshot(IReadOnlyList<QaBagEntry> Equipped, IReadOnlyList<QaBagEntry> Bag, long Adena, int Level);

public sealed record QaWorldSnapshot(
    int SelfObjectId,
    int X,
    int Y,
    int Z,
    int CurHp,
    int MaxHp,
    int CurMp,
    int MaxMp,
    int Level,
    int ClassId,
    long Exp,
    int Sp,
    bool InParty,
    int? ClanId,
    QaEquippedSnapshot Inventory,
    IReadOnlyList<QaQuestEntry> ActiveQuests,
    DateTimeOffset CapturedAt)
{
    public bool HasFinitePosition =>
        !double.IsNaN(X) && !double.IsNaN(Y) && !double.IsNaN(Z) &&
        !double.IsInfinity(X) && !double.IsInfinity(Y) && !double.IsInfinity(Z);
}