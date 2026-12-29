using System.Text.Json;
using Fineage.Game;
using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Pinned aCis debuff land-rate goldens from <c>tools/acis-debuff-land-oracle</c>.</summary>
public sealed class AcisDebuffLandGoldenTests
{
    static readonly StatBonusTable Bonuses = GameData.LoadDefault().Classes!.StatBonuses;
    static readonly string Root = RepoRoot();
    static readonly JsonDocument Goldens = JsonDocument.Parse(
        File.ReadAllText(Path.Combine(Root, "data", "acis-debuff-land-goldens.json")));

    [Fact]
    public void Oracle_cases_match_csharp_formulas()
    {
        var cases = Goldens.RootElement.GetProperty("cases");
        var errors = new List<string>();
        foreach (var c in cases.EnumerateArray())
        {
            string name = c.GetProperty("name").GetString()!;
            double expected = c.GetProperty("expectedChance").GetDouble();
            double actual = OracleCaseChance(name);
            if (Math.Abs(expected - actual) > 0.05)
                errors.Add($"{name}: expected {expected}, got {actual}");
        }
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    static double OracleCaseChance(string name) => name switch
    {
        "4038_npc_vs_player80_lvl1" => Land(80, "DEBUFF", 36, 80, 10, 1, 43, 25, 120, 400, false, false, 1, 0),
        "1206_low_ml_vs80_levelDepend2" => Land(80, "DEBUFF", 36, 80, 14, 2, 43, 25, 90, 400, false, false, 1, 0),
        "1290_blizzard_per_effect" => Land(80, "DEBUFF", 80, 80, 70, 0, 43, 40, 600, 350, false, false, 1, 0),
        "bss_doubles_inside_sqrt" => Land(80, "DEBUFF", 80, 80, 70, 1, 43, 40, 200, 200, true, false, 1, 0),
        "sps_same_as_none_land_mod" => Land(80, "DEBUFF", 80, 80, 70, 1, 43, 40, 200, 200, false, false, 1, 0),
        "ignore_resists_base_only" => Land(80, "DEBUFF", 80, 80, 70, 2, 43, 40, 50, 900, true, true, 0.5, 0),
        "vuln_poison_resist_70pct" => Land(80, "POISON", 80, 80, 70, 1, 43, 40, 200, 200, false, false, 0.7, 0),
        "perfect_shield_blocks" => Land(80, "DEBUFF", 80, 80, 70, 1, 43, 40, 200, 200, false, false, 1, 2),
        "clamp_min_1" => Land(1, "DEBUFF", 1, 80, 1, 2, 43, 40, 10, 900, false, false, 0.01, 0),
        "clamp_max_99" => Land(99, "DEBUFF", 80, 1, 70, 2, 43, 40, 900, 50, true, false, 2, 0),
        "npc_spirit_mAtk_x2_no_bss" => Land(80, "DEBUFF", 36, 80, 10, 1, 43, 25, 240, 400, false, false, 1, 0),
        "cubic_own_mAtk_not_owner" => Land(60, "POISON", 80, 80, 70, 1, 43, 40, 45, 300, false, false, 1, 0),
        _ => throw new InvalidOperationException($"unknown case {name}")
    };

    static double Land(
        double baseChance, string type, int atk, int tgt, int ml, int lvlDep, int con, int men,
        double mAtk, double mDef, bool bss, bool ignoreResists, double vuln, byte shld)
    {
        var req = new ZoneCombat.AcisDebuffLandRequest(
            baseChance, type, true, atk, tgt, ml, lvlDep, con, men, mAtk, mDef, bss, ignoreResists, vuln, shld,
            false, -1, Bonuses);
        return ZoneCombat.AcisDebuffLandChancePercent(in req);
    }

    static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && dir != null; i++)
        {
            if (File.Exists(Path.Combine(dir, "data", "acis-debuff-land-goldens.json")))
                return dir;
            dir = Directory.GetParent(dir)?.FullName;
        }
        throw new FileNotFoundException("repo root");
    }
}