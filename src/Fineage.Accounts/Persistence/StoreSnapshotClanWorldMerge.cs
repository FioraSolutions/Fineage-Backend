using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fineage.Accounts;

/// <summary>Merges normalized SQL clan-world rows into backup <c>store_snapshot</c> JSON.</summary>
static class StoreSnapshotClanWorldMerge
{
    public static string MergeClanWorldFromSql(string innerSnapshotJson, NormalizedStoreReader.ClanWorldGraph graph)
    {
        ArgumentNullException.ThrowIfNull(innerSnapshotJson);
        JsonNode? node = JsonNode.Parse(innerSnapshotJson);
        if (node is not JsonObject root)
            return innerSnapshotJson;

        root["clans"] = JsonSerializer.SerializeToNode(graph.Clans, SnapshotJsonOptions.Options);
        root["crests"] = JsonSerializer.SerializeToNode(
            graph.Crests.Select(c => new { id = c.Id, kind = c.Kind, data = Convert.ToBase64String(c.Data) }),
            SnapshotJsonOptions.Options);
        root["clanHalls"] = JsonSerializer.SerializeToNode(graph.ClanHalls, SnapshotJsonOptions.Options);
        root["castles"] = JsonSerializer.SerializeToNode(graph.Castles, SnapshotJsonOptions.Options);
        root["siegeClans"] = JsonSerializer.SerializeToNode(graph.SiegeClans, SnapshotJsonOptions.Options);
        root["manorProduction"] = JsonSerializer.SerializeToNode(graph.ManorProduction, SnapshotJsonOptions.Options);
        root["manorProcure"] = JsonSerializer.SerializeToNode(graph.ManorProcure, SnapshotJsonOptions.Options);
        root["siegableClanHalls"] = JsonSerializer.SerializeToNode(graph.SiegableClanHalls, SnapshotJsonOptions.Options);
        if (graph.NextClanId > 0)
            root["nextClanId"] = graph.NextClanId;
        if (graph.NextCrestId > 0)
            root["nextCrestId"] = graph.NextCrestId;

        return root.ToJsonString(SnapshotJsonOptions.Options);
    }
}