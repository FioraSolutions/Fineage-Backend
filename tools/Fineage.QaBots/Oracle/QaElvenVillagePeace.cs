using System.Text.Json;

namespace Fineage.QaBots.Oracle;

/// <summary>Elven Village starter peace polygons from <c>data/peace-zones.json</c> (elf_start_peace*).</summary>
public static class QaElvenVillagePeace
{
    static readonly Lazy<IReadOnlyList<PeacePoly>> Zones = new(Load);

    public static bool Contains(int x, int y, int z)
    {
        foreach (PeacePoly zone in Zones.Value)
        {
            if (zone.Contains(x, y, z))
                return true;
        }

        return false;
    }

    static IReadOnlyList<PeacePoly> Load()
    {
        string root = AcisClassSkillOracle.FindRepoRoot();
        string path = Path.Combine(root, "data", "peace-zones.json");
        if (!File.Exists(path))
            return Array.Empty<PeacePoly>();

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var list = new List<PeacePoly>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            return list;

        foreach (JsonElement zone in doc.RootElement.EnumerateArray())
        {
            if (!zone.TryGetProperty("name", out JsonElement nameEl))
                continue;
            string name = nameEl.GetString() ?? "";
            if (!name.StartsWith("elf_start_peace", StringComparison.Ordinal))
                continue;
            int minZ = zone.GetProperty("minZ").GetInt32();
            int maxZ = zone.GetProperty("maxZ").GetInt32();
            var nodes = new List<(int X, int Y)>();
            foreach (JsonElement node in zone.GetProperty("nodes").EnumerateArray())
                nodes.Add((node[0].GetInt32(), node[1].GetInt32()));
            list.Add(new PeacePoly(minZ, maxZ, nodes));
        }

        return list;
    }

    sealed class PeacePoly(int minZ, int maxZ, IReadOnlyList<(int X, int Y)> nodes)
    {
        public bool Contains(int x, int y, int z)
        {
            if (z < minZ || z > maxZ)
                return false;
            return PointInPolygon(x, y, nodes);
        }

        static bool PointInPolygon(int x, int y, IReadOnlyList<(int X, int Y)> poly)
        {
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                (int xi, int yi) = poly[i];
                (int xj, int yj) = poly[j];
                if ((yi > y) != (yj > y)
                    && x < (double)(xj - xi) * (y - yi) / (yj - yi) + xi)
                    inside = !inside;
            }

            return inside;
        }
    }
}