using System.Text.Json;
using Fineage.Game;
using Fineage.Zone.Drops;
using Fineage.Zone.Npcs;
using Fineage.Zone.Spawns;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class DropCatalogTests
{
    [Fact]
    public void Loads_gremlin_droplist_from_datapack()
    {
        var catalog = DropCatalog.LoadDefault();
        Assert.False(catalog.TryGet(TalkingIsland.GremlinNpcId, out _));
        Assert.True(catalog.TryGet(MobiusDropTestSeed.TrainingHallGremlinNpcId, out var gremlin));
        Assert.Single(gremlin!.Death.Categories);
        Assert.Equal(57, gremlin.Death.Categories[0].Drops[0].ItemId);
    }
}

public sealed class DropSpawnCoverageTests
{
    [Fact]
    public void Enabled_world_spawns_cover_monster_and_raidboss_droplists()
    {
        string dataDir = GameData.FindDataDirectory(AppContext.BaseDirectory)!;
        var spawns = SpawnCatalog.Load(dataDir);
        var templates = NpcCatalog.Load(dataDir);
        var catalog = DropCatalog.Load(dataDir);
        var excluded = LoadExclusions(dataDir);

        var required = new HashSet<int>();
        foreach (var map in spawns.Maps.Values.Where(m => m.Enabled))
        {
            foreach (var row in map.Npcs)
            {
                if (!templates.ById.TryGetValue(row.NpcId, out var template))
                    continue;
                if (!RequiresDropCatalog(template))
                    continue;
                required.Add(row.NpcId);
            }
        }

        LoadRaidBossSpawns(dataDir, templates, required);

        var missing = required.Where(id => !excluded.Contains(id) && !catalog.TryGet(id, out _))
            .OrderBy(id => id)
            .ToList();
        Assert.True(missing.Count == 0,
            $"Missing droplist for {missing.Count} spawned Monster/RaidBoss npc id(s): {string.Join(", ", missing.Take(40))}"
            + (missing.Count > 40 ? $" … +{missing.Count - 40} more" : ""));
    }

    static bool RequiresDropCatalog(NpcTemplate template) =>
        template.Attackable && template.Type is "Monster" or "RaidBoss"
        && (template.Exp > 0 || template.Sp > 0);

    static void LoadRaidBossSpawns(string dataDir, NpcCatalog templates, HashSet<int> required)
    {
        string path = Path.Combine(dataDir, "raidbosses.json");
        if (!File.Exists(path))
            return;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        if (!doc.RootElement.TryGetProperty("bosses", out var bosses))
            return;
        foreach (var row in bosses.EnumerateArray())
        {
            if (row.TryGetProperty("enabled", out var enabled) && !enabled.GetBoolean())
                continue;
            if (!row.TryGetProperty("npcId", out var idEl))
                continue;
            int npcId = idEl.GetInt32();
            if (!templates.ById.TryGetValue(npcId, out var template) || !RequiresDropCatalog(template))
                continue;
            required.Add(npcId);
        }
    }

    static HashSet<int> LoadExclusions(string dataDir)
    {
        string path = Path.Combine(dataDir, DropCatalog.DropsDirectoryName, "spawn-droplist-exclusions.json");
        if (!File.Exists(path))
            return [];
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        if (!doc.RootElement.TryGetProperty("npcIds", out var ids))
            return [];
        var set = new HashSet<int>();
        foreach (var id in ids.EnumerateArray())
            set.Add(id.GetInt32());
        return set;
    }
}

public sealed class DropItemCoverageTests
{
    [Fact]
    public void Every_droplist_item_has_a_template_so_rolls_spawn()
    {
        var items = Fineage.Game.GameData.LoadDefault().Items;
        var missing = DropCatalog.LoadDefault().ByNpcId.Values
            .SelectMany(d => d.Death.Categories.SelectMany(c => c.Drops).Concat(d.Spoil?.Drops ?? []))
            .Select(i => i.ItemId).Distinct().Where(id => !items.TryGet(id, out _)).ToList();
        Assert.Empty(missing);
    }
}

public sealed class DropRollerTests
{
    [Fact]
    public void Gremlin_death_adena_matches_acis_oracle_with_java_random_seed_42()
    {
        var catalog = DropCatalog.LoadDefault();
        catalog.TryGet(MobiusDropTestSeed.TrainingHallGremlinNpcId, out var gremlin);
        var stack = DropRoller.RollDeath(gremlin!, new JavaCompatRandom(MobiusDropTestSeed.DefaultSeed)).Single();
        Assert.Equal(57, stack.ItemId);
        Assert.Equal(10, stack.Count);
    }

    [Theory]
    [InlineData(8, 100)]
    [InlineData(9, 100d * 91 / 300)]
    [InlineData(10, 100d * 82 / 300)]
    [InlineData(19, 100d / 300)]
    [InlineData(20, 100d / 1_000_000)]
    [InlineData(46, 100d / 1_000_000)]
    public void Deep_blue_allow_percent_matches_acis_interlude(int gap, double expectedPercent)
    {
        const int victim = 40;
        int attacker = victim + gap;
        Assert.Equal(expectedPercent, DropRoller.DeepBlueAllowPercent(victim, attacker, adena: false), 8);
        Assert.Equal(expectedPercent, DropRoller.DeepBlueAllowPercent(victim, attacker, adena: true), 8);
    }

    [Fact]
    public void Deep_blue_adena_extra_divisor_uses_item_drop_rate_not_adena_amount_rate()
    {
        const int victim = 40;
        const int attacker = victim + 9;
        var rates = new DropRates { DeathDropChanceMultiplier = 2, AdenaAmountMultiplier = 5 };
        double itemAllow = DropRoller.DeepBlueAllowPercent(victim, attacker, adena: false, rates: rates);
        double adenaAllow = DropRoller.DeepBlueAllowPercent(victim, attacker, adena: true, rates: rates);
        Assert.Equal(itemAllow / 2, adenaAllow, 8);
    }

    [Fact]
    public void Each_death_category_yields_at_most_one_stack()
    {
        var definition = new DropNpcDefinition
        {
            NpcId = 2,
            Death = new DropDeathDefinition
            {
                Categories =
                [
                    new DropCategoryDefinition
                    {
                        CategoryId = 0,
                        Drops = [new DropItemDefinition { ItemId = 57, Min = 1, Max = 1, Chance = 1_000_000 }]
                    },
                    new DropCategoryDefinition
                    {
                        CategoryId = 1,
                        Drops =
                        [
                            new DropItemDefinition { ItemId = 112, Min = 1, Max = 1, Chance = 500_000 },
                            new DropItemDefinition { ItemId = 116, Min = 1, Max = 1, Chance = 500_000 }
                        ]
                    }
                ]
            }
        };
        var stacks = DropRoller.RollDeath(definition, new Random(3), victimLevel: 20, attackerLevel: 20);
        Assert.InRange(stacks.Count, 1, 2);
    }

    [Fact]
    public void Seeded_gremlin_death_is_stable()
    {
        var first = MobiusDropTestSeed.ExpectedGremlinDeathDrop();
        var second = MobiusDropTestSeed.ExpectedGremlinDeathDrop();
        Assert.Equal(first, second);
    }
}
