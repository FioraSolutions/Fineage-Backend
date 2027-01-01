using System.Text.Json;
using Fineage.QaBots.Motors;

namespace Fineage.QaBots.Oracle;

/// <summary>Nearest Fineage spawn row for a hunting ground's mob templates (data/spawns).</summary>
public static class QaHuntingSpawnAnchorResolver
{
    static readonly object LoadGate = new();
    static IReadOnlyList<SpawnRow>? _cache;

    public static bool TryGetNearestMobSpawn(
        HuntingGround ground,
        int fromX,
        int fromY,
        out int mobTemplateId,
        out int x,
        out int y,
        out int z)
    {
        mobTemplateId = 0;
        x = y = z = 0;
        if (ground.MobNpcIds.Count == 0)
            return false;

        var allowed = new HashSet<int>(ground.MobNpcIds);
        SpawnRow? best = null;
        int bestDist = int.MaxValue;
        foreach (SpawnRow row in LoadRows())
        {
            if (!allowed.Contains(row.NpcId))
                continue;
            if (ground.FineageSpawnFiles.Count > 0
                && !ground.FineageSpawnFiles.Any(f => row.SourceFile.EndsWith(f, StringComparison.OrdinalIgnoreCase)))
                continue;

            int dist = MotorGeometry.Distance2d(fromX, fromY, row.X, row.Y);
            if (dist >= bestDist)
                continue;
            bestDist = dist;
            best = row;
        }

        if (best is null)
            return false;

        mobTemplateId = best.NpcId;
        x = best.X;
        y = best.Y;
        z = best.Z;
        return true;
    }

    static IReadOnlyList<SpawnRow> LoadRows()
    {
        lock (LoadGate)
        {
            if (_cache is not null)
                return _cache;

            string root = Path.Combine(AcisClassSkillOracle.FindRepoRoot(), "data", "spawns");
            var rows = new List<SpawnRow>();
            foreach (string file in Directory.EnumerateFiles(root, "*.json"))
            {
                string rel = "spawns/" + Path.GetFileName(file);
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(file));
                    if (!doc.RootElement.TryGetProperty("npcs", out JsonElement npcs) || npcs.ValueKind != JsonValueKind.Array)
                        continue;
                    foreach (JsonElement npc in npcs.EnumerateArray())
                    {
                        if (!npc.TryGetProperty("npcId", out JsonElement idEl))
                            continue;
                        rows.Add(new SpawnRow(
                            idEl.GetInt32(),
                            npc.GetProperty("x").GetInt32(),
                            npc.GetProperty("y").GetInt32(),
                            npc.GetProperty("z").GetInt32(),
                            rel));
                    }
                }
                catch (JsonException)
                {
                    /* skip malformed spawn dumps */
                }
            }

            _cache = rows;
            return _cache;
        }
    }

    sealed record SpawnRow(int NpcId, int X, int Y, int Z, string SourceFile);
}