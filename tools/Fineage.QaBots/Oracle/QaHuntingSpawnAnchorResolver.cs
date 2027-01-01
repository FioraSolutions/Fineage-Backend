using System.Text.Json;
using Fineage.QaBots.Motors;

namespace Fineage.QaBots.Oracle;

/// <summary>Nearest Fineage spawn row for a hunting ground's mob templates (data/spawns).</summary>
public static class QaHuntingSpawnAnchorResolver
{
    static readonly object LoadGate = new();
    static IReadOnlyList<SpawnRow>? _cache;

    public static IEnumerable<SpawnRow> EnumerateSpawnRows(HuntingGround ground)
    {
        foreach (SpawnRow row in LoadRows())
        {
            if (ground.FineageSpawnFiles.Count > 0
                && !ground.FineageSpawnFiles.Any(f => row.SourceFile.EndsWith(f, StringComparison.OrdinalIgnoreCase)))
                continue;
            yield return row;
        }
    }

    public static bool TryGetNearestMobSpawn(
        HuntingGround ground,
        int fromX,
        int fromY,
        out int mobTemplateId,
        out int x,
        out int y,
        out int z) =>
        TryGetNearestMobSpawn(ground, fromX, fromY, fromZ: 0, playerLevel: 1, requireGeoReachable: false, out mobTemplateId, out x, out y, out z);

    public static bool TryGetNearestMobSpawn(
        HuntingGround ground,
        int fromX,
        int fromY,
        int fromZ,
        int playerLevel,
        out int mobTemplateId,
        out int x,
        out int y,
        out int z) =>
        TryGetNearestMobSpawn(
            ground,
            fromX,
            fromY,
            fromZ,
            playerLevel,
            requireGeoReachable: false,
            out mobTemplateId,
            out x,
            out y,
            out z);

    public static bool TryGetNearestReachableMobSpawn(
        HuntingGround ground,
        int fromX,
        int fromY,
        int fromZ,
        int playerLevel,
        out int mobTemplateId,
        out int x,
        out int y,
        out int z)
    {
        return TryGetNearestMobSpawn(ground, fromX, fromY, fromZ, playerLevel, requireGeoReachable: true, out mobTemplateId, out x, out y, out z);
    }

    public static bool TryGetNearestOutdoorMobSpawn(
        HuntingGround ground,
        int fromX,
        int fromY,
        int fromZ,
        int playerLevel,
        out int mobTemplateId,
        out int x,
        out int y,
        out int z)
    {
        if (!TryGetNearestMobSpawn(
                ground,
                fromX,
                fromY,
                fromZ,
                playerLevel,
                requireGeoReachable: false,
                out mobTemplateId,
                out x,
                out y,
                out z))
            return false;

        return !ElvenVillageExits.IsInsideElvenVillagePeace(x, y, z);
    }

    static bool TryGetNearestMobSpawn(
        HuntingGround ground,
        int fromX,
        int fromY,
        int fromZ,
        int playerLevel,
        bool requireGeoReachable,
        out int mobTemplateId,
        out int x,
        out int y,
        out int z)
    {
        mobTemplateId = 0;
        x = y = z = 0;
        HashSet<int> allowed = QaHuntTargetPicker.AllowedMobTemplates(ground, playerLevel);
        if (allowed.Count == 0)
            allowed = new HashSet<int>(ground.MobNpcIds);

        var ranked = new List<(int Dist, SpawnRow Row)>();
        bool insideElvenTownPeace = ElvenVillageExits.IsInsideElvenVillagePeace(fromX, fromY, fromZ);
        bool insideMagePeace = QaTiMageStarterPeace.Contains(fromX, fromY, fromZ)
            || StarterTempleExits.IsInsideTalkingIslandMageStarter(fromX, fromY, fromZ);
        foreach (SpawnRow row in EnumerateSpawnRows(ground))
        {
            if (!allowed.Contains(row.NpcId))
                continue;
            if (insideElvenTownPeace
                && ElvenVillageExits.IsInsideElvenVillagePeace(row.X, row.Y, row.Z))
                continue;
            if (!insideElvenTownPeace
                && ElvenVillageExits.IsInsideElvenVillagePeace(row.X, row.Y, row.Z))
                continue;
            if (!insideMagePeace
                && (QaTiMageStarterPeace.Contains(row.X, row.Y, row.Z)
                    || StarterTempleExits.IsInsideTalkingIslandMageStarter(row.X, row.Y, row.Z)))
                continue;
            ranked.Add((MotorGeometry.Distance2d(fromX, fromY, row.X, row.Y), row));
        }

        ranked.Sort((a, b) => a.Dist.CompareTo(b.Dist));
        foreach ((int _, SpawnRow row) in ranked)
        {
            if (requireGeoReachable
                && !QaGeoEngine.IsStraightMoveReachable(fromX, fromY, fromZ, row.X, row.Y, row.Z)
                && !QaGeoEngine.HasPath(fromX, fromY, fromZ, row.X, row.Y, row.Z))
                continue;

            mobTemplateId = row.NpcId;
            x = row.X;
            y = row.Y;
            z = row.Z;
            return true;
        }

        return false;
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

    public sealed record SpawnRow(int NpcId, int X, int Y, int Z, string SourceFile);
}