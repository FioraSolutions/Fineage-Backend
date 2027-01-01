using Fineage.Game.Skills;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    void InitHotOnAbnormal(ZoneAbnormalEntry entry, int skillId, int skillLevel, long nowUnixMs)
    {
        if (!_skillHots.TryGet(skillId, out var hot))
            return;
        int level = skillLevel > 0 ? skillLevel : 1;
        entry.HotTicksRemaining = hot.TickCountAt(level);
        // aCis L2Effect.startEffectTask: initialDelay = (_period - _periodFirstTime) * 1000 (first tick after period).
        entry.NextDotAtUnixMs = nowUnixMs + hot.PeriodMs;
    }

    /// <summary>aCis <c>EffectHealOverTime</c> / <c>EffectManaHealOverTime.onActionTime</c>.</summary>
    void TickHotHeal(ZoneEntity entity, long now)
    {
        if (entity.Dead)
            return;
        bool changed = false;
        for (int i = 0; i < entity.Abnormals.Count; i++)
        {
            var ab = entity.Abnormals[i];
            if (!_skillHots.TryGet(ab.Id, out var hot))
                continue;
            if (ab.HotTicksRemaining <= 0)
                continue;
            if (ab.NextDotAtUnixMs > now)
                continue;
            long scheduledAt = ab.NextDotAtUnixMs;
            int level = ab.SkillLevel > 0 ? ab.SkillLevel : Math.Max(1, ab.Value);
            int hpGain = SkillHotCatalog.HpGainFromTick(hot.HpAt(level));
            int mpGain = SkillHotCatalog.MpGainFromTick(hot.MpAt(level));
            if (hpGain > 0 && entity.CurHp > 0)
            {
                entity.CurHp = Math.Min(entity.MaxHp, entity.CurHp + hpGain);
                changed = true;
            }

            if (mpGain > 0)
            {
                entity.CurMp = Math.Min(entity.MaxMp, entity.CurMp + mpGain);
                changed = true;
            }

            ab.HotTicksRemaining--;
            if (ab.HotTicksRemaining > 0)
                // aCis L2Effect.scheduleEffectAtFixedRate: next fire at previous due + period (not wall now + period).
                ab.NextDotAtUnixMs = scheduledAt + hot.PeriodMs;
        }

        if (!changed)
            return;
        SyncNeedRegen(entity);
        if (entity.Kind == ZoneEntityKind.Player)
            FanoutVitals(entity, PlayerVitalsStatus(entity));
        else if (entity.Kind == ZoneEntityKind.Npc)
            FanoutVitals(entity, StatusFor(entity));
    }
}