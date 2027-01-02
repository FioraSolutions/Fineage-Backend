using Fineage.Protocol;
using Fineage.Zone.Inventory;

namespace Fineage.Zone.CursedWeapons;

/// <summary>aCis <c>CursedWeapon</c>: active blade cannot be unequipped, dropped, traded, or warehoused.</summary>
public static class CursedWeaponGearRules
{
    public static bool IsCursedBladeItemId(int itemId) =>
        itemId is OlympiadProtocol.Zariche or OlympiadProtocol.Akamanah;

    /// <summary>Refuse unequip / toggle-off while this blade is the active world cursed weapon on the player.</summary>
    public static string? UnequipBlockedError(bool wieldsBlade, int itemId) =>
        wieldsBlade && IsCursedBladeItemId(itemId) ? InventoryProtocol.Blocked : null;
}