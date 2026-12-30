using Fineage.Zone.Combat;
using Fineage.Zone.Drops;
using Fineage.Zone.Party;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>Mobius raid death loot owner: top-damage party leader in party range (aCis 382 PartyRange).</summary>
    internal static int RaidLootOwnerObjectId(
        ZoneEntity npc,
        ZoneEntity? killer,
        Func<int, ZoneEntity?> resolve,
        PartyMembershipCatalog catalog,
        Func<ZoneEntity, int> collisionOf) =>
        RaidLootRules.LootOwnerObjectId(npc, killer, resolve, catalog, collisionOf);
}

internal static class RaidLootRules
{
    public static int LootOwnerObjectId(
        ZoneEntity npc,
        ZoneEntity? killer,
        Func<int, ZoneEntity?> resolve,
        PartyMembershipCatalog catalog,
        Func<ZoneEntity, int> collisionOf)
    {
        var partyTotals = new Dictionary<int, long>();
        long bestSolo = 0;
        int bestSoloId = 0;
        int npcCollision = collisionOf(npc);

        foreach (var (attackerId, dealt) in npc.DamageBy)
        {
            if (dealt <= 1
                || resolve(attackerId) is not { } attacker
                || attacker.Kind != ZoneEntityKind.Player
                || attacker.Session == null
                || attacker.Dead)
                continue;
            if (!ZoneCombat.InPartyKillRange(
                    npc.X, npc.Y, npc.Z, npcCollision,
                    attacker.X, attacker.Y, attacker.Z, collisionOf(attacker)))
                continue;

            if (!catalog.TryGetRoster(attackerId, out var roster))
            {
                if (dealt > bestSolo)
                {
                    bestSolo = dealt;
                    bestSoloId = attackerId;
                }

                continue;
            }

            int leader = roster.LeaderObjectId;
            partyTotals[leader] = partyTotals.GetValueOrDefault(leader) + dealt;
        }

        if (partyTotals.Count > 0)
        {
            int topLeader = 0;
            long top = 0;
            foreach (var (leader, total) in partyTotals)
            {
                if (total > top)
                {
                    top = total;
                    topLeader = leader;
                }
            }

            if (topLeader != 0)
                return topLeader;
        }

        if (bestSoloId != 0)
            return bestSoloId;
        return killer?.Session != null ? killer.ObjectId : 0;
    }
}