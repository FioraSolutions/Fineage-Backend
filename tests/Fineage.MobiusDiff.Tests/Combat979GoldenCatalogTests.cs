using Fineage.MobiusDiff;
using Xunit;

namespace Fineage.MobiusDiff.Tests;

/// <summary>
/// #979 acceptance: every committed Mobius differential combat scenario has an oracle on disk and is
/// exercised by a matrix or harness test class (no orphan goldens).
/// </summary>
public sealed class Combat979GoldenCatalogTests
{
    static readonly string Root = RepoPaths.FindRoot();
    static readonly string ScenarioDir = Path.Combine(Root, "tools", "Fineage.MobiusDiff", "scenarios");

    static readonly HashSet<string> Covered = new(StringComparer.Ordinal)
    {
        // PhysAutoMatrixTests
        "phys-auto-p2m-sword", "phys-auto-p2m-blunt", "phys-auto-p2m-dagger", "phys-auto-p2m-pole",
        "phys-auto-p2m-bow", "phys-auto-p2m-fist", "phys-auto-p2m-dual", "phys-auto-p2m-bigsword",
        "phys-auto-p2m-bigblunt", "phys-auto-p2p-sword-shield", "phys-auto-m2p-gremlin",
        "phys-auto-s2m-kat", "phys-auto-m2s-gremlin-kat", "phys-auto-p2s-sword-kat",
        "phys-auto-p2m-sword-lv1", "phys-auto-p2m-sword-alligator",
        // AttrStatsMatrixTests
        "stats-human-fighter-40", "stats-human-mystic-40", "stats-elven-fighter-40", "stats-elven-mystic-40",
        "stats-dark-fighter-40", "stats-dark-mystic-40", "stats-orc-fighter-40", "stats-orc-mystic-40",
        "stats-dwarf-fighter-40", "stats-human-fighter-1", "stats-human-mystic-1",
        "stats-human-fighter-40-enchant4", "stats-human-fighter-40-passives",
        // MagicMatrixTests
        "magic-human-mystic-40-windstrike5-gremlin", "magic-human-mystic-40-hydroblast1-validus",
        "magic-human-mystic-40-flamestrike1-skeleton-guard", "magic-human-mystic-40-unarmed-windstrike5",
        "magic-elven-mystic-20-icebolt6-basilisk", "magic-dark-mystic-40-blaze1-critpower",
        "magic-human-mystic-40-windstrike5-vs-player",
        // BlowLethalMatrixTests
        "blow-rogue-40-backstab3-gremlin", "blow-rogue-40-backstab3-oelmahum-lethal-gate",
        "blow-rogue-40-mortalblow12-skeleton-guard", "blow-rogue-40-deadlyblow10-golem-focus-death",
        "blow-rogue-40-lethalblow-vs-raid-kutus",
        // NpcStatsMatrixTests
        "npc-stats-gremlin-l1", "npc-stats-ant-recruit-l33", "npc-stats-alligator-l40",
        "npc-stats-validus-l46", "npc-stats-hall-keeper-captain-l83", "npc-stats-greyclaw-kutus-raid-l23",
        "npc-stats-turek-archer-int41-l29", "npc-stats-doll-blader-men25-l58",
        // DifferentialHarnessTests pilots
        "physical-attack-human-fighter-40", "physical-stats-human-fighter-40", "cp-reducehp-human-fighter-40",
    };

    [Fact]
    public void Every_combat_scenario_json_is_registered_and_has_a_committed_oracle()
    {
        var ids = Directory.GetFiles(ScenarioDir, "*.json")
            .Select(path => Path.GetFileNameWithoutExtension(path))
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(52, ids.Length);

        var missingRegistration = ids.Where(id => !Covered.Contains(id)).ToArray();
        Assert.True(missingRegistration.Length == 0,
            "Add new scenarios to a matrix test and Combat979GoldenCatalogTests.Covered:\n" +
            string.Join("\n", missingRegistration));

        var extraRegistration = Covered.Where(id => !ids.Contains(id, StringComparer.Ordinal)).ToArray();
        Assert.True(extraRegistration.Length == 0,
            "Covered lists scenario ids that are not on disk:\n" + string.Join("\n", extraRegistration));

        foreach (string id in ids)
        {
            var scenario = ScenarioJson.Load(Path.Combine(ScenarioDir, id + ".json"));
            string oraclePath = Path.Combine(Root, scenario.Oracle.Golden);
            Assert.True(File.Exists(oraclePath), $"missing oracle for {id}: {scenario.Oracle.Golden}");
            Assert.NotEqual(string.Empty, scenario.Oracle.Kind);
        }
    }
}