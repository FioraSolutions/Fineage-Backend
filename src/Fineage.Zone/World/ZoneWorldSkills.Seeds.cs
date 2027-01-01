using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Fineage.Protocol;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius ElementSeed charges, <c>&lt;player&gt;</c> skill-use conditions, and Distrust (monster turns on another
/// monster). Classification is by effect / condition name, never by skill id.
/// </summary>
public sealed partial class ZoneWorld
{
    const int ElementSeedRangeMs = 5_000;
    const int DistrustSearchRange = 1100;

    /// <summary>
    /// Mobius <c>Player.addElementSeed</c>: increment the element counter and extend the shared 5s window;
    /// if the window had expired, zero every element first.
    /// </summary>
    void AddElementSeed(ZoneEntity target, string element, long now)
    {
        if (target.Kind != ZoneEntityKind.Player || string.IsNullOrWhiteSpace(element))
            return;
        element = element.ToUpperInvariant();
        if (now > target.ElementSeedWindowUntilMs)
            target.ElementSeedCounts.Clear();
        target.ElementSeedCounts.TryGetValue(element, out int count);
        target.ElementSeedCounts[element] = count + 1;
        target.ElementSeedWindowUntilMs = now + ElementSeedRangeMs;
    }

    internal int ElementSeedCount(ZoneEntity player, string element, long now)
    {
        if (string.IsNullOrWhiteSpace(element))
            return 0;
        if (now > player.ElementSeedWindowUntilMs)
            return 0;
        return player.ElementSeedCounts.TryGetValue(element.ToUpperInvariant(), out int n) ? n : 0;
    }

    int TotalElementSeeds(ZoneEntity player, long now)
    {
        if (now > player.ElementSeedWindowUntilMs)
            return 0;
        int n = 0;
        foreach (var count in player.ElementSeedCounts.Values)
            n += count;
        return n;
    }

    /// <summary>
    /// Mobius <c>handlers.skill.effects.ElementSeed</c> (instant): applies on skill hit to players, independent
    /// of whether the seed buff abnormal refreshed or was rejected.
    /// </summary>
    void ApplyElementSeedsFromSkill(SkillDefinition template, ZoneEntity target, long now)
    {
        if (!_skillEffects.TryGet(template.SkillId, out var rows))
            return;
        foreach (var effect in rows)
        {
            if (!EffectNameIs(effect, "ElementSeed"))
                continue;
            string element = effect.ReadExtra("element");
            if (element.Length == 0)
                continue;
            AddElementSeed(target, element, now);
        }
    }

    /// <summary>Mobius Skill.checkCondition <c>msgId=113</c> player gates (element seeds, required stance).</summary>
    bool PlayerConditionsMet(ZoneSession session, ZoneEntity player, SkillDefinition template)
    {
        if (template.PlayerConditions.Count == 0)
            return true;
        long now = NowUnixMs();
        foreach (var cond in template.PlayerConditions)
        {
            if (!PlayerConditionMet(player, cond, now))
                return false;
        }
        return true;
    }

    int TotalAcisSeedVariousPower(ZoneEntity player, long now)
    {
        int sum = 0;
        for (int i = 0; i < 3; i++)
            sum += AcisElementSeedPower(player, i, now);
        return sum;
    }

    int AcisElementSeedPower(ZoneEntity player, string element, long now) =>
        element.ToUpperInvariant() switch
        {
            "FIRE" => AcisElementSeedPower(player, 0, now),
            "WATER" => AcisElementSeedPower(player, 1, now),
            "WIND" => AcisElementSeedPower(player, 2, now),
            _ => 0
        };

    bool PlayerConditionMet(ZoneEntity player, SkillPlayerCondition cond, long now)
    {
        if (cond.Type.Equals("elementSeeds", StringComparison.OrdinalIgnoreCase))
        {
            int need = Math.Max(1, cond.Value);
            int total = Math.Max(TotalElementSeeds(player, now), TotalAcisSeedVariousPower(player, now));
            return total >= need;
        }
        if (cond.Type.Equals("elementSeed", StringComparison.OrdinalIgnoreCase))
        {
            int need = Math.Max(1, cond.Value);
            int count = Math.Max(ElementSeedCount(player, cond.Arg, now), AcisElementSeedPower(player, cond.Arg, now));
            return count >= need;
        }
        if (cond.Type.Equals("activeEffectIdLvl", StringComparison.OrdinalIgnoreCase))
        {
            if (!int.TryParse(cond.Arg, out int skillId) || skillId <= 0)
                return false;
            int need = Math.Max(1, cond.Value);
            foreach (var ab in player.Abnormals)
            {
                if (ab.Id == skillId && Math.Max(ab.SkillLevel, ab.Value) >= need && ab.ExpiresAtUnixMs > now)
                    return true;
            }
            return false;
        }

        ZoneLog.Warn(
            $"skill playerCondition unsupported type={cond.Type} arg={cond.Arg} value={cond.Value} object={player.ObjectId}");
        return false;
    }

    /// <summary>
    /// Mobius Distrust: an attackable non-raid monster is pointed at another visible monster within 1100.
    /// </summary>
    void ApplyDistrust(ZoneEntity caster, ZoneEntity target)
    {
        if (target.Kind != ZoneEntityKind.Npc || !target.Attackable || target.Dead || target.CurHp <= 0)
            return;
        if (target.NpcType is "RaidBoss" or "GrandBoss" || IsTreasureBox(target.NpcId))
            return;
        bool hasSlot = false;
        foreach (var ab in target.Abnormals)
        {
            if (ab.Slot.Equals("DISTRUST", StringComparison.OrdinalIgnoreCase))
            {
                hasSlot = true;
                break;
            }
        }
        if (!hasSlot)
            return;

        var candidates = new List<ZoneEntity>();
        foreach (var entity in _byId.Values)
        {
            if (ReferenceEquals(entity, target) || entity.Kind != ZoneEntityKind.Npc || !entity.Attackable ||
                entity.Dead || entity.CurHp <= 0 || entity.NpcType is "RaidBoss" or "GrandBoss" ||
                IsTreasureBox(entity.NpcId))
                continue;
            if (!ZoneCombat.InCastRange(target.X, target.Y, entity.X, entity.Y, DistrustSearchRange))
                continue;
            if (!VisibleTo(target.ObjectId, entity.ObjectId) &&
                !ZoneCombat.Within(target.X, target.Y, entity.X, entity.Y, DistrustSearchRange))
                continue;
            candidates.Add(entity);
        }
        if (candidates.Count == 0)
            return;
        var pick = candidates[Rng(_combatRandom, target).Next(candidates.Count)];
        AddHate(target, pick, hate: 10_000, allowNpcAttacker: true);
        if (!target.Running)
        {
            target.Running = true;
            FanoutMoveType(target);
        }
    }

    internal void AddElementSeed(ZoneEntity player, string element) =>
        AddElementSeed(player, element, NowUnixMs());

    internal int ElementSeedCount(ZoneEntity player, string element) =>
        ElementSeedCount(player, element, NowUnixMs());

    const int SeedSkillFire = 1285;
    const int SeedSkillWater = 1286;
    const int SeedSkillWind = 1287;

    /// <summary>aCis <c>ConditionElementSeed</c> / <c>EffectSeed#getPower</c> (1285–1287 only).</summary>
    internal int AcisElementSeedPower(ZoneEntity player, int seedIndex, long now)
    {
        int skillId = seedIndex switch { 0 => SeedSkillFire, 1 => SeedSkillWater, 2 => SeedSkillWind, _ => 0 };
        if (skillId <= 0)
            return 0;
        foreach (var ab in player.Abnormals)
        {
            if (ab.Id == skillId && ab.ExpiresAtUnixMs > now)
                return Math.Max(ab.Value, ab.SkillLevel);
        }

        return 0;
    }

    /// <summary>aCis <c>L2SkillSeed</c>: re-hit stacks <c>EffectSeed</c> power instead of re-applying the abnormal.</summary>
    internal bool TryIncreaseSeedEffect(
        ZoneEntity target,
        SkillDefinition template,
        SkillLevelData levelData,
        long now)
    {
        if (!string.Equals(template.AcisSkillType, "SEED", StringComparison.OrdinalIgnoreCase))
            return false;
        int id = template.SkillId;
        if (id is not (SeedSkillFire or SeedSkillWater or SeedSkillWind))
            return false;
        foreach (var ab in target.Abnormals)
        {
            if (ab.Id != id || ab.ExpiresAtUnixMs <= now)
                continue;
            int power = Math.Max(ab.Value, ab.SkillLevel);
            ab.Value = power + 1;
            ab.SkillLevel = Math.Max(ab.SkillLevel, Math.Max(1, levelData.AbnormalLevel));
            if (template.AbnormalTimeSeconds > 0)
                ab.ExpiresAtUnixMs = now + template.AbnormalTimeSeconds * 1000L;
            FanoutAbnormal(target);
            return true;
        }

        return false;
    }

    /// <summary>aCis <c>ConditionForceBuff</c> — <c>EffectFusion._effect</c> level on 5104 battle / 5105 spell.</summary>
    internal int FusionForceLevel(ZoneEntity player, int effectId, long now)
    {
        foreach (var ab in player.Abnormals)
        {
            if (ab.Id == effectId && ab.ExpiresAtUnixMs > now)
                return Math.Max(ab.Value, ab.SkillLevel);
        }

        return 0;
    }
}