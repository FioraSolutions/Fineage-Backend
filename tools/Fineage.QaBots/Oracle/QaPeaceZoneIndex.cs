using System.Text.Json;

namespace Fineage.QaBots.Oracle;

/// <summary>Point-in-polygon lookup over <c>data/peace-zones.json</c> name prefixes.</summary>
public static class QaPeaceZoneIndex
{
    static readonly Lazy<IReadOnlyList<PeacePoly>> All = new(LoadAll);

    public static bool IsInsideZoneNamePrefix(int x, int y, int z, string namePrefix)
    {
        foreach (PeacePoly zone in All.Value)
        {
            if (!zone.Name.StartsWith(namePrefix, StringComparison.OrdinalIgnoreCase))
                continue;
            if (zone.Contains(x, y, z))
                return true;
        }

        return false;
    }

    static IReadOnlyList<PeacePoly> LoadAll()
    {
        string root = AcisClassSkillOracle.FindRepoRoot();
        string path = Path.Combine(root, "data", "peace-zones.json");
        if (!File.Exists(path))
            return Array.Empty<PeacePoly>();

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            return Array.Empty<PeacePoly>();

        var list = new List<PeacePoly>();
        foreach (JsonElement zone in doc.RootElement.EnumerateArray())
        {
            if (!zone.TryGetProperty("name", out JsonElement nameEl))
                continue;
            string name = nameEl.GetString() ?? "";
            int minZ = zone.GetProperty("minZ").GetInt32();
            int maxZ = zone.GetProperty("maxZ").GetInt32();
            var nodes = new List<(int X, int Y)>();
            foreach (JsonElement node in zone.GetProperty("nodes").EnumerateArray())
                nodes.Add((node[0].GetInt32(), node[1].GetInt32()));
            list.Add(new PeacePoly(name, minZ, maxZ, nodes));
        }

        return list;
    }

    sealed class PeacePoly(string name, int minZ, int maxZ, IReadOnlyList<(int X, int Y)> nodes)
    {
        public string Name { get; } = name;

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