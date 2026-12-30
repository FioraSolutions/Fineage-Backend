using Fineage.Game;

namespace Fineage.Login.Cabinet;

/// <summary>Fixed API names for equipped items (BFF contract).</summary>
public static class CabinetPaperdollSlots
{
    public static string? NameForEquippedIndex(int equippedSlot)
    {
        if (equippedSlot < 0)
            return null;
        if (!Enum.IsDefined(typeof(PaperdollSlot), equippedSlot))
            return null;
        return ((PaperdollSlot)equippedSlot) switch
        {
            PaperdollSlot.Under => "under",
            PaperdollSlot.Lear => "leftEar",
            PaperdollSlot.Rear => "rightEar",
            PaperdollSlot.Neck => "neck",
            PaperdollSlot.LFinger => "leftFinger",
            PaperdollSlot.RFinger => "rightFinger",
            PaperdollSlot.Head => "head",
            PaperdollSlot.RHand => "rightHand",
            PaperdollSlot.LHand => "leftHand",
            PaperdollSlot.Gloves => "gloves",
            PaperdollSlot.Chest => "chest",
            PaperdollSlot.Legs => "legs",
            PaperdollSlot.Feet => "feet",
            PaperdollSlot.Cloak => "cloak",
            PaperdollSlot.Face => "face",
            PaperdollSlot.Hair => "hair",
            PaperdollSlot.Hair2 => "hair2",
            _ => null,
        };
    }
}