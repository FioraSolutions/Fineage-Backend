using System.Text.Json;
using Fineage.Zone.Drops;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Pinned aCis drop/spoil oracle cases must match <see cref="DropRoller"/> (FIN-1037 PR A).</summary>
public sealed class AcisDropGoldenTests
{
    static readonly JsonDocument Goldens =
        JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "data", "acis-drop-goldens.json")));

    [Theory]
    [MemberData(nameof(GoldenCases))]
    public void Roller_matches_acis_oracle(string id, JsonElement caseJson)
    {
        int victim = caseJson.TryGetProperty("victimLevel", out var v) ? v.GetInt32() : 1;
        int attacker = caseJson.TryGetProperty("attackerLevel", out var a) ? a.GetInt32() : victim;
        int seed = id switch
        {
            "gremlin_adena_seed_42" => 42,
            "multi_category_seed_99001" => 99_001,
            "spoil_two_lines_seed_7" => 7,
            "deep_blue_gap_9_seed_1234" => 1234,
            _ => throw new InvalidOperationException($"unknown case {id}")
        };

        IReadOnlyList<DropStack> stacks = id.StartsWith("spoil_", StringComparison.Ordinal)
            ? RollSpoilCase(caseJson, seed, victim, attacker)
            : RollDeathCase(caseJson, seed, victim, attacker);

        var expected = caseJson.GetProperty("stacks");
        Assert.Equal(expected.GetArrayLength(), stacks.Count);
        for (int i = 0; i < stacks.Count; i++)
        {
            Assert.Equal(expected[i].GetProperty("itemId").GetInt32(), stacks[i].ItemId);
            Assert.Equal(expected[i].GetProperty("count").GetInt32(), stacks[i].Count);
        }
    }

    public static IEnumerable<object[]> GoldenCases()
    {
        foreach (var c in Goldens.RootElement.GetProperty("cases").EnumerateArray())
            yield return [c.GetProperty("id").GetString()!, c];
    }

    static IReadOnlyList<DropStack> RollDeathCase(JsonElement caseJson, int seed, int victim, int attacker)
    {
        var categories = BuildDeathCategories(caseJson);
        var definition = new DropNpcDefinition
        {
            NpcId = 1,
            Death = new DropDeathDefinition { Categories = categories }
        };
        return DropRoller.RollDeath(definition, new JavaCompatRandom(seed), victimLevel: victim, attackerLevel: attacker);
    }

    static IReadOnlyList<DropStack> RollSpoilCase(JsonElement caseJson, int seed, int victim, int attacker)
    {
        // Oracle spoil cases are embedded in factory methods, not JSON rows — mirror AcisDropOracle.java.
        var drops = idSpoilDrops(caseJson.GetProperty("id").GetString()!);
        var definition = new DropNpcDefinition
        {
            NpcId = 1,
            Death = new DropDeathDefinition
            {
                Categories = [new DropCategoryDefinition { CategoryId = 0, Drops = [new DropItemDefinition { ItemId = 57, Min = 1, Max = 1, Chance = 1 }] }]
            },
            Spoil = new DropSpoilDefinition { Drops = drops }
        };
        return DropRoller.RollSpoil(definition, new JavaCompatRandom(seed), victimLevel: victim, attackerLevel: attacker);
    }

    static IReadOnlyList<DropCategoryDefinition> BuildDeathCategories(JsonElement caseJson)
    {
        string id = caseJson.GetProperty("id").GetString()!;
        return id switch
        {
            "gremlin_adena_seed_42" =>
            [
                new DropCategoryDefinition
                {
                    CategoryId = 0,
                    Drops = [new DropItemDefinition { ItemId = 57, Min = 7, Max = 13, Chance = 1_000_000 }]
                }
            ],
            "multi_category_seed_99001" =>
            [
                new DropCategoryDefinition
                {
                    CategoryId = 0,
                    Drops = [new DropItemDefinition { ItemId = 57, Min = 30, Max = 42, Chance = 700_000 }]
                },
                new DropCategoryDefinition
                {
                    CategoryId = 1,
                    Drops =
                    [
                        new DropItemDefinition { ItemId = 112, Min = 1, Max = 1, Chance = 79_637 },
                        new DropItemDefinition { ItemId = 116, Min = 1, Max = 1, Chance = 118_249 },
                        new DropItemDefinition { ItemId = 118, Min = 1, Max = 1, Chance = 59_125 }
                    ]
                }
            ],
            "deep_blue_gap_9_seed_1234" =>
            [
                new DropCategoryDefinition
                {
                    CategoryId = 0,
                    Drops = [new DropItemDefinition { ItemId = 57, Min = 1, Max = 1, Chance = 1_000_000 }]
                }
            ],
            _ => throw new InvalidOperationException($"no death fixture for {id}")
        };
    }

    static IReadOnlyList<DropItemDefinition> idSpoilDrops(string id) => id switch
    {
        "spoil_two_lines_seed_7" =>
        [
            new DropItemDefinition { ItemId = 1864, Min = 1, Max = 3, Chance = 250_000 },
            new DropItemDefinition { ItemId = 1865, Min = 1, Max = 1, Chance = 150_000 }
        ],
        _ => throw new InvalidOperationException($"no spoil fixture for {id}")
    };

    static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir, "Fineage.Backend.sln")) ||
                File.Exists(Path.Combine(dir, "data", "acis-drop-goldens.json")))
                return dir;
            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("repo root not found");
    }
}