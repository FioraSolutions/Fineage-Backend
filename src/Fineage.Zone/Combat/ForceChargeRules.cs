namespace Fineage.Zone.Combat;

/// <summary>
/// Mobius FocusEnergy (<c>increaseCharges(1, cap)</c>): cap from effect <c>charge</c>
/// (<c>#maxCharges</c> → skill level 1–7, or a literal).
/// </summary>
public static class ForceChargeRules
{
    /// <summary>Mobius <c>ResetChargesTask</c> — 600 s after the last charge change while stacks &gt; 0.</summary>
    public const int DecayMs = 600_000;
    public const int MaxStack = 7;
    public const int SysMsgForceIncreased = 323;
    public const int SysMsgForceMaxCapacity = 324;

    public static bool TryFindFocusEnergy(SkillEffectCatalog.Effect[] rows, out SkillEffectCatalog.Effect effect)
    {
        foreach (var row in rows)
        {
            if (row.Name.Equals("FocusEnergy", StringComparison.OrdinalIgnoreCase))
            {
                effect = row;
                return true;
            }
        }

        effect = default;
        return false;
    }

    /// <summary>
    /// Mobius applies <c>EffectScope.SELF</c> rows to the caster after the target rows
    /// (<c>Skill.activateSkill</c>). Sonic Rage (345) / Raging Force (346) carry their
    /// <c>FocusEnergy</c> in <c>&lt;selfEffects&gt;</c> next to a <c>PhysicalAttack</c> on the victim: the
    /// charge belongs to the caster while the damage belongs to the target. Rows without a scope keep the
    /// pre-scope behaviour (the only FocusEnergy skills are the SELF-target ones).
    /// </summary>
    public static bool TryFindSelfFocusEnergy(SkillEffectCatalog.Effect[] rows, out SkillEffectCatalog.Effect effect)
    {
        foreach (var row in rows)
        {
            if (row.IsSelfScope && row.Name.Equals("FocusEnergy", StringComparison.OrdinalIgnoreCase))
            {
                effect = row;
                return true;
            }
        }

        effect = default;
        return false;
    }

    /// <summary>True when the skill's FocusEnergy lands on the caster (<c>&lt;selfEffects&gt;</c>) while its combat rows land on the victim.</summary>
    public static bool HasSelfFocusEnergy(SkillEffectCatalog.Effect[] rows) => TryFindSelfFocusEnergy(rows, out _);

    public static bool TryResolveCap(SkillEffectCatalog.Effect effect, int skillId, int skillLevel, out int cap)
    {
        cap = 0;
        if (!effect.Extra.TryGetValue("charge", out var raw) || string.IsNullOrWhiteSpace(raw))
            return false;

        if (raw.StartsWith('#') || string.Equals(raw, "maxCharges", StringComparison.OrdinalIgnoreCase))
        {
            string key = raw.TrimStart('#');
            if (key.Equals("maxCharges", StringComparison.OrdinalIgnoreCase))
            {
                cap = Math.Clamp(skillLevel, 1, MaxStack);
                return true;
            }

            return false;
        }

        if (!int.TryParse(raw, out int literal) || literal <= 0)
            return false;

        cap = Math.Clamp(literal, 1, MaxStack);
        return true;
    }
}