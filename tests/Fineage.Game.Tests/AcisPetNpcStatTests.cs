using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary><c>data/pets.json</c> level rows vs pinned aCis npc <c>petdata</c> stats.</summary>
public sealed class AcisPetNpcStatTests
{
    static readonly string Root = AcisNpcImportTestsHelpers.RepoRoot();
    static readonly string NpcDir = Path.Combine(Root, "ref", "acis-382-stable", "data", "xml", "npcs");

    [Fact]
    public void Pets_json_level_rows_match_acis_petdata_stats()
    {
        var pets = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "data", "pets.json")));
        var diffs = new List<string>();
        foreach (var pet in pets.RootElement.GetProperty("pets").EnumerateArray())
        {
            int npcId = pet.GetProperty("npcId").GetInt32();
            if (!TryLoadAcisPetLevels(npcId, out var acisByLevel))
            {
                diffs.Add($"npc {npcId}: missing aCis petdata");
                continue;
            }

            foreach (var row in pet.GetProperty("levels").EnumerateArray())
            {
                int level = row.GetProperty("level").GetInt32();
                if (!acisByLevel.TryGetValue(level, out var acis))
                {
                    diffs.Add($"npc {npcId} lv{level}: missing aCis stat row");
                    continue;
                }

                AssertStat(diffs, npcId, level, "expType", row.GetProperty("expType").GetInt32(), acis.ExpType);
                AssertStat(diffs, npcId, level, "exp", row.GetProperty("exp").GetInt64(), acis.Exp);
                AssertStat(diffs, npcId, level, "hp", row.GetProperty("hp").GetDouble(), acis.Hp);
                AssertStat(diffs, npcId, level, "pAtk", row.GetProperty("pAtk").GetDouble(), acis.PAtk);
            }
        }

        Assert.Empty(diffs);
    }

    [Theory]
    [InlineData(12077, 20)]
    [InlineData(12780, 25)]
    public void Wolf_and_baby_buffalo_samples_match_acis(int npcId, int level)
    {
        Assert.True(TryLoadAcisPetLevels(npcId, out var acis));
        var catalog = Fineage.Game.Services.PetCatalog.LoadDefault();
        var template = catalog.ByNpc(npcId)!;
        var row = template.At(level);
        var acisRow = acis[level];
        Assert.Equal(acisRow.ExpType, row.ExpType);
        Assert.Equal(acisRow.Hp, row.Hp, 4);
        Assert.Equal(acisRow.PAtk, row.PAtk, 4);
    }

    static void AssertStat(List<string> diffs, int npcId, int level, string name, long fineage, long acis)
    {
        if (fineage != acis)
            diffs.Add($"npc {npcId} lv{level} {name}: fineage {fineage} acis {acis}");
    }

    static void AssertStat(List<string> diffs, int npcId, int level, string name, double fineage, double acis)
    {
        if (Math.Abs(fineage - acis) > 0.0001)
            diffs.Add($"npc {npcId} lv{level} {name}: fineage {fineage} acis {acis}");
    }

    sealed record AcisPetLevel(int ExpType, long Exp, double Hp, double PAtk);

    static bool TryLoadAcisPetLevels(int npcId, out Dictionary<int, AcisPetLevel> levels)
    {
        levels = [];
        foreach (var path in Directory.EnumerateFiles(NpcDir, "*.xml"))
        {
            var doc = XDocument.Load(path);
            var npc = doc.Descendants("npc").FirstOrDefault(e => (int?)e.Attribute("id") == npcId);
            if (npc is null)
                continue;
            var petdata = npc.Element("petdata");
            if (petdata is null)
                return false;
            foreach (var stat in petdata.Elements("stat"))
            {
                int lv = (int)stat.Attribute("level")!;
                levels[lv] = new AcisPetLevel(
                    int.Parse(stat.Attribute("expType")!.Value, CultureInfo.InvariantCulture),
                    long.Parse(stat.Attribute("exp")!.Value, CultureInfo.InvariantCulture),
                    double.Parse(stat.Attribute("hp")!.Value, CultureInfo.InvariantCulture),
                    double.Parse(stat.Attribute("pAtk")!.Value, CultureInfo.InvariantCulture));
            }

            return levels.Count > 0;
        }

        return false;
    }
}