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
        Assert.Single(gremlin!.Death.Groups);
        Assert.Equal(57, gremlin.Death.Groups[0].Items[0].ItemId);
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
        template.Attackable && template.Type is "Monster" or "RaidBoss";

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
            .SelectMany(d => d.Death.Groups.SelectMany(g => g.Items).Concat(d.Corpse?.Items ?? []))
            .Select(i => i.ItemId).Distinct().Where(id => !items.TryGet(id, out _)).ToList();
        Assert.Empty(missing);
    }
}

public sealed class DropRollerTests
{
    [Fact]
    public void Gremlin_death_adena_stays_in_mobius_range()
    {
        var catalog = DropCatalog.LoadDefault();
        catalog.TryGet(MobiusDropTestSeed.TrainingHallGremlinNpcId, out var gremlin);
        var stack = DropRoller.RollDeath(gremlin!, new Random(MobiusDropTestSeed.DefaultSeed)).Single();
        Assert.Equal(57, stack.ItemId);
        Assert.InRange(stack.Count, 7, 13);
    }

    [Theory]
    [InlineData(8, 100)]
    [InlineData(9, 100d * 91 / 300)]
    [InlineData(10, 100d * 82 / 300)]
    [InlineData(19, 100d / 300)]
    [InlineData(20, 0)]
    [InlineData(46, 0)]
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
    public void Deep_blue_zero_gap_never_rolls_death_adena_or_spoil()
    {
        const int victim = 40;
        int attacker = victim + 20;
        var deathAdena = Adena(chance: 100);
        var spoil = SpoilItem(chance: 100);
        for (int seed = 0; seed < 50; seed++)
        {
            Assert.Empty(DropRoller.RollDeath(deathAdena, new Random(seed), victimLevel: victim, attackerLevel: attacker));
            Assert.Empty(DropRoller.RollCorpse(spoil, new Random(seed), victimLevel: victim, attackerLevel: attacker));
        }
    }

    [Fact]
    public void Victim_level_zero_skips_deep_blue_penalty()
    {
        const int attacker = 80;
        Assert.Equal(100, DropRoller.DeepBlueAllowPercent(victimLevel: 0, attacker, adena: false));
        var deathAdena = Adena(chance: 100);
        Assert.Single(DropRoller.RollDeath(deathAdena, new Random(7), victimLevel: 0, attackerLevel: attacker));
    }

    [Fact]
    public void Ten_item_group_at_gap_nine_drops_at_group_allow_rate_not_per_item()
    {
        const int victim = 5;
        const int attacker = victim + 9;
        double allow = DropRoller.DeepBlueAllowFraction(victim, attacker, adena: false, DropRates.Retail);
        Assert.InRange(allow, 0.302, 0.304);

        var items = new List<DropItemDefinition>();
        for (int i = 0; i < 10; i++)
            items.Add(new DropItemDefinition { ItemId = 1000 + i, Min = 1, Max = 1, Chance = 10 });

        var definition = new DropNpcDefinition
        {
            NpcId = 99,
            Death = new DropDeathDefinition
            {
                Groups =
                [
                    new DropGroupDefinition { Chance = 100, Items = items }
                ]
            }
        };

        int hits = 0;
        const int trials = 20_000;
        for (int seed = 0; seed < trials; seed++)
        {
            if (DropRoller.RollDeath(definition, new Random(seed), victimLevel: victim, attackerLevel: attacker).Count > 0)
                hits++;
        }

        double rate = (double)hits / trials;
        Assert.InRange(rate, allow - 0.03, allow + 0.03);
    }

    [Fact]
    public void A_normal_mob_keeps_at_most_two_non_guaranteed_stacks()
    {
        var groups = new List<DropGroupDefinition>();
        for (int i = 0; i < 6; i++)
        {
            // Group chance 50 is under 100, so each success spends one of the two occurrence slots.
            groups.Add(new DropGroupDefinition
            {
                Chance = 50,
                Items = [new DropItemDefinition { ItemId = 1000 + i, Min = 1, Max = 1, Chance = 100 }]
            });
        }

        var definition = new DropNpcDefinition
        {
            NpcId = 2,
            Death = new DropDeathDefinition { Groups = groups }
        };
        var stacks = DropRoller.RollDeath(definition, new Random(3), victimLevel: 20, attackerLevel: 20);
        Assert.InRange(stacks.Count, 1, DropRoller.DropMaxOccurrencesNormal);
    }

    static DropNpcDefinition Adena(double chance) => new()
    {
        NpcId = 1,
        Death = new DropDeathDefinition
        {
            Groups =
            [
                new DropGroupDefinition
                {
                    Chance = chance,
                    Items = [new DropItemDefinition { ItemId = 57, Min = 1, Max = 1, Chance = 100 }]
                }
            ]
        }
    };

    static DropNpcDefinition SpoilItem(double chance) => new()
    {
        NpcId = 1,
        Death = new DropDeathDefinition { Groups = [] },
        Corpse = new DropCorpseDefinition
        {
            Items = [new DropItemDefinition { ItemId = 1864, Min = 1, Max = 1, Chance = chance }]
        }
    };

    [Fact]
    public void Seeded_gremlin_death_is_stable()
    {
        var first = MobiusDropTestSeed.ExpectedGremlinDeathDrop();
        var second = MobiusDropTestSeed.ExpectedGremlinDeathDrop();
        Assert.Equal(first, second);
    }
}
