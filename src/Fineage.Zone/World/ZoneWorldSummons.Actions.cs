using Fineage.Game.Skills;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    static readonly string[] SinEaterGeneralChatLines =
    [
        "Using a special skill here could trigger a bloodbath!",
        "Hey! What do you expect of me?",
        "Ugggggh! Push! Its not coming out.",
        "Ah, I missed the mark!",
    ];

    public Task<string?> TrySummonActionUseAsync(ZoneSession session, int actionId, bool ctrl, bool shift, CancellationToken ct)
    {
        if (!IsLive(session))
            return Task.FromResult<string?>("world");
        TrySummonActionUse(session, actionId, ctrl, shift);
        return Task.FromResult<string?>(null);
    }

    string? TrySummonActionUse(ZoneSession session, int actionId, bool ctrl, bool shift)
    {
        if (RefuseClientTeleportPendingForSession(session) is { } teleportPending)
            return teleportPending;
        if (!SummonActionTable.TryGet(actionId, out var entry))
            return null;
        if (!_byId.TryGetValue(session.ObjectId, out var owner) || owner.Session == null)
            return null;
        if (owner.Dead || owner.FakeDeath || IsActionBlocked(owner))
            return null;
        if (SummonOf(owner) is not { Summon: { } st } s)
            return null;

        bool servitor = st.Kind == SummonKindNet.Servitor;
        bool pet = st.Pet != null;
        bool scopeOk = entry.Owner switch
        {
            SummonActionOwner.PetOrServitor => pet || servitor,
            SummonActionOwner.ServitorOnly => servitor,
            _ => false
        };
        if (!scopeOk)
            return null;

        long now = NowUnixMs();
        bool dead = s.Dead || s.CurHp <= 0;
        if (dead && entry.Kind is not (SummonActionKind.UnsummonPet or SummonActionKind.UnsummonServitor))
            return null;
        if (st.Pet != null && st.Pet.Fed <= 0 && entry.Kind is not SummonActionKind.UnsummonPet)
        {
            SelfLine(session, SysMsgPetUnresponsive, "Your pet/servitor is unresponsive and will not obey any orders.");
            return null;
        }

        switch (entry.Kind)
        {
            case SummonActionKind.ToggleFollow:
                ToggleSummonFollow(s, st);
                return null;
            case SummonActionKind.Attack:
                {
                    int targetId = session.SelectedTargetId;
                    if (targetId <= 0 || !_byId.TryGetValue(targetId, out var target))
                        return null;
                    OrderAttack(session, owner, s, st, target, ctrl);
                    return null;
                }
            case SummonActionKind.Stop:
                OrderStop(s, st);
                return null;
            case SummonActionKind.PickUp:
                return null;
            case SummonActionKind.UnsummonPet:
                if (!pet)
                    return null;
                OrderUnsummonPet(session, owner, s, st, now);
                return null;
            case SummonActionKind.UnsummonServitor:
                OrderUnsummonServitor(session, s, st, now);
                return null;
            case SummonActionKind.MoveTo:
                {
                    int targetId = session.SelectedTargetId;
                    if (targetId <= 0 || !_byId.TryGetValue(targetId, out var target))
                        return null;
                    OrderMoveTo(s, st, target);
                    return null;
                }
            case SummonActionKind.SinEaterChat:
                if (s.NpcId != 12564)
                    return null;
                BroadcastSinEaterChat(s);
                return null;
            case SummonActionKind.SpecialSkill:
                OrderSpecialSkill(session, owner, s, st, actionId, entry, ctrl, shift);
                return null;
        }

        return null;
    }

    bool CanControlSummon(ZoneSession session, ZoneEntity owner, ZoneEntity s, SummonState st)
    {
        if (st.Pet != null && s.Level - owner.Level > 20)
        {
            SelfLine(session, SysMsgPetTooHighLevel, "Your pet is too high level to control.");
            return false;
        }
        return true;
    }

    bool RefuseIfImmobilized(ZoneSession session, ZoneEntity s)
    {
        if (!IsImmobilized(s))
            return false;
        // Mobius CT0: rooted / disabled summons cannot start owner-ordered skills (same line as unsummon refusal).
        SelfLine(session, SysMsgSummonImmobilized, "Your pet/servitor is currently in a state of distress.");
        return true;
    }

    /// <summary>
    /// Mobius <c>RequestActionUse.useSkill</c>: resolve the NPC parameter or hardcoded skill, pick the
    /// action target, then queue <c>useMagic</c> on the summon.
    /// </summary>
    void OrderSpecialSkill(
        ZoneSession session,
        ZoneEntity owner,
        ZoneEntity s,
        SummonState st,
        int actionId,
        SummonActionEntry entry,
        bool forced,
        bool shift)
    {
        if (!CanControlSummon(session, owner, s, st))
            return;
        if (RefuseIfImmobilized(session, s))
            return;
        if (IsSiegeServitor(st) && !OwnerSiegeCombatActive(owner, session))
        {
            bool doorOrFlagSkill = entry.Target == SummonSkillTarget.DoorOrFlag &&
                                   session.SelectedTargetId > 0 &&
                                   _byId.TryGetValue(session.SelectedTargetId, out var siegeTarget) &&
                                   SummonSiegeStructureAttackAllowed(owner, siegeTarget);
            if (!doorOrFlagSkill)
            {
                SelfLine(session, SiegeProtocol.InvalidTarget, "Invalid target.");
                return;
            }
        }
        // Protocol table is the routing source; catalog supplies NPC / PetSkillData ranks.
        var row = _summonSkills.Actions.Find(actionId);
        if (row == null)
        {
            ZoneLog.Info($"summon-actions.json has no row for action {actionId}");
            return;
        }
        if (!_summonSkills.Actions.TryResolve(s.NpcId, row, s.Level, out int skillId, out int level))
            return;

        var template = _game.Skills.Find(skillId);
        if (template == null)
        {
            ZoneLog.Error($"[summon-action] skill {skillId} missing from skills.json (action {actionId}, npc {s.NpcId})");
            return;
        }

        ZoneEntity? target = ResolveSummonActionSkillTarget(session, owner, s, template, entry);
        if (target == null)
            return;
        if (entry.Target == SummonSkillTarget.DoorOrFlag)
        {
            if (target.SiegeNpc?.Role is not (SiegeNpcRole.Door or SiegeNpcRole.Flag))
            {
                SelfLine(session, SiegeProtocol.InvalidTarget, "Invalid target.");
                return;
            }
            if (!SummonSiegeStructureAttackAllowed(owner, target))
            {
                SelfLine(session, entry.Target == SummonSkillTarget.DoorOrFlag && target.SiegeNpc.Role == SiegeNpcRole.Flag
                    ? SiegeProtocol.InvalidTarget
                    : SysMsgSummonWrongTarget,
                    entry.Target == SummonSkillTarget.DoorOrFlag && target.SiegeNpc.Role == SiegeNpcRole.Flag
                        ? "Invalid target."
                        : "The target of the summoned monster is wrong.");
                return;
            }
        }
        else if (SummonActionSkillNeedsTargetGate(template, skillId) && !IsCorpseMobSkill(template))
        {
            bool hostileAreaCenter = ReferenceEquals(target, s) && HostileSummonAreaSkill(template, skillId);
            if (!hostileAreaCenter &&
                !SummonTargetAllowed(session, owner, s, target, forced) &&
                !(target.SiegeNpc?.Role is SiegeNpcRole.Door or SiegeNpcRole.Flag &&
                  SummonSiegeStructureAttackAllowed(owner, target)))
            {
                SelfLine(session, SysMsgSummonWrongTarget, "The target of the summoned monster is wrong.");
                return;
            }
        }
        else if (!IsCorpseMobSkill(template) && (target.Dead || target.CurHp <= 0))
        {
            SelfLine(session, SysMsgSummonWrongTarget, "The target of the summoned monster is wrong.");
            return;
        }

        if (st.PendingSkillId == 0)
            st.PendingSkillReturnToFollow = st.TargetId == 0 && st.ResumeAttackTargetId == 0;
        st.PendingSkillId = skillId;
        st.PendingSkillLevel = level;
        st.PendingSkillShift = shift;
        st.PendingSkillForced = forced;
        bool keepsAttack = SummonActionSkillKeepsAttackOrder(template, skillId);
        if (keepsAttack)
        {
            st.PendingSkillTargetId = IsAuraTarget(template) || IsFrontAuraTarget(template)
                ? s.ObjectId
                : target.ObjectId;
        }
        else
        {
            st.PendingSkillTargetId = 0;
            if (st.TargetId > 0 && st.TargetId != target.ObjectId && st.ResumeAttackTargetId == 0)
                st.ResumeAttackTargetId = st.TargetId;
            st.TargetId = target.ObjectId;
        }
        st.MoveOrder = false;
        if (st.Pet != null)
            st.Pet.PickupTargetId = 0;
        SendSummonInfo(s);
    }

    bool HostileSummonAreaSkill(SkillDefinition template, int skillId) =>
        !SummonSkillIsFriendly(skillId) &&
        (IsAreaTarget(template) || IsFrontAreaTarget(template) || IsAuraTarget(template) || IsFrontAuraTarget(template));

    bool SummonActionSkillNeedsTargetGate(SkillDefinition template, int skillId)
    {
        if (template.IsDebuffSkill || _skillCombat.TryGet(skillId, out _))
            return true;
        if (template.TargetType.Equals("PARTY", StringComparison.OrdinalIgnoreCase) ||
            template.TargetType.Equals("SELF", StringComparison.OrdinalIgnoreCase))
            return false;
        if (IsMultiHostileTarget(template))
            return true;
        return !SummonSkillIsFriendly(skillId);
    }

    bool SummonActionSkillKeepsAttackOrder(SkillDefinition template, int skillId)
    {
        if (template.TargetType.Equals("SELF", StringComparison.OrdinalIgnoreCase) ||
            template.TargetType.Equals("PARTY", StringComparison.OrdinalIgnoreCase))
            return true;
        if (SummonSkillIsFriendly(skillId))
            return true;
        if (IsAuraTarget(template) || IsFrontAuraTarget(template))
            return true;
        if (IsAreaTarget(template) || IsFrontAreaTarget(template))
            return true;
        return false;
    }

    static bool IsCorpseMobSkill(SkillDefinition template) =>
        template.TargetType.Equals("AREA_CORPSE_MOB", StringComparison.OrdinalIgnoreCase);

    /// <summary>Mobius skill <c>targetType</c> overrides the action table when they disagree (Wild Defense is SELF, not owner).</summary>
    ZoneEntity? ResolveSummonActionSkillTarget(
        ZoneSession session,
        ZoneEntity owner,
        ZoneEntity s,
        SkillDefinition template,
        SummonActionEntry entry)
    {
        if (template.TargetType.Equals("SELF", StringComparison.OrdinalIgnoreCase))
            return s;
        if (template.TargetType.Equals("PARTY", StringComparison.OrdinalIgnoreCase))
            return s;
        if (template.TargetType.Equals("OWNER_PET", StringComparison.OrdinalIgnoreCase))
            return owner;
        if ((template.TargetType.Equals("AURA", StringComparison.OrdinalIgnoreCase) ||
             template.TargetType.Equals("FRONT_AURA", StringComparison.OrdinalIgnoreCase)) &&
            !template.IsDebuffSkill)
            return s;
        if (IsCorpseMobSkill(template))
        {
            int corpseId = session.SelectedTargetId;
            if (corpseId <= 0 || !_byId.TryGetValue(corpseId, out var corpse))
                return null;
            return corpse;
        }
        if (entry.Target == SummonSkillTarget.Owner &&
            !template.TargetType.Equals("AREA", StringComparison.OrdinalIgnoreCase) &&
            !template.TargetType.Equals("FRONT_AREA", StringComparison.OrdinalIgnoreCase))
            return owner;
        int targetId = session.SelectedTargetId;
        if (targetId <= 0 || !_byId.TryGetValue(targetId, out var target))
        {
            if (entry.Target is SummonSkillTarget.DoorOrFlag or SummonSkillTarget.Current)
                SelfLine(session, entry.Target == SummonSkillTarget.DoorOrFlag
                    ? SiegeProtocol.InvalidTarget
                    : SysMsgSummonWrongTarget,
                    entry.Target == SummonSkillTarget.DoorOrFlag ? "Invalid target." : "The target of the summoned monster is wrong.");
            return null;
        }
        return target;
    }

    /// <summary>Siege golem / Wild Hog Cannon may use special skills only while their owner is in an active siege as attacker.</summary>
    bool OwnerSiegeCombatActive(ZoneEntity owner, ZoneSession session)
    {
        int clan = SiegeClanOf(owner);
        if (clan <= 0)
            return false;
        foreach (var castle in _siege.Board.Castles)
        {
            if (castle.InProgress && SiegeSide(clan, castle.Id) == SiegeProtocol.StateAttacker)
                return true;
        }

        int hallId = HallAtPosition(owner.X, owner.Y);
        if (hallId <= 0)
            return false;
        var hall = _chSiege.Board.Find(hallId);
        return hall is { InProgress: true } && hall.OwnerClanId != clan;
    }

    void OrderFollow(ZoneEntity s, SummonState st)
    {
        st.StartFollow = true;
        st.Following = true;
        ClearSummonOrder(st, s, halt: false);
        SendSummonInfo(s);
    }

    void OrderStay(ZoneEntity s, SummonState st)
    {
        st.StartFollow = false;
        st.Following = false;
        ClearSummonOrder(st, s, halt: true);
        SendSummonInfo(s);
    }

    bool OrderStop(ZoneEntity s, SummonState st)
    {
        if (IsImmobilized(s))
        {
            if (OwnerOf(s)?.Session is { } session)
                RefuseIfImmobilized(session, s);
            return false;
        }
        ClearSummonOrder(st, s, halt: true);
        st.Following = st.StartFollow;
        SendSummonInfo(s);
        return true;
    }

    bool OrderMoveTo(ZoneEntity s, SummonState st, ZoneEntity target)
    {
        if (ReferenceEquals(target, s))
            return false;
        if (IsImmobilized(s))
        {
            if (OwnerOf(s)?.Session is { } session)
                RefuseIfImmobilized(session, s);
            return false;
        }
        st.StartFollow = false;
        st.Following = false;
        ClearSummonOrder(st, s, halt: false);
        st.MoveOrder = true;
        StartNpcMove(s, target.X, target.Y, target.Z, NowUnixMs());
        SendSummonInfo(s);
        return true;
    }

    /// <summary>Shared attack order for <c>SummonCommand</c> and <c>RequestActionUse</c>.</summary>
    bool OrderAttack(ZoneSession session, ZoneEntity owner, ZoneEntity s, SummonState st, ZoneEntity target, bool forced)
    {
        if (SummonActionTable.IsPassiveSummonNpc(s.NpcId))
            return false;
        if (!CanControlSummon(session, owner, s, st))
            return false;
        bool siegeStructure = target.SiegeNpc?.Role is SiegeNpcRole.Door or SiegeNpcRole.Flag;
        if (siegeStructure && !IsSiegeServitor(st))
            return false;
        if (siegeStructure && !SummonSiegeStructureAttackAllowed(owner, target))
        {
            SelfLine(session, SysMsgSummonWrongTarget, "The target of the summoned monster is wrong.");
            return false;
        }

        var credit = CreditOf(target);
        if (ReferenceEquals(credit, owner))
            return false;

        if (!ZoneCombat.Within(s.X, s.Y, target.X, target.Y, SummonMaxChase))
        {
            SelfLine(session, SysMsgTargetOutOfRange, "Your target is out of range.");
            return false;
        }

        if (!CanSeeTarget(s, target))
        {
            CannotSeeTarget(session);
            return false;
        }

        if (credit.Kind == ZoneEntityKind.Player && !forced && NeedsForce(owner, credit))
        {
            st.StartFollow = false;
            st.Following = false;
            SelfLine(session, SiegeProtocol.InvalidTarget, "Invalid target.");
            SendSummonInfo(s);
            return false;
        }

        if (!siegeStructure && credit.Kind == ZoneEntityKind.Npc &&
            !ZoneCombat.TakesNpcCombatDamage(target.NpcType, target.Attackable) && target.SiegeNpc == null)
        {
            SelfLine(session, SysMsgSummonWrongTarget, "The target of the summoned monster is wrong.");
            return false;
        }

        if (credit.Kind == ZoneEntityKind.Player)
        {
            if (HostilePlayableRefused(session, owner, credit, badSkill: false))
                return false;
            if (SiegeFriendRefused(session, owner, credit))
                return false;
            if (PeacePlayableRefused(session, owner, credit, notify: true))
                return false;
        }

        if (!siegeStructure && !ValidSummonTarget(owner, s, target))
        {
            SelfLine(session, SysMsgSummonWrongTarget, "The target of the summoned monster is wrong.");
            return false;
        }

        st.ResumeAttackTargetId = 0;
        ClearSummonPendingSkill(st);
        st.TargetId = target.ObjectId;
        st.MoveOrder = false;
        if (st.Pet != null)
            st.Pet.PickupTargetId = 0;
        SendSummonInfo(s);
        return true;
    }

    void OrderUnsummonPet(ZoneSession session, ZoneEntity owner, ZoneEntity s, SummonState st, long now)
    {
        if (st.Pet == null)
            return;
        bool dead = s.Dead || s.CurHp <= 0;
        if (dead)
        {
            SelfLine(session, SysMsgDeadPetCannotReturn, "A dead pet cannot be sent back.");
            return;
        }
        if (RefuseIfImmobilized(session, s))
            return;
        if (owner.CombatUntilUnixMs > now)
        {
            SelfLine(session, SysMsgPetInBattle, "A pet cannot be sent back during battle.");
            return;
        }
        var pet = st.Pet;
        if (pet.Fed * 100L < PetReturnMinFedPercent * (long)pet.Template.At(s.Level).MaxMeal)
        {
            SelfLine(session, SysMsgHungryPetNoReturn, "You may not restore a hungry pet.");
            return;
        }
        UnsummonPet(owner, s, 0);
    }

    void OrderUnsummonServitor(ZoneSession session, ZoneEntity s, SummonState st, long now)
    {
        if (st.Pet != null)
            return;
        if (RefuseIfImmobilized(session, s))
            return;
        bool dead = s.Dead || s.CurHp <= 0;
        if (!dead && OwnerOf(s) is { } servitorOwner && servitorOwner.CombatUntilUnixMs > now)
        {
            SelfLine(session, SysMsgServitorInBattle, "A servitor whom is engaged in battle cannot be de-activated.");
            return;
        }
        RemoveSummon(s, 0);
    }

    void ToggleSummonFollow(ZoneEntity s, SummonState st)
    {
        st.StartFollow = !st.StartFollow;
        if (st.Pet?.PickupTargetId is > 0)
            st.Pet.PickupTargetId = 0;
        bool busyAttacking = st.TargetId != 0 || st.PendingSkillId != 0 || s.CastingUntilMs > NowUnixMs();
        if (!busyAttacking)
        {
            st.Following = st.StartFollow;
            st.MoveOrder = false;
            HaltSummon(s);
        }

        SendSummonInfo(s);
    }

    /// <summary>Mobius door <c>isAutoAttackable</c> / siege in progress, judged on the owner like player melee.</summary>
    bool SummonDoorAttackAllowed(ZoneEntity owner, ZoneEntity door) =>
        door.SiegeNpc?.Role == SiegeNpcRole.Door && SummonSiegeStructureAttackAllowed(owner, door);

    bool SummonSiegeStructureAttackAllowed(ZoneEntity owner, ZoneEntity structure)
    {
        var info = structure.SiegeNpc;
        if (info == null)
            return false;
        var castle = info.CastleId > 0 ? _siege.ReadBoard.Find(info.CastleId) : null;
        var hall = info.HallId > 0 ? _chSiege.Board.Find(info.HallId) : null;
        bool inProgress = info.CastleId > 0 ? castle?.InProgress == true : hall?.InProgress == true;
        if (!inProgress)
            return false;
        return info.Role switch
        {
            SiegeNpcRole.Door => DoorAttackAllowed(info, castle, owner),
            SiegeNpcRole.Flag => SiegeClanOf(owner) != info.FlagClanId,
            _ => false
        };
    }

    void ClearSummonOrder(SummonState st, ZoneEntity s, bool halt)
    {
        st.TargetId = 0;
        st.ResumeAttackTargetId = 0;
        ClearSummonPendingSkill(st);
        st.MoveOrder = false;
        if (st.Pet != null)
            st.Pet.PickupTargetId = 0;
        if (halt)
            HaltSummon(s);
    }

    static bool IsSiegeServitor(SummonState st) =>
        st.Kind == SummonKindNet.Servitor &&
        (st.SkillId == SummonSiegeGolemSkillId ||
         st.SkillId == SummonWildHogCannonSkillId ||
         st.SkillId == SummonSwoopCannonSkillId);

    void BroadcastSinEaterChat(ZoneEntity s)
    {
        if (NetBridge == null || KnownWatchers(s.ObjectId) is not { Count: > 0 } watchers)
            return;
        int i = Rng(_combatRandom, s).Next(SinEaterGeneralChatLines.Length);
        NetBridge.FanoutCreatureSay(watchers, new CreatureSayMsg
        {
            ObjectId = s.ObjectId,
            Name = s.Name,
            ChatType = ChatProtocol.All,
            Text = SinEaterGeneralChatLines[i]
        });
    }
}