using System.Text.Json;

namespace Fineage.QaBots.Oracle;

/// <summary>Nearest spawn coordinates for NPC templates from <c>data/spawns/*.json</c>.</summary>
public static class QaSpawnNpcAnchorIndex
{
    public const int DefaultNearestSearchMax2d = 50_000;

    static readonly IReadOnlyDictionary<int, IReadOnlyList<(int X, int Y, int Z)>> AnchorsByNpcTemplate =
        LoadAnchors(AcisClassSkillOracle.FindRepoRoot());

    public static bool TryGetNearest(
        int npcTemplateId,
        int fromX,
        int fromY,
        int maxDistance2d,
        out int x,
        out int y,
        out int z)
    {
        x = y = z = 0;
        if (!AnchorsByNpcTemplate.TryGetValue(npcTemplateId, out var rows) || rows.Count == 0)
            return false;

        int bestDist = int.MaxValue;
        foreach (var row in rows)
        {
            int dist = Motors.MotorGeometry.Distance2d(fromX, fromY, row.X, row.Y);
            if (dist > maxDistance2d || dist >= bestDist)
                continue;
            bestDist = dist;
            x = row.X;
            y = row.Y;
            z = row.Z;
        }

        return bestDist < int.MaxValue;
    }

    static IReadOnlyDictionary<int, IReadOnlyList<(int X, int Y, int Z)>> LoadAnchors(string repoRoot)
    {
        string root = Path.Combine(repoRoot, "data", "spawns");
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"spawn root missing: {root}");

        var map = new Dictionary<int, List<(int X, int Y, int Z)>>();
        foreach (string file in Directory.EnumerateFiles(root, "*.json"))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (!doc.RootElement.TryGetProperty("npcs", out JsonElement npcs) || npcs.ValueKind != JsonValueKind.Array)
                continue;

            foreach (JsonElement npc in npcs.EnumerateArray())
            {
                if (!npc.TryGetProperty("npcId", out JsonElement idEl))
                    continue;
                int npcId = idEl.GetInt32();
                int x = npc.GetProperty("x").GetInt32();
                int y = npc.GetProperty("y").GetInt32();
                int z = npc.GetProperty("z").GetInt32();
                if (!map.TryGetValue(npcId, out List<(int, int, int)>? list))
                {
                    list = [];
                    map[npcId] = list;
                }

                list.Add((x, y, z));
            }
        }

        return map.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<(int X, int Y, int Z)>)kv.Value);
    }
}