using System.Text.Json;

namespace Fineage.QaBots.Oracle;

public sealed record QaNpcRewardRow(int NpcId, int Level, long Exp, int Sp);

/// <summary>Reads reward rows from repo <c>data/npcs.json</c> (Mobius/aCis import).</summary>
public static class QaNpcRewardOracle
{
    static readonly Lazy<IReadOnlyDictionary<int, QaNpcRewardRow>> Cache = new(Load);

    public static QaNpcRewardRow Require(int npcId)
    {
        if (!Cache.Value.TryGetValue(npcId, out var row))
            throw new InvalidOperationException($"qa npc reward oracle: missing npcId {npcId} in data/npcs.json");
        return row;
    }

    static IReadOnlyDictionary<int, QaNpcRewardRow> Load()
    {
        string? dir = Environment.GetEnvironmentVariable("FINEAGE_REPO_ROOT");
        string root = string.IsNullOrWhiteSpace(dir)
            ? FindRepoRoot()
            : dir;
        string path = Path.Combine(root, "data", "npcs.json");
        if (!File.Exists(path))
            throw new FileNotFoundException($"qa npc reward oracle: missing {path}");

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var map = new Dictionary<int, QaNpcRewardRow>();
        JsonElement list = doc.RootElement;
        if (list.TryGetProperty("npcs", out var npcs))
            list = npcs;
        foreach (var el in list.EnumerateArray())
        {
            if (!el.TryGetProperty("npcId", out var idProp))
                continue;
            int id = idProp.GetInt32();
            int level = el.TryGetProperty("level", out var lvl) ? lvl.GetInt32() : 1;
            long exp = el.TryGetProperty("exp", out var ex) ? (long)ex.GetDouble() : 0;
            int sp = el.TryGetProperty("sp", out var spEl) ? spEl.GetInt32() : 0;
            map[id] = new QaNpcRewardRow(id, level, exp, sp);
        }

        return map;
    }

    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Fineage.Backend.slnx"))
                || File.Exists(Path.Combine(dir.FullName, "data", "npcs.json")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("qa npc reward oracle: could not locate repo root");
    }
}