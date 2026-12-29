using System.Collections.Frozen;
using System.Text.Json;
using Fineage.Game.Services;

namespace Fineage.Game.Skills;

/// <summary>Pinned aCis audit rows for land-rate routing (PR B2).</summary>
public static class AcisDebuffLandCatalog
{
    static readonly FrozenSet<int> ServerForceApplySkillIds;
    static readonly FrozenDictionary<int, bool> RollsSkillSuccessById;
    static readonly FrozenDictionary<int, string> AcisSkillTypeById;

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
        {
            ServerForceApplySkillIds = new HashSet<int> { 4215, 4515, 4140 }.ToFrozenSet();
            RollsSkillSuccessById = FrozenDictionary<int, bool>.Empty;
            AcisSkillTypeById = FrozenDictionary<int, string>.Empty;
            return;
        }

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
        if (RollsSkillSuccessById.TryGetValue(skill.SkillId, out bool pinned))
            return pinned;
        string skillType = AcisSkillTypeById.TryGetValue(skill.SkillId, out var pinnedType)
            ? pinnedType
            : "";
        if (skillType.Length > 0 && NoSkillRollSkillTypes.Contains(skillType))
            return false;
        return true;
    }
}