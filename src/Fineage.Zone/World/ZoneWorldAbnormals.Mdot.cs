using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Fineage.Zone.Simulation;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    void InitMdotOnAbnormal(ZoneAbnormalEntry entry, int skillId, int skillLevel, long nowUnixMs)
    {
        if (!_skillMdots.TryGet(skillId, out var mdot))
            return;
        int level = skillLevel > 0 ? skillLevel : 1;
        entry.MdotTicksRemaining = mdot.TickCountAt(level);
        // aCis L2Effect.startEffectTask: initialDelay = (_period - _periodFirstTime) * 1000 (first tick after period).
        entry.NextDotAtUnixMs = nowUnixMs + mdot.PeriodMs;
    }

    bool TryFindAbnormal(ZoneEntity entity, int skillId, out ZoneAbnormalEntry entry)
    {
        for (int i = 0; i < entity.Abnormals.Count; i++)
        {
            if (entity.Abnormals[i].Id == skillId)
            {
                entry = entity.Abnormals[i];
                return true;
            }
        }
        entry = null!;
        return false;
    }

    /// <summary>aCis <c>EffectManaDamOverTime.onActionTime</c>: MP drain on schedule until tick count expires.</summary>
    void TickMdotDamage(ZoneEntity entity, long now)
    {
        if (entity.Dead || entity.CurHp <= 0)
            return;
        bool changed = false;
        for (int i = 0; i < entity.Abnormals.Count; i++)
        {
            var ab = entity.Abnormals[i];
            if (ab.MdotTicksRemaining <= 0 || !_skillMdots.TryGet(ab.Id, out var mdot))
                continue;
            if (ab.NextDotAtUnixMs > now)
                continue;
            int level = ab.SkillLevel > 0 ? ab.SkillLevel : Math.Max(1, ab.Value);
            double mpDam = mdot.MpAt(level);
            if (mpDam > 0)
            {
                entity.CurMp = Math.Max(0, entity.CurMp - (int)Math.Round(mpDam));
                changed = true;
            }
            ab.MdotTicksRemaining--;
            if (ab.MdotTicksRemaining > 0)
                ab.NextDotAtUnixMs = now + mdot.PeriodMs;
        }

        if (!changed)
            return;
        SyncNeedRegen(entity);
        if (entity.Kind == ZoneEntityKind.Player)
            FanoutVitals(entity, PlayerVitalsStatus(entity));
        else if (entity.Kind == ZoneEntityKind.Npc)
            FanoutVitals(entity, StatusFor(entity));
    }

    /// <summary>Test hook: run one ManaDamOverTime tick pass without the region scheduler.</summary>
    internal void AdvanceMdotDamage(ZoneEntity entity, long now)
    {
        using (_affinity.Step())
            TickMdotDamage(entity, now);
    }
}