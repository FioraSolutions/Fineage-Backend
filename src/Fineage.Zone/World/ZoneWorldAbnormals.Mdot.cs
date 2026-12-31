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
        entry.MdotInfinite = mdot.Infinite;
        entry.MdotTicksRemaining = mdot.Infinite ? 0 : mdot.TickCountAt(level);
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
            if (!_skillMdots.TryGet(ab.Id, out var mdot))
                continue;
            if (!ab.MdotInfinite && ab.MdotTicksRemaining <= 0)
                continue;
            if (ab.NextDotAtUnixMs > now)
                continue;
            int level = ab.SkillLevel > 0 ? ab.SkillLevel : Math.Max(1, ab.Value);
            double mpDam = mdot.MpAt(level);
            if (mpDam > 0 && entity.Kind == ZoneEntityKind.Player && IsToggleSkillId(ab.Id) &&
                mpDam > entity.CurMp)
            {
                // aCis EffectManaDamOverTime / toggle MP drain: system message 140, not S1_HAS_BEEN_ABORTED.
                if (entity.Session != null)
                    ShotNotice(entity.Session, SysMsgSkillDeactivatedNoMp,
                        "Your skill was deactivated due to lack of MP.");
                DeactivateToggle(entity.Session, entity, ab.Id, _game.Skills.Find(ab.Id), "tick", sendAbort: false);
                changed = true;
                continue;
            }

            int loss = SkillMdotCatalog.MpLossFromTick(mpDam);
            if (loss > 0)
            {
                entity.CurMp = Math.Max(0, entity.CurMp - loss);
                changed = true;
            }

            if (!ab.MdotInfinite)
            {
                ab.MdotTicksRemaining--;
                if (ab.MdotTicksRemaining > 0)
                    ab.NextDotAtUnixMs = now + mdot.PeriodMs;
            }
            else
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
}