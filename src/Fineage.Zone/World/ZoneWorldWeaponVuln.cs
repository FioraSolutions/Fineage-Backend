using Fineage.Game;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>aCis target <c>calcStat</c> layer for incoming physical weapon hits (players + NPC template vulns).</summary>
    internal CombatStatMods TargetDefenceMods(ZoneEntity target) =>
        target.Kind == ZoneEntityKind.Player ? PlayerStatMods(target) : StatMods(target);

    internal CombatStat? PlayerWeaponVulnStat(ZoneEntity player) =>
        ZoneCombat.WeaponVulnStatFor(player.Inventory?.GetEquipped(PaperdollSlot.RHand)?.Template);

    internal CombatStat? NpcAttackerWeaponVulnStat(ZoneEntity npc)
    {
        if (npc.Rhand > 0)
        {
            try
            {
                return ZoneCombat.WeaponVulnStatFor(Game.Items.Get(npc.Rhand));
            }
            catch (ArgumentException)
            {
                ZoneLog.Error(
                    $"[weapon-vuln] npcId={npc.NpcId} object={npc.ObjectId} missing rHand itemId={npc.Rhand} in items.json");
            }
        }
        return ZoneCombat.WeaponVulnStatFor(AttackTypeWeapon(npc.AttackType));
    }
}