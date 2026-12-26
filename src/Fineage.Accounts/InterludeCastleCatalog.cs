namespace Fineage.Accounts;

/// <summary>
/// Static Interlude castle ids (Mobius <c>castle.sql</c>). Seeded into SQL when dynamic state is empty;
/// never copied from <c>store_snapshot</c>.
/// </summary>
public static class InterludeCastleCatalog
{
    public static readonly int[] CastleIds = [1, 2, 3, 4, 5, 6, 7, 8, 9];

    public static IReadOnlyList<CastleSave> DefaultCastles() =>
        CastleIds.Select(id => new CastleSave(id, 0, 0, 0, false, false, false, 0, 0)).ToArray();
}