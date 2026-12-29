using System.Collections.Frozen;
using System.Text.Json;
using Fineage.Game.Services;

namespace Fineage.Game.Skills;

/// <summary>Pinned aCis audit rows for land-rate routing (PR B2).</summary>
public static class AcisDebuffLandCatalog
{
    const int TestSkillIdMin = 99_000;
    const int TestSkillIdMax = 99_999;

    static readonly FrozenSet<int> ServerForceApplySkillIds;
    static readonly FrozenDictionary<int, bool> RollsSkillSuccessById;
    static readonly FrozenDictionary<int, string> AcisSkillTypeById;
    static readonly Lazy<CubicCatalog> CubicActions = new(CubicCatalog.LoadDefault);

    static readonly string[] NoSkillRollSkillTypes =
    [
        "AGGDAMAGE",
        "AGGREDUCE",
        "AGGREDUCE_CHAR",
        "AGGREMOVE",
        "AGGHATE",
        "AGGHATE_CHAT",
        "AGGREMOVE_CHAT",
        "NEGATE",
        "BUFF",
        "HEAL",
        "HOT",
        "MHEAL",
        "MANARECHARGE",
        "REFUEL",
    ];

    static AcisDebuffLandCatalog()
    {
        var path = TeleportCatalog.FindFile("debuff-land-rate-acis-audit.json");
        if (path == null || !File.Exists(path))
            throw new FileNotFoundException(
                "debuff-land-rate-acis-audit.json is required for aCis debuff land-rate routing", "debuff-land-rate-acis-audit.json");

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var force = new HashSet<int> { 4215, 4515, 4140 };
        var rolls = new Dictionary<int, bool>();
        var types = new Dictionary<int, string>();
        if (doc.RootElement.TryGetProperty("entries", out var entries))
        {
            foreach (var prop in entries.EnumerateObject())
            {
                if (!int.TryParse(prop.Name, out int sid))
                    continue;
                var row = prop.Value;
                if (row.TryGetProperty("serverForceApply", out var forceEl) && forceEl.GetBoolean())
                    force.Add(sid);
                if (row.TryGetProperty("acisUsesCalcSkillSuccessPath", out var rollEl))
                    rolls[sid] = rollEl.GetBoolean();
                if (row.TryGetProperty("acisSkillType", out var typeEl))
                {
                    string st = typeEl.GetString()?.Trim().ToUpperInvariant() ?? "";
                    if (st.Length > 0)
                        types[sid] = st;
                }
            }
        }

        ServerForceApplySkillIds = force.ToFrozenSet();
        RollsSkillSuccessById = rolls.ToFrozenDictionary();
        AcisSkillTypeById = types.ToFrozenDictionary();
    }

    public static bool ServerForceApply(int skillId) => ServerForceApplySkillIds.Contains(skillId);

    /// <summary>aCis runs <c>calcSkillSuccess</c> before per-effect <c>calcEffectSuccess</c> when true.</summary>
    public static bool RollsSkillSuccess(SkillDefinition skill)
    {
        if (!skill.IsDebuff || AcisDebuffLandPath.IsGuaranteed(skill))
            return false;
        if (CubicActions.Value.IsActionSkill(skill.SkillId))
            return false;
        if (skill.SkillId is >= TestSkillIdMin and <= TestSkillIdMax)
            return AcisDebuffLandPath.UsesPerEffectLand(skill);
        if (RollsSkillSuccessById.TryGetValue(skill.SkillId, out bool pinned))
            return pinned;
        if (AcisSkillTypeById.TryGetValue(skill.SkillId, out var skillType) &&
            NoSkillRollSkillTypes.Contains(skillType))
            return false;
        if (AcisDebuffLandPath.UsesPerEffectLand(skill))
            return skill.EffectPowerAt(1) > 0 && !string.IsNullOrWhiteSpace(skill.EffectType);
        return AcisDebuffLandPath.UsesSkillLevelLand(skill);
    }
}