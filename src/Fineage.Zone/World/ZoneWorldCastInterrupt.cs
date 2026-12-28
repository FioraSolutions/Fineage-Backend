using Fineage.Game;
using Fineage.Game.Combat;
using Fineage.Game.Skills;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius cast interruption: Formulas.calcAtkBreak on damage taken (magic/static skills only), abortCast at launch when the
/// target is gone / escaped / out of sight, and teleToLocation aborting the cast and queued actions.
/// <see cref="IWorldEventPublisher.FanoutMagicSkillCanceled"/> (Interlude 0x03AD) reaches everyone who saw the cast start.
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>Mobius <c>canAbortCast</c>: Escape may abort only before the hit moment (<c>_castInterruptTime</c>), not during aftercast.</summary>
    bool CanAbortCastFromEscape(ZoneEntity player, long now) =>
        player.CastingUntilMs > now && now < player.CastAbortUntilMs;

    /// <summary>Drop the in-flight skill: no hit, casting window closed, queued cast cleared. Returns whether something was cast.</summary>
    /// <param name="force">Mobius <c>abortCast(true)</c>: death, teleport and logout always clear cast state even past <c>canAbortCast</c>.</param>
    bool AbortCast(ZoneEntity player, string reason, bool notify, bool force = false)
    {
        long now = NowUnixMs();
        bool casting = force
            ? player.PendingHit != null || player.CastingUntilMs > 0
            : player.PendingHit != null || player.CastingUntilMs > now;
        if (!casting)
            return false;
        int skill = player.PendingHit?.Combat?.SkillId ?? 0;
        SetPendingHit(player, null);
        player.CastingUntilMs = 0;
        player.CastAbortUntilMs = 0;
        if (player.Session is { } session)
        {
            player.Intent.PendingCastSkillId = 0;
            player.Intent.PendingCastTargetId = 0;
            player.Intent.PendingCastAtUnixMs = 0;
            if (notify)
                Notice(session, CastRules.CastingInterruptedMessage, "Your casting has been interrupted.");
        }

        // Mobius Creature.abortCast → broadcastPacket(MagicSkillCanceled): everyone who saw the cast start stops it.
        if (NetBridge != null && ActorAudience(player) is { Count: > 0 } watchers)
            NetBridge.FanoutMagicSkillCanceled(watchers, player.ObjectId);
        ZoneHotPathLogs.CastAbort(player.ObjectId, skill, reason);
        return true;
    }

    /// <summary>Mobius Creature.onHit → calcAtkBreak → breakCast for a player hit while casting a magic skill.</summary>
    void MaybeBreakCast(ZoneEntity player, int damage)
    {
        var hit = player.PendingHit;
        if (damage <= 0 || hit == null)
            return;
        bool interruptible = hit.Combat != null ? CastRules.Interruptible(hit.Combat.Magic) : CastRules.Interruptible(hit.MagicType);
        if (!interruptible)
            return;
        if (NowUnixMs() >= hit.DueUnixMs)
            return;
        double men = 1;
        if (PlayerClasses.TryGet(player.ClassId, out var t) && t != null)
            men = EffectiveAttributes(player, t).MenBonus;
        // Mobius calcStat(ATTACK_CANCEL, init): Concentration etc. sub/add the cancel stat before the 1..99 clamp.
        if (CastRules.RollAttackBreak(Rng(_combatRandom, player), damage, men, init => PlayerStatMods(player).Apply(CombatStat.Cancel, init)))
            AbortCast(player, "hit", notify: true);
    }

    internal bool AbortCastWithoutNotify(ZoneEntity player) { using (_affinity.Step()) return AbortCast(player, "test", notify: false); }
    internal void ResolvePendingHitNow(ZoneEntity player) { using (_affinity.Step()) ResolvePendingHit(player, NowUnixMs()); }

    /// <summary>Test hook: hand damage to a player from an attacker (Mobius onCreatureDamageReceived path).</summary>
    internal void RunDamageTriggersOnStep(ZoneEntity owner, ZoneEntity attacker, int damage) =>
        RunDamageTriggers(owner, attacker, damage);
    internal void ApplyPlayerHitOnStep(ZoneEntity player, int damage) { using (_affinity.Step()) { player.CurHp = Math.Max(1, player.CurHp - damage); MaybeBreakCast(player, damage); } } // hp-write: test hook

    /// <summary>Effect run at hitTime for a non-damage skill (Mobius onMagicHitTimer → callSkill).</summary>
    delegate void DeferredEffect(ZoneEntity target, long now);

    /// <summary>
    /// Schedule a non-damage skill: MP/reuse/MagicSkillUse already went out at cast start; the effect lands at hitTime after
    /// the Mobius launch checks (target alive, within escape range, in sight). hitTime 0 resolves now.
    /// The level's flat <c>hpConsume</c> rides on the pending hit and is paid at hit time (Mobius onMagicHitTimer).
    /// </summary>
    void ScheduleEffect(ZoneEntity player, ZoneEntity target, SkillDefinition template, int level, long now, int hitTimeMs,
        DeferredEffect effect, bool allowDeadTarget = false)
    {
        bool self = ReferenceEquals(player, target);
        template.TryLevelData(level, out var levelData);
        // Mobius beginCast: the consumable leaves the bag as the cast starts, never inside the hit-time body.
        if (!ArmCastResources(player.Session, player, template, levelData))
        {
            FailCastStartAfterMobiusEconomy(player.Session, player, castAnimationVisible: true);
            return;
        }

        var pending = new PendingSkillHit(target.ObjectId, 0, now + Math.Max(0, hitTimeMs), null, level)
        {
            SkillId = template.SkillId,
            MagicType = template.MagicType,
            HpConsume = levelData.HpConsume,
            EscapeRange = self ? 0 : CastRules.EscapeRange(template.CastRange, template.EffectRange),
            TargetIsNpc = target.Kind == ZoneEntityKind.Npc,
            AllowDeadTarget = allowDeadTarget,
            Apply = effect,
            ChargeLaunchMp = player.SkillCastChargeLaunchMp
        };
        player.SkillCastChargeLaunchMp = false;
        SetPendingHit(player, pending);
        if (hitTimeMs <= 0)
            ResolvePendingHit(player, now);
    }

    /// <summary>
    /// Mobius <c>onMagicHitTimer</c>: the caster's <c>hpConsume</c> is taken at hit time, in the same launch step that
    /// runs the skill's own effect, and the two bars go to the caster in one StatusUpdate (Body To Mind pays 131 HP
    /// and restores MP as a single hit). The packet is flagged as a skill cost so the client plays no hurt reaction.
    /// </summary>
    void PayCastHpAtHit(ZoneEntity player, PendingSkillHit hit)
    {
        if (hit.HpConsume <= 0 || player.Dead)
            return;
        var vitals = PaySkillHpCost(player, hit.HpConsume);
        if (vitals != null && NetBridge != null)
            NetBridge.FanoutStatusUpdate([player.ObjectId], vitals);
    }

    void ResolveDeferredEffect(ZoneEntity player, PendingSkillHit hit, long now)
    {
        if (!_byId.TryGetValue(hit.TargetId, out var target))
        {
            AbortCast(player, "target-gone", notify: false);
            return;
        }

        bool ok = hit.TargetIsNpc
            ? target.Kind == ZoneEntityKind.Npc &&
              (hit.AllowDeadTarget || (target.CurHp > 0 && !target.Dead))
            : target.Kind == ZoneEntityKind.Player &&
              (hit.AllowDeadTarget ? target.Dead : !target.Dead);
        if (!ok)
        {
            AbortCast(player, "target-gone", notify: false);
            return;
        }

        if (!ReferenceEquals(player, target!))
        {
            if (hit.EscapeRange > 0 && !ZoneCombat.Within(player.X, player.Y, target!.X, target.Y, SkillCastReach(hit.EscapeRange, player, target)))
            {
                AbortCast(player, "escaped", notify: false);
                return;
            }

            if (!CanSeeTarget(player, target!))
            {
                AbortCast(player, "no-los", notify: false);
                return;
            }
        }

        if (hit.ChargeLaunchMp)
        {
            var template = _game.Skills.Find(hit.SkillId) ?? _game.Skills.Require(hit.SkillId);
            template.TryLevelData(hit.Level, out var levelData);
            if (!TryPaySkillLaunchMpAtHit(player, template, levelData))
                return;
        }

        PayCastHpAtHit(player, hit);
        ZoneHotPathLogs.SkillEffect(hit.SkillId, hit.Level, target!.ObjectId);
        FanoutSkillLaunched(player, hit.SkillId, hit.Level, target);
        var effectTemplate = _game.Skills.Require(hit.SkillId);
        int spiritAtEffect = -1;
        if (ZoneCombat.ShotCastRules.ConsumesSpiritshotOnEffect(effectTemplate))
            spiritAtEffect = player.SpiritshotCharge;
        var resolved = hit with { SpiritshotAtEffect = spiritAtEffect };
        Post(new SkillEffectMessage(player.ObjectId, resolved, now));
    }

    /// <summary>Test: land the caster's in-flight skill now (as if hitTime passed) and flush the caster's frames.</summary>
    internal Task CompleteCastNowAsync(ZoneSession session)
    {
        using (_affinity.Step())
        {
            if (_byId.TryGetValue(session.ObjectId, out var player))
                ResolvePendingHit(player, NowUnixMs());
        }

        return Task.CompletedTask;
    }
}
