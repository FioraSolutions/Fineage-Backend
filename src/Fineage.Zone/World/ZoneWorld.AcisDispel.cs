using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Fineage.Zone.Skills;

namespace Fineage.Zone.World;

/// <summary>aCis Interlude C6 Cancel / CANCEL_DEBUFF / bane dispel (FIN-1046 PR2).</summary>
public sealed partial class ZoneWorld
{
    ZoneAbnormals.AcisDispelSkillLookup AcisDispelLookup =>
        ZoneAbnormals.CreateDispelLookup(id => _game.Skills.Find(id));

    /// <summary>Mobius rows + aCis skill types share one cancel pipeline.</summary>
    int ApplyDispelByCategoryForSkill(
        ZoneEntity caster,
        ZoneEntity target,
        int skillId,
        int cancelMagicLevel,
        int cancelSkillLevel = 1)
    {
        var template = _game.Skills.Find(skillId);
        if (template != null && UsesAcisDispelSkillType(template))
            return ApplyAcisDispelForSkill(caster, target, template, cancelSkillLevel, cancelMagicLevel);

        if (!_skillEffects.TryDispelByCategoryRows(skillId, out var rows))
            return 0;
        int total = 0;
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.Slot))
                continue;
            bool wantDebuff = string.Equals(row.Slot, "debuff", StringComparison.OrdinalIgnoreCase);
            bool wantBuff = string.Equals(row.Slot, "buff", StringComparison.OrdinalIgnoreCase);
            if (!wantDebuff && !wantBuff)
                continue;
            int max = row.Max > 0 ? row.Max : 1;
            if (wantDebuff)
                total += ApplyAcisDebuffDispel(caster, target, cancelMagicLevel, max);
            else
                total += ApplyAcisBuffDispel(caster, target, template, cancelSkillLevel, cancelMagicLevel, max);
        }

        return total;
    }

    static bool UsesAcisDispelSkillType(SkillDefinition template)
    {
        string t = template.AcisSkillType;
        return t is "CANCEL" or "CANCEL_DEBUFF" or "WARRIOR_BANE" or "MAGE_BANE";
    }

    int ApplyAcisDispelForSkill(
        ZoneEntity caster,
        ZoneEntity target,
        SkillDefinition template,
        int cancelSkillLevel,
        int cancelMagicLevel)
    {
        long now = NowUnixMs();
        var rnd = Rng(_combatRandom, caster);
        int cap = ZoneCombat.AcisMaxNegatedCap(template.MaxNegatedEffects);
        if (string.Equals(template.AcisSkillType, "CANCEL_DEBUFF", StringComparison.OrdinalIgnoreCase))
        {
            double vuln = TargetAcisVulnMultiplier(target, "DEBUFF", template.Trait);
            return ZoneAbnormals.AcisCancelDebuffs(
                target.Abnormals, cap, cancelMagicLevel, vuln, now, rnd, AcisDispelLookup);
        }

        double skillPower = template.EffectPowerAt(cancelSkillLevel);
        if (skillPower <= 0)
        {
            throw new InvalidOperationException(
                $"skill {template.SkillId} lv{cancelSkillLevel} missing effectPower for aCis {template.AcisSkillType} dispel");
        }

        var (minRate, maxRate) = ZoneCombat.AcisCancelRateBounds(template.AcisSkillType);
        double cancelVuln = TargetAcisVulnMultiplier(target, "CANCEL", template.Trait);
        return ZoneAbnormals.AcisCancelBuffs(
            target.Abnormals,
            cap,
            cancelMagicLevel,
            skillPower,
            cancelVuln,
            minRate,
            maxRate,
            now,
            rnd,
            AcisDispelLookup);
    }

    int ApplyAcisBuffDispel(
        ZoneEntity caster,
        ZoneEntity target,
        SkillDefinition? cancelTemplate,
        int cancelSkillLevel,
        int cancelMagicLevel,
        int maxRemove)
    {
        long now = NowUnixMs();
        var rnd = Rng(_combatRandom, caster);
        var (minRate, maxRate) = ZoneCombat.AcisCancelRateBounds(cancelTemplate?.AcisSkillType ?? "CANCEL");
        double skillPower = cancelTemplate?.EffectPowerAt(cancelSkillLevel) ?? 80;
        if (skillPower <= 0)
        {
            throw new InvalidOperationException(
                $"buff dispel for skill {(cancelTemplate?.SkillId ?? 0)} missing effectPower");
        }

        double cancelVuln = TargetAcisVulnMultiplier(target, "CANCEL", cancelTemplate?.Trait ?? "");
        return ZoneAbnormals.AcisCancelBuffs(
            target.Abnormals,
            maxRemove,
            cancelMagicLevel,
            skillPower,
            cancelVuln,
            minRate,
            maxRate,
            now,
            rnd,
            AcisDispelLookup);
    }

    int ApplyAcisDebuffDispel(ZoneEntity caster, ZoneEntity target, int cancelMagicLevel, int maxRemove)
    {
        long now = NowUnixMs();
        var rnd = Rng(_combatRandom, caster);
        double vuln = TargetAcisVulnMultiplier(target, "DEBUFF", "");
        return ZoneAbnormals.AcisCancelDebuffs(
            target.Abnormals, maxRemove, cancelMagicLevel, vuln, now, rnd, AcisDispelLookup);
    }

    int ApplyDispelByCategory(
        ZoneEntity caster,
        ZoneEntity target,
        string slot,
        int rate,
        int max,
        int cancelMagicLevel,
        int cancelSkillId = 0,
        int cancelSkillLevel = 1)
    {
        var template = cancelSkillId > 0 ? _game.Skills.Find(cancelSkillId) : null;
        bool wantDebuff = string.Equals(slot, "debuff", StringComparison.OrdinalIgnoreCase);
        bool wantBuff = string.Equals(slot, "buff", StringComparison.OrdinalIgnoreCase);
        if (wantDebuff)
            return ApplyAcisDebuffDispel(caster, target, cancelMagicLevel, max);
        if (wantBuff)
            return ApplyAcisBuffDispel(caster, target, template, cancelSkillLevel, cancelMagicLevel, max);
        return 0;
    }
}