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
        public override int ClanHallId => 0;
        public override bool BehindTarget => false;
        public override bool FrontOfTarget => false;
        public override string TargetRace => TargetRaceName;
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

    [Fact]
    public void Catalog_castCondition_keys_are_supported_by_evaluator()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "data", "skills.json"));
        Assert.True(File.Exists(path), path);
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        var unsupported = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);

        foreach (var skill in doc.RootElement.GetProperty("skills").EnumerateArray())
        {
            if (!skill.TryGetProperty("castCondition", out var cc) || cc.ValueKind != JsonValueKind.Object)
                continue;
            int sid = skill.GetProperty("skillId").GetInt32();
            WalkCastCondition(cc, sid, unsupported);
        }

        Assert.True(unsupported.Count == 0,
            "Unsupported castCondition keys in skills.json: " +
            string.Join("; ", unsupported.Select(kv => $"{kv.Key} skills=[{string.Join(',', kv.Value.OrderBy(x => x))}]")));
    }

    static readonly HashSet<string> SupportedOps = new(StringComparer.OrdinalIgnoreCase)
    {
        "and", "or", "not", "using", "player", "target", "game"
    };

    static readonly HashSet<string> SupportedPlayer = new(StringComparer.OrdinalIgnoreCase)
    {
        "invsize", "weight", "hp", "mp", "charges", "chargesbylevel", "level", "levelrange", "sex", "races",
        "elementseeds", "elementseed", "elementseedcount", "activeeffectid", "activeeffectlevel",
        "activeskillid", "activeskilllevel", "insidezoneid", "insidezoneids", "cansweep", "cansummon",
        "cansummonsiegegolem", "cancreatebase", "cantakecastle", "canescape", "canresurrect", "callpc", "siegezone",
        "isridingstrider", "flying", "resting", "moving", "running", "standing", "behind", "front", "chaotic", "clanhall"
    };

    static readonly HashSet<string> SupportedTarget = new(StringComparer.OrdinalIgnoreCase)
    {
        "race", "npcids", "npctype", "mypartyexceptme", "activeskillid"
    };

    static readonly HashSet<string> SupportedGame = new(StringComparer.OrdinalIgnoreCase) { "time" };

    static void WalkCastCondition(JsonElement node, int skillId, Dictionary<string, HashSet<int>> unsupported)
    {
        if (node.ValueKind != JsonValueKind.Object)
            return;
        string op = node.TryGetProperty("op", out var opEl) ? (opEl.GetString() ?? "").Trim() : "";
        if (op.Length == 0 || !SupportedOps.Contains(op))
            Note(unsupported, $"op:{op}", skillId);

        switch (op.ToLowerInvariant())
        {
            case "and":
            case "or":
                if (node.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                {
                    foreach (var child in items.EnumerateArray())
                        WalkCastCondition(child, skillId, unsupported);
                }
                break;
            case "not":
                if (node.TryGetProperty("item", out var item))
                    WalkCastCondition(item, skillId, unsupported);
                break;
            case "player":
                foreach (var prop in node.EnumerateObject())
                {
                    if (prop.NameEquals("op"))
                        continue;
                    if (!SupportedPlayer.Contains(prop.Name))
                        Note(unsupported, $"player.{prop.Name}", skillId);
                }
                break;
            case "target":
                foreach (var prop in node.EnumerateObject())
                {
                    if (prop.NameEquals("op"))
                        continue;
                    if (!SupportedTarget.Contains(prop.Name))
                        Note(unsupported, $"target.{prop.Name}", skillId);
                }
                break;
            case "game":
                foreach (var prop in node.EnumerateObject())
                {
                    if (prop.NameEquals("op"))
                        continue;
                    if (!SupportedGame.Contains(prop.Name))
                        Note(unsupported, $"game.{prop.Name}", skillId);
                }
                break;
        }
    }

    static void Note(Dictionary<string, HashSet<int>> unsupported, string key, int skillId)
    {
        if (!unsupported.TryGetValue(key, out var set))
        {
            set = [];
            unsupported[key] = set;
        }
        set.Add(skillId);
    }

    [Fact]
    public void Catalog_loads_castCondition_from_skills_json()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "data", "skills.json"));
        Assert.True(File.Exists(path), path);
        var cat = SkillCatalog.Load(path);
        var strike = cat.Find(49);
        Assert.NotNull(strike);
        Assert.NotNull(strike!.CastCondition);
    }
}