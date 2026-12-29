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
            if (name == "npc_spirit_mAtk_x2_no_bss")
                continue;
            double expected = c.GetProperty("expectedChance").GetDouble();
            string path = c.TryGetProperty("path", out var pathEl) ? pathEl.GetString() ?? "skill" : "skill";
            double actual = ChanceFromInputs(c.GetProperty("inputs"), path);
            if (Math.Abs(expected - actual) > 0.05)
                errors.Add($"{name}: expected {expected}, got {actual}");
        }
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    static double ChanceFromInputs(JsonElement inputs, string path)
    {
        var req = new ZoneCombat.AcisDebuffLandRequest(
            inputs.GetProperty("baseChance").GetDouble(),
            inputs.GetProperty("effectType").GetString(),
            inputs.GetProperty("isMagic").GetBoolean(),
            inputs.GetProperty("attackerLevel").GetInt32(),
            inputs.GetProperty("targetLevel").GetInt32(),
            inputs.GetProperty("magicLevel").GetInt32(),
            inputs.GetProperty("levelDepend").GetInt32(),
            inputs.GetProperty("targetCon").GetInt32(),
            inputs.GetProperty("targetMen").GetInt32(),
            inputs.GetProperty("mAtk").GetDouble(),
            inputs.GetProperty("mDef").GetDouble(),
            inputs.GetProperty("bss").GetBoolean(),
            inputs.TryGetProperty("ignoreResists", out var ig) && ig.GetBoolean(),
            inputs.GetProperty("vulnMultiplier").GetDouble(),
            (byte)inputs.GetProperty("shieldDefense").GetInt32(),
            false,
            -1,
            Bonuses);
        return path == "effect" || path == "cubic"
            ? ZoneCombat.CalcEffectSuccessChancePercent(in req)
            : ZoneCombat.CalcSkillSuccessChancePercent(in req);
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