using System.Text.Json;
using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class DebuffLandGuaranteedRegistryTests
{
    [Fact]
    public void Minus_one_debuffs_match_pinned_registry_exactly()
    {
        string path = FindRepoFile("data/debuff-land-rate-guaranteed.json");
        var doc = JsonDocument.Parse(File.ReadAllText(path));
        var pinned = doc.RootElement.GetProperty("minusOneSkillIds")
            .EnumerateArray()
            .Select(e => e.GetInt32())
            .OrderBy(x => x)
            .ToHashSet();
        var sources = doc.RootElement.GetProperty("sources");
        foreach (int id in pinned)
            Assert.True(sources.TryGetProperty(id.ToString(), out _), $"missing sources entry for skill {id}");

        var catalog = GameData.LoadDefault().Skills;
        var minusOneInCatalog = catalog.Skills
            .Where(s => s.IsDebuff && s.ActivateRate < 0)
            .Select(s => s.SkillId)
            .OrderBy(x => x)
            .ToHashSet();

        Assert.Equal(pinned, minusOneInCatalog);
    }

    static string FindRepoFile(string relative) => Path.Combine(FindRepoRoot(), relative);

    internal static string FindRepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && dir != null; i++)
        {
            if (File.Exists(Path.Combine(dir, "data", "debuff-land-rate-guaranteed.json")))
                return dir;
            dir = Directory.GetParent(dir)?.FullName;
        }
        throw new FileNotFoundException("repo root");
    }
}