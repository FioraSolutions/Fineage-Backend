namespace Fineage.Zone.Party;

/// <summary>Immutable party roster for one kill settlement (XP, raid loot owner, quest party credit).</summary>
internal readonly record struct PartyKillRoster(int PartyId, int LeaderObjectId, int[] MemberIds);

/// <summary>
/// Published on every <see cref="PartyActor"/> membership mutation; safe to read from region bodies without touching
/// the actor's mutable maps. aCis 382 <c>players.properties PartyRange = 1500</c>.
/// </summary>
internal static class PartyRangeSettings
{
    public const int Range = 1500;
}

internal sealed class PartyMembershipCatalog
{
    public static PartyMembershipCatalog Empty { get; } = new(new Dictionary<int, PartyKillRoster>(), 0);

    readonly Dictionary<int, PartyKillRoster> _byPlayer;
    public int Generation { get; }

    PartyMembershipCatalog(Dictionary<int, PartyKillRoster> byPlayer, int generation)
    {
        _byPlayer = byPlayer;
        Generation = generation;
    }

    public bool TryGetRoster(int objectId, out PartyKillRoster roster) => _byPlayer.TryGetValue(objectId, out roster);

    internal static PartyMembershipCatalog Build(IEnumerable<ZoneParty> parties, int generation)
    {
        var byPlayer = new Dictionary<int, PartyKillRoster>();
        foreach (var party in parties)
        {
            int[] ids = party.MemberIds.ToArray();
            var roster = new PartyKillRoster(party.PartyId, party.LeaderObjectId, ids);
            foreach (int id in ids)
                byPlayer[id] = roster;
        }

        return new PartyMembershipCatalog(byPlayer, generation);
    }
}