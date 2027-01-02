using Fineage.Game.Services;
using Fineage.LoadTest.Travel;
using Fineage.Zone.Geo;

namespace Fineage.QaBots.Navigation;

/// <summary>Gatekeeper teleport macro edges from <see cref="TeleportCatalog"/> and spawn tables.</summary>
public static class MacroGatekeeperEdgeIndex
{
    public static List<MacroGatekeeperEdge> Build(
        TeleportCatalog catalog,
        GatekeeperDirectory directory,
        DateTimeOffset quoteTime,
        int playerLevel = 80,
        bool noblesse = false,
        bool subClassActive = false,
        GeoEngine? layerGeo = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(directory);
        var edges = new List<MacroGatekeeperEdge>();
        foreach (GatekeeperSpawn spawn in directory.Spawns)
        {
            foreach (TeleportList list in catalog.ListsOf(spawn.NpcId))
            {
                if (TeleportRules.IsNobles(list.Type) && !noblesse)
                    continue;
                if (!TeleportRules.IsNormal(list.Type) && !TeleportRules.IsNobles(list.Type))
                    continue;

                foreach (TeleportLocation loc in list.Locations)
                {
                    if (loc.FeeItemId != TeleportCatalog.AdenaItemId)
                        continue;
                    int fee = TeleportRules.Quote(list.Type, playerLevel, loc.FeeCount, quoteTime, subClassActive);
                    var from = ResolveChunkKey(layerGeo, spawn.X, spawn.Y, spawn.Z);
                    var to = ResolveChunkKey(layerGeo, loc.X, loc.Y, loc.Z);
                    edges.Add(new MacroGatekeeperEdge(
                        from,
                        to,
                        spawn.NpcId,
                        list.Name,
                        loc.Id,
                        spawn.X,
                        spawn.Y,
                        spawn.Z,
                        loc.X,
                        loc.Y,
                        loc.Z,
                        fee,
                        TeleportRules.IsNobles(list.Type)));
                }
            }
        }

        return edges;
    }

    static MacroNodeKey ResolveChunkKey(GeoEngine? geo, int x, int y, int z)
    {
        if (geo is not null && geo.HasGeo(x, y))
        {
            int layer = geo.ResolveLayerIndex(x, y, z);
            return new MacroNodeKey(MacroChunk.ToChunk(x), MacroChunk.ToChunk(y), layer);
        }

        return MacroNodeKey.FromWorld(x, y, 0);
    }
}