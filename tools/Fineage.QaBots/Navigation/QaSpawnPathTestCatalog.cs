using System.Text.Json;
using Fineage.Game;
using Fineage.Game.Services;
using Fineage.LoadTest.Travel;

namespace Fineage.QaBots.Navigation;

public readonly record struct QaSpawnCase(string Label, int X, int Y, int Z, int Level);

/// <summary>Character-creation spawns and town respawns for geo path integration tests.</summary>
public static class QaSpawnPathTestCatalog
{
    public static IReadOnlyList<QaSpawnCase> All()
    {
        var list = new List<QaSpawnCase>();
        string dataDir = GatekeeperDirectory.ResolveDataDir(null);
        string root = Path.GetDirectoryName(dataDir.TrimEnd(Path.DirectorySeparatorChar))!;
        var classes = ClassCatalog.Load(dataDir);
        foreach (var template in classes.All)
        {
            if (template.ParentClassId >= 0)
                continue;
            foreach (var sp in template.Spawns)
                list.Add(new($"class_{template.ClassId}", sp.X, sp.Y, sp.Z, 1));
        }

        string mapPath = Path.Combine(dataDir, MapRegionCatalog.FileName);
        using (var doc = JsonDocument.Parse(File.ReadAllText(mapPath)))
        {
            foreach (JsonElement row in doc.RootElement.GetProperty("regions").EnumerateArray())
            {
                string name = row.GetProperty("name").GetString() ?? "town";
                foreach (JsonElement pt in row.GetProperty("respawnPoints").EnumerateArray())
                {
                    string kind = pt.TryGetProperty("kind", out var k) ? k.GetString() ?? "normal" : "normal";
                    if (!string.Equals(kind, "normal", StringComparison.OrdinalIgnoreCase))
                        continue;
                    list.Add(new(
                        $"town_{name}",
                        pt.GetProperty("x").GetInt32(),
                        pt.GetProperty("y").GetInt32(),
                        pt.GetProperty("z").GetInt32(),
                        10));
                }
            }
        }

        return list
            .GroupBy(s => (s.X, s.Y, s.Z))
            .Select(g => g.First())
            .ToList();
    }
}