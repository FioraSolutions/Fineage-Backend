using Fineage.Accounts;
using Fineage.Game;

namespace Fineage.Login.Cabinet;

static class CabinetProjection
{
    public static CabinetCharacterSummary ToSummary(CharacterRecord character, bool inWorld, DateTimeOffset now)
    {
        long adena = CabinetAdena.SumInventoryAdena(character.Items);
        return new CabinetCharacterSummary(
            character.Id,
            character.Name,
            character.ClassId,
            character.Level,
            adena,
            character.Karma,
            character.Hp,
            MaxHp: NullableSaved(character.MaxHp),
            MaxMp: NullableSaved(character.MaxMp),
            MaxCp: NullableSaved(character.MaxCp),
            inWorld,
            LastAccessUtc: FormatUtc(character.LastAccess),
            character.DeleteSecondsLeft(now));
    }

    public static CabinetInventoryResponse ToInventory(CharacterRecord character, CabinetItemCatalog items)
    {
        var rows = BuildInventoryItems(character.Items, items);
        return new CabinetInventoryResponse(
            character.Id,
            CabinetAdena.SumInventoryAdena(character.Items),
            rows);
    }

    public static IReadOnlyList<CabinetInventoryItem> BuildInventoryItems(
        IReadOnlyList<StoredItem>? stored,
        CabinetItemCatalog catalog)
    {
        if (stored == null || stored.Count == 0)
            return [];

        var equipped = new List<(StoredItem Row, BodySlot Body)>();
        var bag = new List<StoredItem>();
        foreach (StoredItem row in stored)
        {
            if (row.EquippedSlot < 0)
            {
                bag.Add(row);
                continue;
            }

            if (!catalog.TryGetBodySlot(row.ItemId, out BodySlot body))
            {
                equipped.Add((row, BodySlot.None));
                continue;
            }

            equipped.Add((row, body));
        }

        bool lrHandWeapon = equipped.Any(e => e.Body == BodySlot.LrHand);
        bool fullArmor = equipped.Any(e => e.Body is BodySlot.FullArmor or BodySlot.AllDress);

        var output = new List<CabinetInventoryItem>(bag.Count + equipped.Count);
        foreach (StoredItem row in bag)
            output.Add(MapItem(row, paperdollSlot: null, catalog));

        foreach ((StoredItem row, BodySlot body) in equipped)
        {
            if (lrHandWeapon && row.EquippedSlot == (int)PaperdollSlot.LHand)
                continue;
            if (fullArmor && row.EquippedSlot == (int)PaperdollSlot.Legs)
                continue;

            string? slot = CabinetPaperdollSlots.NameForEquippedIndex(row.EquippedSlot);
            output.Add(MapItem(row, slot, catalog));
        }

        output.Sort(static (a, b) => a.ObjectId.CompareTo(b.ObjectId));
        return output;
    }

    static CabinetInventoryItem MapItem(StoredItem row, string? paperdollSlot, CabinetItemCatalog catalog)
    {
        catalog.TryResolve(row.ItemId, out string? name, out bool missing);
        return new CabinetInventoryItem(
            row.ObjectId,
            row.ItemId,
            row.Count,
            row.EnchantLevel,
            paperdollSlot,
            missing ? null : name,
            missing);
    }

    static int? NullableSaved(int value) => value > 0 ? value : null;

    static string? FormatUtc(DateTimeOffset value) =>
        value == default ? null : value.ToUniversalTime().ToString("O");
}