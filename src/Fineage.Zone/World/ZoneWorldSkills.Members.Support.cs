using Fineage.Game.Quests;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Skills;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    string? TrySkillUseSupport(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        SkillLevelData levelData,
        int level,
        long now)
    {
        int targetId = ResolveFriendlyTargetId(session, player, request, template);
        if (targetId <= 0)
        {
            IncorrectTarget(session);
            return null;
        }
        if (!_byId.TryGetValue(targetId, out var target))
        {
            IncorrectTarget(session);
            return null;
        }
        if (!IsFriendlySkillTarget(player, target, request.CtrlPressed) || target.Dead)
        {
            IncorrectTarget(session);
            return null;
        }
        if (targetId != player.ObjectId && !VisibleTo(player.ObjectId, targetId))
        {
            IncorrectTarget(session);
            return null;
        }
        if (template.CastRange > 0 &&
            targetId != player.ObjectId &&
            !InSkillCastRange(player, target, template.CastRange))
            return SkillProtocol.Range;

        // Validate the amount before paying MP or starting the reuse timer: the old order put Braveheart (440 CpHeal)
        // on its 120 s cooldown and then threw "heal power missing", so the skill greyed out and did nothing.
        if (!HasRecoveryAmount(template, levelData, level))
            throw new InvalidOperationException(
                $"skill {request.SkillId} lv{level} heal power missing — refuse invented heal amount");

        var casterStatus = PaySkillCost(player, template, levelData);
        var (hitMs, reuseMs, castMs) = ScaledSkillTimes(player, template, level);
        if (reuseMs > 0)
            player.SkillReuseUntilMs[request.SkillId] = now + reuseMs;

        FlagForcedSupport(player, target, request.CtrlPressed, now);
        var cast = BuildCast(player, target, request.SkillId, level, hitMs, castMs, reuseMs);
        StopForCast(player, target, now);
        FanoutSkill(player, target, cast, targetStatus: null, casterStatus);
        // Mobius onMagicFinalizer: a heal / resurrection is not isBad() → no attack stance.
        EnterCombatStanceOnCast(player, template, level, now);
        player.CastingUntilMs = now + Math.Max(0, castMs);
        // Mobius instant effects land at hitTime: the bar rises when the cast completes, not when it starts.
        ScheduleEffect(player, target, template, level, now, hitMs,
            (t, _) => ApplyRecoveryEffects(player, t, template, levelData, level));
        return null;
    }

    /// <summary>Mobius SystemMessageId 1510 — ConfirmDlg text for skill resurrection.</summary>
    public const int SysMsgResurrectionOffer = 1510;

    /// <summary>Mobius SystemMessageId 1513 RESURRECTION_HAS_ALREADY_BEEN_PROPOSED.</summary>
    public const int SysMsgResurrectionAlreadyProposed = 1513;

    /// <summary>
    /// Mobius Resurrection effect → <c>Player.reviveRequest</c>: cast on a dead player corpse (PC_BODY),
    /// then the target gets ConfirmDlg with the restore-exp preview.
    /// </summary>
    string? TrySkillUseResurrection(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        SkillLevelData levelData,
        int level,
        long now)
    {
        int targetId = request.TargetObjectId > 0 ? request.TargetObjectId : session.SelectedTargetId;
        if (targetId <= 0 || !_byId.TryGetValue(targetId, out var target))
        {
            IncorrectTarget(session);
            return null;
        }
        if (SkillDefinition.IsCasterCenteredCorpseTarget(template.TargetType))
        {
            // aCis TARGET_CORPSE_CLAN / TARGET_CORPSE_ALLY: caster-centered radius, not moveToPawn to one corpse.
            if (template.CastRange > 0 && !InSkillCastRange(player, player, template.CastRange))
                return SkillProtocol.Range;
            IncorrectTarget(session);
            return null;
        }

        if (target.Summon?.Pet != null && target.Dead && VisibleTo(player.ObjectId, targetId))
        {
            if (!TryValidatePlayableCorpseForResurrection(session, target, request.PendingTargetWireGeneration, out _))
                return null;
            if (!TryEnsureSingleCorpseCastRange(session, player, target, request, template, now, out var petRange))
                return petRange;
            return TrySkillUseResurrectPet(session, player, target, request.SkillId, template, levelData, level, now,
                SkillResurrectRestorePercent(player, levelData.Power));
        }
        else if (target.Kind != ZoneEntityKind.Player || !target.Dead || ReferenceEquals(player, target))
        {
            IncorrectTarget(session);
            return null;
        }
        else if (!TryValidatePlayableCorpseForResurrection(session, target, request.PendingTargetWireGeneration, out _))
            return null;
        else if (!TryEnsureSingleCorpseCastRange(session, player, target, request, template, now, out var rangeError))
            return rangeError;
        if (target.ReviveRequested)
        {
            ShotNotice(session, SysMsgResurrectionAlreadyProposed, "Resurrection has already been proposed.");
            return null;
        }

        var casterStatus = PaySkillCost(player, template, levelData);
        if (template.ReuseDelayMsAt(level) > 0)
            player.SkillReuseUntilMs[request.SkillId] = now + template.ReuseDelayMsAt(level);

        double power = SkillResurrectRestorePercent(player, levelData.Power);
        long restoreExp = 0;
        if (target.ExpBeforeDeath > target.Exp && power > 0d)
            restoreExp = (long)Math.Round((target.ExpBeforeDeath - target.Exp) * power / 100d);

        var (hitMs, reuseMs, castMs) = ScaledSkillTimes(player, template, level);
        if (reuseMs > 0)
            player.SkillReuseUntilMs[request.SkillId] = now + reuseMs;

        var cast = BuildCast(player, target, request.SkillId, level, hitMs, castMs, reuseMs);
        StopForCast(player, target, now);
        FanoutSkill(player, target, cast, targetStatus: null, casterStatus);
        // Mobius onMagicFinalizer: resurrection is a positive self/support skill → no attack stance.
        EnterCombatStanceOnCast(player, template, level, now);
        player.CastingUntilMs = now + Math.Max(0, castMs);

        // Offer lands at hitTime (Mobius BuffInfo onStart for Resurrection).
        string reviverName = player.Name;
        int revivedId = target.ObjectId;
        uint revivedWire = RequireWireGeneration(target);
        ScheduleEffect(player, target, template, level, now, hitMs, (t, _) =>
        {
            if (t.ObjectId != revivedId || RequireWireGeneration(t) != revivedWire)
                return;
            if (!t.Dead || t.Kind != ZoneEntityKind.Player || t.Session == null)
                return;
            if (t.ReviveRequested)
                return;

            t.ReviveRequested = true;
            t.RevivePower = power;
            NetBridge?.FanoutSystemMessage([t.ObjectId], new SystemMessageMsg
            {
                Id = SysMsgResurrectionOffer,
                Text =
                    $"{reviverName} is making an attempt to resurrect you. If you choose this path, {restoreExp} experience points will be returned to you. Do you want to be resurrected?",
                Params =
                [
                    reviverName,
                    restoreExp.ToString(System.Globalization.CultureInfo.InvariantCulture)
                ]
            });
        }, allowDeadTarget: true);
        return null;
    }


    /// <summary>
    /// Hostile debuff: abnormal plus instant payloads. AURA / FRONT_AURA centre on the caster; AREA / FRONT_AREA
    /// require an attackable primary and fan out around it (front arc for FRONT_AREA is still from the caster).
    /// </summary>
    string? TrySkillUseDebuff(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        SkillLevelData levelData,
        int level,
        long now)
    {
        if (!TryResolveHostileSkillTarget(session, player, request, template, now, out var target, out var error))
            return error;
        return LaunchHostileSkill(session, player, request, template, levelData, level, now, target);
    }


    /// <summary>
    /// Mobius hostile A1 utility: Trick (11) and Switch (12) carry no abnormal at all — their whole payload is the
    /// <c>&lt;for&gt;</c> block (<c>DeleteHateOfMe</c> / <c>RandomizeHate</c> / <c>TargetCancel</c>) plus the negative
    /// <c>effectPoint</c> hate. Same target/range/refusal gates as a debuff, but nothing is applied to the abnormal
    /// bar; the instant payloads run when the hit lands. AURA / FRONT_AURA utilities (Aura of Hate-style hate and
    /// Wrath-style CpDamPercent) centre on the caster and do not require a primary target.
    /// </summary>
    string? TrySkillUseHostileUtility(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        SkillLevelData levelData,
        int level,
        long now)
    {
        if (!TryResolveHostileSkillTarget(session, player, request, template, now, out var target, out var error))
            return error;
        return LaunchHostileSkill(session, player, request, template, levelData, level, now, target);
    }

    /// <summary>Mobius <c>AbnormalType.TURN_PASSIVE</c> — Veil's slot, the one abnormal Creature.callSkill exempts.</summary>
    static bool IsTurnPassive(string? slot) =>
        !string.IsNullOrEmpty(slot) && slot.Equals("TURN_PASSIVE", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Mobius <c>Creature.onMagicHitTimer</c> hate for an attackable victim: a negative <c>effectPoint</c> adds
    /// <c>-effectPoint</c> hate, a positive one reduces it, 0 does nothing. Damage skills keep their own
    /// <c>addDamageHate(damage · 100 / (level + 7))</c> in the melee/skill-damage paths.
    /// Mobius <c>Creature.callSkill</c> after <c>activateSkill</c>: an attackable target is added to
    /// <c>attackByList</c> except for AddHate-only utility skills, and the AI is only notified as
    /// attacked when the skill is negative, has no <c>EffectType.HATE</c> (<c>DeleteHate</c> /
    /// <c>DeleteHateOfMe</c>) or <c>AddHate</c>, and is not <c>AbnormalType.TURN_PASSIVE</c>. Trick
    /// carries DeleteHateOfMe, so an idle mob must not start attacking the caster. AddHate payloads
    /// write hate themselves (and wake the AI). A mob already in combat keeps its current target;
    /// the hate-removal payloads still run.
    /// </summary>
    void ApplyEffectPointHate(
        ZoneEntity caster, ZoneEntity target, int effectPoint, SkillDefinition template, int skillId)
    {
        if (target.Kind != ZoneEntityKind.Npc || effectPoint == 0)
            return;
        TryMonasteryAggDamageSkillSee(caster, target, template.AcisSkillType ?? "", NowUnixMs());
        if (effectPoint < 0)
        {
            if (SuppressesAttackNotify(template, skillId))
                RecordHate(target, caster, hate: -effectPoint);
            else
                AddHate(target, caster, hate: -effectPoint);
        }
        else
            ReduceHate(target, caster, effectPoint);
    }

    /// <summary>
    /// Mobius <c>callSkill</c> skips <c>notifyActionAttacked</c> for EffectType.HATE, AddHate
    /// payloads, and TURN_PASSIVE. Classification is by effect/abnormal, not by skill id.
    /// </summary>
    bool SuppressesAttackNotify(SkillDefinition template, int skillId)
    {
        if (IsTurnPassive(template.AbnormalType))
            return true;
        return HasHateEffectType(skillId) || HasAddHatePayload(skillId);
    }

    /// <summary>The skill's <c>for</c> payload is <c>AddHate</c> (Lure, Temptation, and any peer).</summary>
    bool HasAddHatePayload(int skillId)
    {
        foreach (var effect in EffectsOf(skillId))
        {
            if (effect.Name.Equals("AddHate", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>Mobius <c>EffectType.HATE</c>: <c>DeleteHate</c> and <c>DeleteHateOfMe</c> (Trick, Bluff, Forget).</summary>
    bool HasHateEffectType(int skillId)
    {
        foreach (var effect in EffectsOf(skillId))
        {
            if (effect.Name.Equals("DeleteHate", StringComparison.OrdinalIgnoreCase) ||
                effect.Name.Equals("DeleteHateOfMe", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Mobius <c>EffectFlag.PASSIVE</c> / <c>AbnormalType.TURN_PASSIVE</c>: the victim stops being aggressive and
    /// stops attacking the caster. Its hate entry for the caster is dropped so that, exactly like retail, the mob does
    /// not retaliate for the Veil itself; other attackers stay on the hate list.
    /// </summary>
    void PacifyNpc(ZoneEntity npc, ZoneEntity caster, long now)
    {
        if (npc.Kind != ZoneEntityKind.Npc)
            return;
        if (npc.AggroTargetId > 0)
        {
            AbortAttack(npc, "pacified", dropSwingInFlight: true);
            npc.NextMobAttackMs = now + ZoneCombat.HitTimeMs(NpcPAtkSpd(npc));
            npc.Chasing = false;
            StopTimedMove(npc);
        }
        if (npc.HateList.Remove(caster.ObjectId) && npc.AggroTargetId == caster.ObjectId)
            SetAggroTarget(npc, MostHated(npc));
        BroadcastNpcMove(npc, npc.X, npc.Y, npc.Z);
    }
}

