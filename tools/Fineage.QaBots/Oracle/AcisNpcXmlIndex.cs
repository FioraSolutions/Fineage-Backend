using System.Globalization;
using System.Xml.Linq;

namespace Fineage.QaBots.Oracle;

public readonly record struct AcisNpcTemplate(int NpcId, string Name, string Type, int Level, long Exp, int Sp);

/// <summary>Monster reward templates from aCis <c>ref/acis-382-stable/data/xml/npcs/*.xml</c> only.</summary>
public sealed class AcisNpcXmlIndex
{
    readonly string _npcDir;
    Dictionary<int, AcisNpcTemplate>? _cache;

    public AcisNpcXmlIndex(string repoRoot)
    {
        _npcDir = Path.Combine(repoRoot, "ref", "acis-382-stable", "data", "xml", "npcs");
        if (!Directory.Exists(_npcDir))
            throw new InvalidOperationException($"aCis npc xml directory missing: {_npcDir}");
    }

    public AcisNpcTemplate Require(int npcId)
    {
        if (!TryGet(npcId, out var row))
            throw new InvalidOperationException($"aCis npc template missing: id={npcId} (ref/acis-382-stable/data/xml/npcs)");
        return row;
    }

    public bool TryGet(int npcId, out AcisNpcTemplate template)
    {
        EnsureLoaded();
        return _cache!.TryGetValue(npcId, out template);
    }

    public IReadOnlyDictionary<int, AcisNpcTemplate> All
    {
        get
        {
            EnsureLoaded();
            return _cache!;
        }
    }

    void EnsureLoaded()
    {
        if (_cache != null)
            return;
        var map = new Dictionary<int, AcisNpcTemplate>();
        foreach (string path in Directory.EnumerateFiles(_npcDir, "*.xml").Order(StringComparer.Ordinal))
        {
            if (Path.GetFileName(path) == "SHA256SUMS.txt")
                continue;
            var doc = XDocument.Load(path);
            foreach (var node in doc.Root?.Elements().Where(e => e.Name.LocalName == "npc") ?? [])
            {
                int id = int.Parse(node.Attribute("id")!.Value, CultureInfo.InvariantCulture);
                var sets = node.Elements()
                    .Where(e => e.Name.LocalName == "set")
                    .ToDictionary(e => e.Attribute("name")!.Value, e => e.Attribute("val")!.Value);
                long exp = sets.TryGetValue("exp", out string? ex) ? (long)double.Parse(ex, CultureInfo.InvariantCulture) : 0;
                int sp = sets.TryGetValue("sp", out string? spv) ? (int)Math.Round(double.Parse(spv, CultureInfo.InvariantCulture)) : 0;
                int level = sets.TryGetValue("level", out string? lv) ? (int)Math.Round(double.Parse(lv, CultureInfo.InvariantCulture)) : 1;
                string name = node.Attribute("name")?.Value ?? "";
                string type = sets.GetValueOrDefault("type", "Folk");
                map[id] = new AcisNpcTemplate(id, name, type, level, exp, sp);
            }
        }

        _cache = map;
    }
}