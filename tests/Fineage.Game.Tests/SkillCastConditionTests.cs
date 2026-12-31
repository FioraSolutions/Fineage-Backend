using System.Text.Json;
using Fineage.Game;
using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class SkillCastConditionTests
{
    sealed class TestCtx : SkillCastConditionContext
    {
        public string[]? Kinds;
        public int Used;
        public int Limit = 80;
        public int LoadPct = 50;
        public string TargetRaceName = "";
        public override void LogUnsupported(string message) { }
        public int SkillLevelValue { get; set; } = 1;
        public override int SkillLevel => SkillLevelValue;
        public override bool UsingKinds(string[] kinds) => Kinds != null && kinds.Any(k => Kinds.Contains(k));
        public override bool UsingSlot(string[] slots) => false;
        public override int InventoryUsedSlots => Used;
        public override int InventoryLimit => Limit;
        public override int LoadPercent => LoadPct;
        public int HpPercentValue { get; set; } = 100;
        public override int HpPercent => HpPercentValue;
        public override int MpPercent => 100;
        public int SoulChargesValue { get; set; }
        public override int SoulCharges => SoulChargesValue;
        public override int Level => 20;
        public override int Sex => 0;
        public override string RaceName => "HUMAN";
        public int ElementSeedTotalValue { get; set; }
        public Dictionary<string, int> ElementSeeds { get; } = new(StringComparer.OrdinalIgnoreCase);
        public override int ElementSeedTotal => ElementSeedTotalValue;
        public override int ElementSeedCount(string element) =>
            ElementSeeds.TryGetValue(element, out int n) ? n : 0;
        public override int ElementSeedPower(int seedIndex) =>
            seedIndex switch
            {
                0 => ElementSeeds.GetValueOrDefault("FIRE"),
                1 => ElementSeeds.GetValueOrDefault("WATER"),
                2 => ElementSeeds.GetValueOrDefault("WIND"),
                _ => 0
            };
        public int SpellForce { get; set; }
        public int BattleForce { get; set; }
        public override int SpellForceLevel => SpellForce;
        public override int BattleForceLevel => BattleForce;
        public bool Olympiad { get; set; }
        public override bool InOlympiadMode => Olympiad;
        public bool RidingValue { get; set; }
        public override bool Riding => RidingValue;
        public override bool HasActiveEffect(int skillId, int level) => false;
        public override bool HasActiveSkill(int skillId, int level) => false;
        public HashSet<int> InsideZones = [];
        public override bool InsideZone(int zoneId) => InsideZones.Contains(zoneId);
        public override bool CanSweep() => false;
        public override bool CanSummon() => false;
        public override bool HasSummon => false;
        public override bool CanSummonSiegeGolem() => false;
        public override bool CanCreateSiegeBase() => false;
        public override bool CanTakeCastle() => false;
        public bool CanEscapeValue { get; set; }
        public override bool CanEscape() => CanEscapeValue;
        public override bool CanResurrect() => false;
        public override bool CanCallPc() => false;
        public override bool InSiegeZone() => false;
        public override bool RidingStrider => false;
        public override bool Flying => false;
        public override bool Resting => false;
        public override bool Moving => false;
        public override bool Running => false;
        public override bool Standing => true;
        public override bool Chaotic => false;
        public override bool InClan => InClanValue;
        public bool InClanValue { get; set; }
        public int ClanHallIdValue { get; set; }
        public override int ClanHallId => ClanHallIdValue;
        public override bool BehindTarget => false;
        public override bool FrontOfTarget => false;
        public override string TargetRace => TargetRaceName;
        public int TargetRaceIdValue { get; set; } = -1;
        public override int TargetRaceId => TargetRaceIdValue;
        public int TargetHpPercentValue { get; set; } = 100;
        public override int TargetHpPercent => TargetHpPercentValue;
        public override int TargetNpcId => 0;
        public override string TargetNpcType => "";
        public override bool TargetIsPartyMateExceptSelf => false;
        public override bool TargetHasActiveSkill(int skillId) => false;
        public override bool IsNight => false;
    }

    [Fact]
    public void And_requires_both_using_and_invSize()
    {
        var json = """
        {"op":"and","items":[
          {"op":"using","kinds":["DAGGER"]},
          {"op":"player","invsize":10}
        ]}
        """;
        var cond = SkillCastCondition.Parse(JsonDocument.Parse(json).RootElement);
        var ctx = new TestCtx { Kinds = ["DAGGER"], Used = 65, Limit = 80 };
        Assert.True(SkillCastConditionEvaluator.Met(cond, ctx));
        ctx.Used = 71;
        Assert.False(SkillCastConditionEvaluator.Met(cond, ctx));
    }

    [Fact]
    public void Target_race_undead_gate()
    {
        var json = """{"op":"target","race":"UNDEAD"}""";
        var cond = SkillCastCondition.Parse(JsonDocument.Parse(json).RootElement);
        var ctx = new TestCtx { TargetRaceName = "UNDEAD" };
        Assert.True(SkillCastConditionEvaluator.Met(cond, ctx));
        ctx.TargetRaceName = "HUMANOID";
        Assert.False(SkillCastConditionEvaluator.Met(cond, ctx));
    }

    [Fact]
    public void Player_clanhall_minus_one_means_any_owned_hideout()
    {
        var json = """{"op":"player","clanhall":-1}""";
        var cond = SkillCastCondition.Parse(JsonDocument.Parse(json).RootElement);
        var ctx = new TestCtx { InClanValue = true, ClanHallIdValue = 28 };
        Assert.True(SkillCastConditionEvaluator.Met(cond, ctx));
        ctx.ClanHallIdValue = 0;
        Assert.False(SkillCastConditionEvaluator.Met(cond, ctx));
        ctx.InClanValue = false;
        Assert.False(SkillCastConditionEvaluator.Met(cond, ctx));
    }

    [Fact]
    public void Player_hp_gate_refuses_above_threshold()
    {
        var json = """{"op":"player","hp":30}""";
        var cond = SkillCastCondition.Parse(JsonDocument.Parse(json).RootElement);
        var ctx = new TestCtx();
        ctx.HpPercentValue = 100;
        Assert.False(SkillCastConditionEvaluator.Met(cond, ctx));
        ctx.HpPercentValue = 25;
        Assert.True(SkillCastConditionEvaluator.Met(cond, ctx));
    }

    [Fact]
    public void Charges_by_level_uses_skill_level_index()
    {
        var json = """{"op":"player","chargesByLevel":[2,3]}""";
        var cond = SkillCastCondition.Parse(JsonDocument.Parse(json).RootElement);
        var ctx = new TestCtx { SkillLevelValue = 1, SoulChargesValue = 2 };
        Assert.True(SkillCastConditionEvaluator.Met(cond, ctx));
        ctx.SoulChargesValue = 1;
        Assert.False(SkillCastConditionEvaluator.Met(cond, ctx));
        ctx.SkillLevelValue = 2;
        ctx.SoulChargesValue = 2;
        Assert.False(SkillCastConditionEvaluator.Met(cond, ctx));
        ctx.SoulChargesValue = 3;
        Assert.True(SkillCastConditionEvaluator.Met(cond, ctx));
    }

    [Fact]
    public void Charge_spend_skips_not_player_cap_gate()
    {
        var json = """
        {"op":"not","item":{"op":"player","chargesByLevel":[1,2,3,4,5,6,7]}}
        """;
        var cond = SkillCastCondition.Parse(JsonDocument.Parse(json).RootElement);
        Assert.Equal(0, SkillCastConditionCharges.Required(cond, 7));
    }

    [Fact]
    public void Charge_spend_counts_positive_player_gate()
    {
        var json = """{"op":"player","charges":2}""";
        var cond = SkillCastCondition.Parse(JsonDocument.Parse(json).RootElement);
        Assert.Equal(2, SkillCastConditionCharges.Required(cond));
    }

    [Fact]
    public void Not_charges_by_level_blocks_at_cap_aCis_focus_family()
    {
        var json = """
        {"op":"not","item":{"op":"player","chargesByLevel":[1,2,3,4,5,6,7]}}
        """;
        var cond = SkillCastCondition.Parse(JsonDocument.Parse(json).RootElement);
        var ctx = new TestCtx { SkillLevelValue = 7, SoulChargesValue = 7 };
        Assert.False(SkillCastConditionEvaluator.Met(cond, ctx));
        ctx.SoulChargesValue = 6;
        Assert.True(SkillCastConditionEvaluator.Met(cond, ctx));
        ctx.SkillLevelValue = 1;
        ctx.SoulChargesValue = 1;
        Assert.False(SkillCastConditionEvaluator.Met(cond, ctx));
    }

    [Fact]
    public void Or_accepts_either_branch()
    {
        var json = """
        {"op":"or","items":[
          {"op":"using","kinds":["BOW"]},
          {"op":"using","kinds":["DAGGER"]}
        ]}
        """;
        var cond = SkillCastCondition.Parse(JsonDocument.Parse(json).RootElement);
        var ctx = new TestCtx { Kinds = ["DAGGER"] };
        Assert.True(SkillCastConditionEvaluator.Met(cond, ctx));
        ctx.Kinds = ["SWORD"];
        Assert.False(SkillCastConditionEvaluator.Met(cond, ctx));
    }

    [Fact]
    public void Not_insideZoneIds_refuses_when_caster_is_in_any_listed_zone()
    {
        var json = """
        {"op":"and","items":[
          {"op":"player","canescape":true},
          {"op":"not","item":{"op":"player","insideZoneIds":[10501,10502,10503]}}
        ]}
        """;
        var cond = SkillCastCondition.Parse(JsonDocument.Parse(json).RootElement);
        var ctx = new TestCtx { CanEscapeValue = true, InsideZones = [10502] };
        Assert.False(SkillCastConditionEvaluator.Met(cond, ctx));
        ctx.InsideZones = [];
        Assert.True(SkillCastConditionEvaluator.Met(cond, ctx));
    }

    [Fact]
    public void InsideZoneIds_matches_any_id_in_the_list()
    {
        var json = """{"op":"player","insideZoneIds":[10501,10508]}""";
        var cond = SkillCastCondition.Parse(JsonDocument.Parse(json).RootElement);
        var ctx = new TestCtx { InsideZones = [10508] };
        Assert.True(SkillCastConditionEvaluator.Met(cond, ctx));
        ctx.InsideZones = [2234];
        Assert.False(SkillCastConditionEvaluator.Met(cond, ctx));
    }

    [Fact]
    public void Player_elementSeed_and_elementSeedCount_gate_by_element_count()
    {
        var json = """{"op":"player","elementSeed":"WATER","elementSeedCount":2}""";
        var cond = SkillCastCondition.Parse(JsonDocument.Parse(json).RootElement);
        var ctx = new TestCtx();
        ctx.ElementSeeds["WATER"] = 2;
        Assert.True(SkillCastConditionEvaluator.Met(cond, ctx));
        ctx.ElementSeeds["WATER"] = 1;
        Assert.False(SkillCastConditionEvaluator.Met(cond, ctx));
    }

    [Fact]
    public void Element_seed_require_matches_acis_various_and_any()
    {
        var json = """{"op":"player","elementSeedRequire":[0,0,0,2,0]}""";
        var cond = SkillCastCondition.Parse(JsonDocument.Parse(json).RootElement);
        var ctx = new TestCtx();
        ctx.ElementSeeds["FIRE"] = 1;
        ctx.ElementSeeds["WATER"] = 1;
        Assert.True(SkillCastConditionEvaluator.Met(cond, ctx));
        ctx.ElementSeeds.Clear();
        ctx.ElementSeeds["WATER"] = 2;
        Assert.False(SkillCastConditionEvaluator.Met(cond, ctx));
        var anyJson = """{"op":"player","elementSeedRequire":[0,0,0,0,4]}""";
        var anyCond = SkillCastCondition.Parse(JsonDocument.Parse(anyJson).RootElement);
        ctx.ElementSeeds.Clear();
        ctx.ElementSeeds["WATER"] = 4;
        Assert.True(SkillCastConditionEvaluator.Met(anyCond, ctx));
        ctx.ElementSeeds["WATER"] = 3;
        Assert.False(SkillCastConditionEvaluator.Met(anyCond, ctx));
    }

    [Fact]
    public void And_element_seed_pair_requires_both_elements()
    {
        var json = """
        {"op":"and","items":[
          {"op":"player","elementSeed":"FIRE","elementSeedCount":1},
          {"op":"player","elementSeed":"WIND","elementSeedCount":1}
        ]}
        """;
        var cond = SkillCastCondition.Parse(JsonDocument.Parse(json).RootElement);
        var ctx = new TestCtx();
        ctx.ElementSeeds["FIRE"] = 1;
        ctx.ElementSeeds["WIND"] = 1;
        Assert.True(SkillCastConditionEvaluator.Met(cond, ctx));
        ctx.ElementSeeds.Remove("WIND");
        Assert.False(SkillCastConditionEvaluator.Met(cond, ctx));
    }

    /// <summary>Permissive facts so catalog walk only fails on <see cref="SkillCastConditionContext.LogUnsupported"/>.</summary>
    sealed class CatalogScanCtx : SkillCastConditionContext
    {
        public List<string> UnsupportedLog { get; } = [];
        public override void LogUnsupported(string message) => UnsupportedLog.Add(message);
        public override int SkillLevel => 20;
        public override bool UsingKinds(string[] kinds) => true;
        public override bool UsingSlot(string[] slots) => true;
        public override int InventoryUsedSlots => 0;
        public override int InventoryLimit => 200;
        public override int LoadPercent => 0;
        public override int HpPercent => 0;
        public override int MpPercent => 0;
        public override int SoulCharges => 999;
        public override int Level => 99;
        public override int Sex => 0;
        public override string RaceName => "HUMAN";
        public override int ElementSeedTotal => 99;
        public override int ElementSeedCount(string element) => 99;
        public override int ElementSeedPower(int seedIndex) => 99;
        public override int SpellForceLevel => 99;
        public override int BattleForceLevel => 99;
        public override bool InOlympiadMode => false;
        public override bool Riding => false;
        public override bool HasActiveEffect(int skillId, int level) => true;
        public override bool HasActiveSkill(int skillId, int level) => true;
        public override bool InsideZone(int zoneId) => true;
        public override bool CanSweep() => true;
        public override bool CanSummon() => true;
        public override bool HasSummon => false;
        public override bool CanSummonSiegeGolem() => true;
        public override bool CanCreateSiegeBase() => true;
        public override bool CanTakeCastle() => true;
        public override bool CanEscape() => true;
        public override bool CanResurrect() => true;
        public override bool CanCallPc() => true;
        public override bool InSiegeZone() => false;
        public override bool RidingStrider => false;
        public override bool Flying => false;
        public override bool Resting => false;
        public override bool Moving => false;
        public override bool Running => false;
        public override bool Standing => true;
        public override bool Chaotic => false;
        public override bool InClan => false;
        public override int ClanHallId => 0;
        public override bool BehindTarget => true;
        public override bool FrontOfTarget => true;
        public override string TargetRace => "UNDEAD";
        public override int TargetRaceId => 8;
        public override int TargetHpPercent => 50;
        public override int TargetNpcId => 1;
        public override string TargetNpcType => "Monster";
        public override bool TargetIsPartyMateExceptSelf => false;
        public override bool TargetHasActiveSkill(int skillId) => true;
        public override bool IsNight => false;
    }

    [Fact]
    public void Catalog_castCondition_trees_do_not_log_unsupported_keys_in_evaluator()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "data", "skills.json"));
        Assert.True(File.Exists(path), path);
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        var failures = new List<string>();

        foreach (var skill in doc.RootElement.GetProperty("skills").EnumerateArray())
        {
            int sid = skill.GetProperty("skillId").GetInt32();
            IEnumerable<JsonElement> conds = [];
            if (skill.TryGetProperty("castConditionBlocks", out var blocks) && blocks.ValueKind == JsonValueKind.Array)
            {
                conds = blocks.EnumerateArray()
                    .Select(b => b.TryGetProperty("condition", out var c) ? c : default)
                    .Where(c => c.ValueKind == JsonValueKind.Object);
            }
            else if (skill.TryGetProperty("castCondition", out var legacy) && legacy.ValueKind == JsonValueKind.Object)
                conds = [legacy];

            foreach (var cc in conds)
            {
                if (SkillCastCondition.Parse(cc) is not { } cond)
                {
                    failures.Add($"skillId={sid} castCondition failed to parse");
                    continue;
                }

                var ctx = new CatalogScanCtx();
                _ = SkillCastConditionEvaluator.Met(cond, ctx);
                foreach (var msg in ctx.UnsupportedLog)
                    failures.Add($"skillId={sid}: {msg}");
            }
        }

        Assert.True(failures.Count == 0,
            "SkillCastConditionEvaluator logged unsupported castCondition keys: " + string.Join("; ", failures));
    }

    [Fact]
    public void Catalog_loads_castCondition_from_skills_json()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "data", "skills.json"));
        Assert.True(File.Exists(path), path);
        var cat = SkillCatalog.Load(path);
        var focus = cat.Find(8);
        Assert.NotNull(focus);
        Assert.NotEmpty(focus!.CastConditionBlocks);
        Assert.Equal("not", focus.CastConditionBlocks[0].Condition.Op);
    }
}