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
        if (dead && entry.Kind is not SummonActionKind.UnsummonPet)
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
        }

        return null;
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
            return false;
        ClearSummonOrder(st, s, halt: true);
        st.Following = st.StartFollow;
        SendSummonInfo(s);
        return true;
    }

    bool OrderMoveTo(ZoneEntity s, SummonState st, ZoneEntity target)
    {
        if (ReferenceEquals(target, s) || IsImmobilized(s))
            return false;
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
        if (st.Pet != null && s.Level - owner.Level > 20)
            return false;
        bool doorTarget = target.SiegeNpc?.Role == SiegeNpcRole.Door;
        if (doorTarget && !IsSiegeServitor(st))
            return false;
        if (doorTarget && !SummonDoorAttackAllowed(owner, target))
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

        if (!doorTarget && credit.Kind == ZoneEntityKind.Npc &&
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

        if (!doorTarget && !ValidSummonTarget(owner, s, target))
        {
            SelfLine(session, SysMsgSummonWrongTarget, "The target of the summoned monster is wrong.");
            return false;
        }

        st.PendingSkillId = 0;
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
        if (IsImmobilized(s))
            return;
        if (s.CombatUntilUnixMs > now)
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
        if (IsImmobilized(s))
            return;
        bool dead = s.Dead || s.CurHp <= 0;
        if (!dead && s.CombatUntilUnixMs > now)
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
    bool SummonDoorAttackAllowed(ZoneEntity owner, ZoneEntity door)
    {
        var info = door.SiegeNpc;
        if (info?.Role != SiegeNpcRole.Door)
            return false;
        var castle = info.CastleId > 0 ? _siege.ReadBoard.Find(info.CastleId) : null;
        var hall = info.HallId > 0 ? _chSiege.Board.Find(info.HallId) : null;
        bool inProgress = info.CastleId > 0 ? castle?.InProgress == true : hall?.InProgress == true;
        if (!inProgress)
            return false;
        return DoorAttackAllowed(info, castle, owner);
    }

    void ClearSummonOrder(SummonState st, ZoneEntity s, bool halt)
    {
        st.TargetId = 0;
        st.PendingSkillId = 0;
        st.MoveOrder = false;
        if (st.Pet != null)
            st.Pet.PickupTargetId = 0;
        if (halt)
            HaltSummon(s);
    }

    static bool IsSiegeServitor(SummonState st) =>
        st.Kind == SummonKindNet.Servitor && st.SkillId == SummonSiegeGolemSkillId;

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