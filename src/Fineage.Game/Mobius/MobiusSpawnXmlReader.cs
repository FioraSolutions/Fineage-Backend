using System.Globalization;
using System.Xml.Linq;

namespace Fineage.Game.Mobius;

public sealed record MobiusSpawnNpcRow(
    int NpcId,
    int Count,
    int RespawnDelaySeconds,
    int RespawnRandomSeconds,
    string ZoneName);

public sealed record MobiusSpawnTerritoryRow(
    string ZoneName,
    int MinZ,
    int MaxZ,
    IReadOnlyList<(int X, int Y)> Nodes,
    IReadOnlyList<MobiusSpawnNpcRow> Npcs);

public static class MobiusSpawnXmlReader
{
    public static IReadOnlyList<MobiusSpawnTerritoryRow> ReadFile(string path)
    {
        var doc = XDocument.Load(path, LoadOptions.None);
        if (doc.Root == null)
            return [];

        var list = new List<MobiusSpawnTerritoryRow>();
        foreach (var spawn in doc.Root.Elements("spawn"))
        {
            string zone = (string?)spawn.Attribute("zone") ?? (string?)spawn.Attribute("name") ?? "unknown";
            if (!TryReadTerritory(spawn, out int minZ, out int maxZ, out var nodes))
                continue;

            var npcs = spawn.Elements("npc").Concat(spawn.Elements("group").SelectMany(g => g.Elements("npc")))
                .Select(n => new MobiusSpawnNpcRow(
                    (int?)n.Attribute("id") ?? 0,
                    (int?)n.Attribute("count") ?? 1,
                    ParseDuration(n.Attribute("respawnTime")?.Value ?? n.Attribute("respawnDelay")?.Value),
                    ParseDuration(n.Attribute("respawnRandom")?.Value ?? n.Attribute("randomRespawn")?.Value),
                    zone)).Where(n => n.NpcId > 0).ToList();

            if (npcs.Count > 0)
                list.Add(new MobiusSpawnTerritoryRow(zone, minZ, maxZ, nodes, npcs));
        }

        return list;
    }

    static bool TryReadTerritory(XElement spawn, out int minZ, out int maxZ, out List<(int X, int Y)> nodes)
    {
        minZ = 0;
        maxZ = 0;
        nodes = [];
        XElement? territory = spawn.Element("territory");
        var wrapper = spawn.Element("territories");
        if (wrapper != null)
            territory = wrapper.Elements("territory").FirstOrDefault();
        if (territory == null)
            return false;

        minZ = (int?)territory.Attribute("minZ") ?? 0;
        maxZ = (int?)territory.Attribute("maxZ") ?? 0;
        nodes = territory.Elements("node")
            .Select(n => ((int?)n.Attribute("x") ?? 0, (int?)n.Attribute("y") ?? 0))
            .ToList();
        return nodes.Count > 0;
    }

    static int ParseDuration(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0;
        string cleaned = text.Trim().ToLowerInvariant();
        if (int.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out var whole))
            return whole;
        (string suffix, int scale)[] units =
        [
            ("sec", 1),
            ("min", 60),
            ("hour", 3600),
            ("day", 86_400),
        ];
        foreach (var (suffix, scale) in units)
        {
            if (!cleaned.EndsWith(suffix, StringComparison.Ordinal))
                continue;
            string number = cleaned[..^suffix.Length];
            if (double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                return (int)Math.Round(value * scale);
        }

        if (double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
            return (int)Math.Round(seconds);
        return 0;
    }
}
