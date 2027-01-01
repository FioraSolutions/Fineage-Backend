namespace Fineage.QaBots.Oracle;

public readonly record struct HuntingGround(
    string Id,
    string Label,
    int MinPlayerLevel,
    int MaxPlayerLevel,
    string StarterVillage,
    int HuntAnchorX,
    int HuntAnchorY,
    int HuntAnchorZ,
    IReadOnlyList<int> MobNpcIds,
    IReadOnlyList<string> FineageSpawnFiles);

/// <summary>
/// Curated hunting bands for QA grind scenarios (starter villages → mid zones). Mob templates are aCis-only;
/// optional Fineage spawn files verify deployment ids only (not reward stats).
/// </summary>
public static class HuntingGroundCatalog
{
    public static IReadOnlyList<HuntingGround> All { get; } =
    [
        new(
            "ti_gremlins",
            "Talking Island — Gremlins",
            1,
            5,
            "Talking Island",
            -71338,
            258271,
            -3104,
            [20001],
            ["spawns/ti_village_road.json", "spawns/ti_cedric_training_hall.json"]),
        new(
            "ti_einhovant_outskirts",
            "Talking Island — Einhovant outdoor keltirs",
            1,
            5,
            "Talking Island",
            -86706,
            252106,
            -3716,
            [20481, 20120, 20544],
            ["spawns/ti_monsters.json"]),
        new(
            "elven_starting",
            "Elven starting forest",
            4,
            12,
            "Elven Village",
            46077,
            40688,
            -3450,
            [20469, 20509],
            ["spawns/elven_starting.json"]),
        new(
            "dark_elf_starting",
            "Dark Elven starting area",
            2,
            10,
            "Dark Elven Village",
            12447,
            16576,
            -4584,
            [20456, 20003],
            ["spawns/dark_elf_starting.json"]),
        new(
            "dwarf_starting",
            "Dwarven starting tunnels",
            2,
            8,
            "Dwarven Village",
            116599,
            -181616,
            -1344,
            [20533, 20539],
            ["spawns/dwarven_starting.json"]),
        new(
            "orc_starting",
            "Orc starting valley",
            1,
            8,
            "Orc Village",
            -57652,
            -113136,
            -672,
            [20531],
            ["spawns/orc_starting.json"]),
        new(
            "gludin_wasteland",
            "Wasteland (Gludio)",
            20,
            28,
            "Gludin",
            -19120,
            136816,
            -3760,
            [20063],
            ["spawns/others_21_21.json"]),
        new(
            "cruma_marshlands",
            "Cruma Marshlands",
            25,
            34,
            "Dion",
            5106,
            126644,
            -3664,
            [20157],
            ["spawns/dion_cruma_marshlands.json"]),
    ];

    public static bool TryGet(string groundId, out HuntingGround ground)
    {
        foreach (var candidate in All)
        {
            if (string.Equals(candidate.Id, groundId, StringComparison.OrdinalIgnoreCase))
            {
                ground = candidate;
                return true;
            }
        }

        ground = default;
        return false;
    }

    public static void ValidateInvariants(string repoRoot, AcisNpcXmlIndex? npcIndex = null)
    {
        npcIndex ??= new AcisNpcXmlIndex(repoRoot);
        string spawnRoot = Path.Combine(repoRoot, "data", "spawns");
        var errors = new List<string>();
        foreach (var ground in All)
        {
            if (ground.MobNpcIds.Count == 0)
                errors.Add($"{ground.Id}: no mob npc ids");
            foreach (int mobId in ground.MobNpcIds)
            {
                if (!npcIndex.TryGet(mobId, out var mob))
                {
                    errors.Add($"{ground.Id}: mob {mobId} missing from aCis npc xml");
                    continue;
                }

                if (mob.Level > ground.MaxPlayerLevel + 5)
                    errors.Add($"{ground.Id}: mob {mobId} level {mob.Level} too high for band max {ground.MaxPlayerLevel}");
                if (mob.Exp <= 0 && mob.Type.Contains("Monster", StringComparison.OrdinalIgnoreCase))
                    errors.Add($"{ground.Id}: mob {mobId} has no aCis exp reward");
            }

            foreach (string rel in ground.FineageSpawnFiles)
            {
                string path = Path.Combine(spawnRoot, Path.GetFileName(rel));
                if (!File.Exists(path))
                {
                    errors.Add($"{ground.Id}: spawn file missing {rel}");
                    continue;
                }

                string text = File.ReadAllText(path);
                if (!ground.MobNpcIds.Any(id => text.Contains($"\"npcId\": {id}", StringComparison.Ordinal) ||
                                                text.Contains($"\"npcId\":{id}", StringComparison.Ordinal)))
                    errors.Add($"{ground.Id}: spawn {rel} lists none of [{string.Join(", ", ground.MobNpcIds)}]");
            }
        }

        if (errors.Count > 0)
            throw new InvalidOperationException("HuntingGroundCatalog invariants failed:\n- " + string.Join("\n- ", errors));
    }
}