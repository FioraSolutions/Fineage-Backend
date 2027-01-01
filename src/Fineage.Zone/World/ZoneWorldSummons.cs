using Fineage.Game;
using Fineage.Game.Services;
using Fineage.Game.Skills;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;
using Fineage.Zone.Spawns;

namespace Fineage.Zone.World;

/// <summary>
/// Servitors after Mobius CT 0 (<c>Summon</c> effect, <c>Servitor</c>, <c>SummonAI</c>): a summon skill spends its
/// crystals and spawns the servitor NPC beside the owner; the owner orders it (follow / stay / attack / stop / move /
/// skill / dismiss); every 5 s its lifetime drops and the upkeep item is spent; its damage and kills count for the
/// owner, whose exp is multiplied by the servitor's exp multiplier while it is out.
/// </summary>
public sealed partial class ZoneWorld
{
    public const int SysMsgAlreadyHavePet = 543;
    public const int SysMsgSummonedMonsterUses = 1029;
    public const int SysMsgServitorUpkeepFailed = 1143;
    public const int SysMsgServitorPassedAway = 1520;
    public const int SysMsgSummonWrongTarget = 652;
    public const int SysMsgServitorInBattle = 1724;
    public const int SysMsgNotEnoughItems = 351;
    /// <summary>Mobius <c>YOUR_PET_IS_TOO_HIGH_LEVEL_TO_CONTROL</c>.</summary>
    public const int SysMsgPetTooHighLevel = 1918;
    /// <summary>Mobius <c>YOUR_PET_SERVITOR_IS_CURRENTLY_IN_A_STATE_OF_DISTRESS</c>.</summary>
    public const int SysMsgSummonImmobilized = 1865;
    /// <summary>Mobius summon skill id for Wild Hog Cannon (action 32 / 41).</summary>
    public const int SummonWildHogCannonSkillId = 299;
    /// <summary>Mobius summon skill id for Swoop Cannon (actions 1039 / 1040).</summary>
    public const int SummonSwoopCannonSkillId = 448;

    /// <summary>Mobius <c>Servitor</c>: <c>scheduleAtFixedRate(this, 0, 5000)</c>.</summary>
    public const int SummonLifeTickMs = 5000;
    /// <summary>A dead servitor's corpse stays this long before it is removed (Mobius decay).</summary>
    public const int SummonCorpseMs = 7000;
    /// <summary>Follow: the servitor runs back once the owner is farther than this…</summary>
    public const int SummonFollowRange = 150;
    /// <summary>…and stops this close to the owner (Mobius moveToPawn offset).</summary>
    public const int SummonFollowStop = 70;
    /// <summary>An attack order is dropped once the target is this far from the servitor.</summary>
    public const int SummonMaxChase = 2000;

    readonly SummonCatalog _summonSkills = SummonCatalog.LoadDefault();
    readonly HashSet<int> _summonIds = [];
    NpcCatalog? _summonTemplates;

    internal SummonCatalog SummonSkills => _summonSkills;

    /// <summary>The owner of a summon entity, or null for anything else.</summary>
    ZoneEntity? OwnerOf(ZoneEntity entity) =>
        entity.Summon is { } st && _byId.TryGetValue(st.OwnerObjectId, out var owner) && owner.Kind == ZoneEntityKind.Player
            ? owner
            : null;

    /// <summary>Mobius <c>asPlayer()</c>: the player behind a playable (the owner for a summon), else the entity.</summary>
    ZoneEntity CreditOf(ZoneEntity entity) => OwnerOf(entity) ?? entity;

    ZoneEntity? SummonOf(ZoneEntity player) =>
        player.SummonObjectId != 0 && _byId.TryGetValue(player.SummonObjectId, out var s) && s.Summon != null ? s : null;

    /// <summary>aCis <c>L2Attackable.calculateRewards</c>: <c>exp *= 1 - getExpPenalty()</c> while a servitor is out.</summary>
    double ServitorOwnerExpFactor(ZoneEntity player) =>
        SummonOf(player)?.Summon is { Kind: SummonKindNet.Servitor } st ? 1d - st.ExpPenalty : 1d;

    // ---------------------------------------------------------------- summon skill

    string? TrySkillUseSummon(ZoneSession session, ZoneEntity player, SkillUseIntent request, SummonSkill skill,
        SkillDefinition template, SkillLevelData levelData, int level, long now)
    {
        var row = skill.At(level);
        if (row == null)
            return "skill";
        if (request.SkillId == SummonSiegeGolemSkillId && !CanSummonSiegeGolem(session, player))
            return SkillProtocol.UnsuitableTerms;
        if (SummonOf(player) != null)
        {
            SelfLine(session, SysMsgAlreadyHavePet, "You already have a pet.");
            return SkillProtocol.UnsuitableTerms;
        }

        int corpseTargetId = 0;
        uint corpseWire = 0;
        if (skill.Corpse)
        {
            corpseTargetId = request.TargetObjectId > 0 ? request.TargetObjectId : session.SelectedTargetId;
            if (corpseTargetId <= 0 || !_byId.TryGetValue(corpseTargetId, out var corpse) || !IsSummonCorpse(corpse))
            {
                IncorrectTarget(session);
                return SkillProtocol.UnsuitableTerms;
            }
            if (!VisibleTo(player.ObjectId, corpseTargetId))
            {
                IncorrectTarget(session);
                return SkillProtocol.UnsuitableTerms;
            }
            if (!CorpseIdentityStillValid(corpse, request.PendingTargetWireGeneration))
            {
                IncorrectTarget(session);
                return SkillProtocol.UnsuitableTerms;
            }
            if (!TryEnsureSingleCorpseCastRange(session, player, corpse, request, template, now, out var rangeError))
                return rangeError;
            corpseWire = RequireWireGeneration(corpse);
        }

        if (row.ItemId > 0 && row.ItemCount > 0 && (player.Inventory?.CountOf(row.ItemId) ?? 0) < row.ItemCount)
        {
            SelfLine(session, SysMsgNotEnoughItems, "There are not enough necessary items to use the skill.");
            return SkillProtocol.UnsuitableTerms;
        }

        // Cast on self; a corpse target is re-checked when the cast lands (the deferred path wants a living target).
        int capturedCorpseId = corpseTargetId;
        uint capturedCorpseWire = corpseWire;
        StartStaticCast(session, player, player, request.SkillId, template, levelData, level, now, (_, at) =>
        {
            if (player.Dead || SummonOf(player) != null)
                return;
            if (capturedCorpseId > 0)
            {
                if (!_byId.TryGetValue(capturedCorpseId, out var corpseAtHit)
                    || !IsSummonCorpse(corpseAtHit)
                    || RequireWireGeneration(corpseAtHit) != capturedCorpseWire)
                {
                    IncorrectTarget(session);
                    return;
                }
                // aCis Summon on TARGET_CORPSE_MOB: ConsumeBody on the corpse (e.g. skill 1129).
                DespawnNpc(corpseAtHit);
            }
            SpawnServitor(player, skill, row, level, at);
        });
        return null;
    }

    static bool IsSummonCorpse(ZoneEntity e) =>
        e.Kind == ZoneEntityKind.Npc && e.Summon == null && e.CurHp <= 0 && e.DecayAtMs > 0;

    ZoneEntity? SpawnServitor(ZoneEntity owner, SummonSkill skill, SummonLevel row, int skillLevel, long now)
    {
        _summonTemplates ??= NpcCatalog.LoadDefault();
        var template = _summonTemplates.Get(row.NpcId);

        int objectId = AllocateQuestNpcObjectId();
        // Mobius Summon effect: spawnMe(owner + 20, owner + 20, owner z).
        int x = owner.X + 20, y = owner.Y + 20, z = owner.Z;
        if (_geo.HasGeo(x, y))
            z = _geo.GetHeight(x, y, z);
        long interval = row.UpkeepIntervalSec > 0 ? row.UpkeepIntervalSec * 1000L : 0;
        if (row.UpkeepItemId > 0 && interval == 0)
            interval = SummonCatalog.DefaultUpkeepIntervalSec * 1000L;
        var def = SpawnCatalog.FromTemplate(objectId, template, x, y, z, owner.Heading,
            name: template.Name, attackable: false);
        def = def with { Aggressive = false, AggroRange = 0 };
        var entity = BuildNpcPawn(def);
        entity.InstanceId = owner.InstanceId;
        entity.Title = owner.Name;
        entity.Running = true;
        entity.HomeSet = false;
        entity.Summon = new SummonState
        {
            OwnerObjectId = owner.ObjectId,
            Kind = SummonKindNet.Servitor,
            SkillId = skill.SkillId,
            SkillLevel = skillLevel,
            LifeTotalMs = row.LifeTimeSec * 1000L,
            LifeRemainingMs = row.LifeTimeSec * 1000L,
            UpkeepItemId = row.UpkeepItemId,
            UpkeepCount = row.UpkeepCount,
            UpkeepIntervalMs = interval,
            UpkeepRemainingMs = interval,
            ExpPenalty = (float)row.ExpPenalty,
            Skills = _summonSkills.SkillsOf(template.NpcId),
            NextLifeTickMs = now + SummonLifeTickMs
        };
        RegisterNpcPawn(entity);
        _summonIds.Add(objectId);
        owner.SummonObjectId = objectId;
        FanoutNewNpc(entity);
        SendSummonInfo(entity);
        ZoneLog.Info($"summon spawn owner={owner.ObjectId} skill={skill.SkillId} lv{skillLevel} npc={template.NpcId} object={objectId}");
        return entity;
    }

    // ---------------------------------------------------------------- packets

    SummonInfoNetMsg BuildSummonInfo(ZoneEntity s)
    {
        var st = s.Summon!;
        var info = new SummonInfoNetMsg
        {
            ObjectId = s.ObjectId,
            Kind = st.Kind,
            NpcId = s.NpcId,
            Name = s.Name,
            Level = s.Level,
            Hp = s.CurHp,
            MaxHp = s.MaxHp,
            Mp = s.CurMp,
            MaxMp = s.MaxMp,
            Feed = (int)Math.Max(0, st.LifeRemainingMs / 1000),
            MaxFeed = (int)(st.LifeTotalMs / 1000),
            PAtk = (int)Math.Round(StatMods(s).Apply(CombatStat.PAtk, s.PAtk)),
            PDef = (int)Math.Round(s.PDef),
            MAtk = (int)Math.Round(s.MAtk),
            MDef = (int)Math.Round(s.MDef),
            Accuracy = (int)Math.Round(NpcAccuracy(s)),
            Evasion = (int)Math.Round(NpcEvasion(s)),
            Critical = NpcCritPermille(s) / 10,
            PAtkSpd = NpcPAtkSpd(s),
            CastSpd = NpcMAtkSpd(s),
            RunSpeed = (int)s.RunSpeed,
            Following = st.Following,
            TargetObjectId = st.TargetId,
            SkillIds = st.Skills.Select(static k => k.SkillId).ToArray(),
            Dead = s.Dead || s.CurHp <= 0
        };
        if (st.Pet is { } pet)
            FillPetInfo(info, s, pet);
        return info;
    }

    void SendSummonInfo(ZoneEntity summon)
    {
        if (NetBridge == null || OwnerOf(summon) is not { Session: not null } owner)
            return;
        NetBridge.FanoutSummonInfo([owner.ObjectId], BuildSummonInfo(summon));
    }

    List<int> KnownWatchers(int objectId) => CopyNetWatcherIds(objectId);

    // ---------------------------------------------------------------- removal / death

    /// <summary>Reason: 0 dismissed, 1 lifetime, 2 upkeep, 3 died, 4 owner left.</summary>
    void RemoveSummon(ZoneEntity summon, int reason)
    {
        var st = summon.Summon;
        if (st == null)
            return;
        int id = summon.ObjectId;
        _summonIds.Remove(id);
        if (!_byId.ContainsKey(id))
            return;
        var owner = OwnerOf(summon);
        if (owner != null && owner.SummonObjectId == id)
            owner.SummonObjectId = 0;
        SetMoveActive(summon, false);
        summon.MovePath.Clear();
        SetPendingHit(summon, null);

        // Every player, not only watchers: dismiss/despawn must clear selection and combat intents that still name this id.
        List<int>? watchers = null;
        BeginTargetLossBatch();
        try
        {
            foreach (var player in Players())
            {
                if (player.Session == null)
                    continue;
                if (player.Knownlist.Remove(id))
                {
                    UntrackWatcher(player.ObjectId, id);
                    (watchers ??= []).Add(player.ObjectId);
                }
                if (player.Session.SelectedTargetId == id
                    || player.Intent.AutoAttackTargetId == id
                    || player.Intent.ApproachTargetId == id
                    || player.Intent.PendingCastTargetId == id)
                    QueueKnownlistTargetLoss(player, id);
            }
            FlushTargetLossBatch();
        }
        finally
        {
            EndTargetLossBatch();
        }

        uint despawnGeneration = RequireWireGeneration(summon);
        _aoi.Leave(id);
        summon.DropNetWatcherAudience();
        _byId.Remove(id);
        if (watchers is { Count: > 0 })
            NetBridge?.FanoutEntityDespawn(watchers, id, despawnGeneration);
        if (owner != null)
        {
            summon.SoulshotCharged = false;
            summon.SpiritshotCharge = 0;
            DisableAllBeastAutoShots(owner);
            if (owner.Session != null)
            {
                NetBridge?.FanoutSummonGone([owner.ObjectId], new SummonGoneNetMsg { ObjectId = id, Kind = st.Kind, Reason = reason });
                if (st.Kind == SummonKindNet.Pet)
                    SendPlayerActionState(owner);
            }
        }
        ZoneLog.Info($"summon gone object={id} owner={st.OwnerObjectId} reason={reason}");
    }

    void SummonDied(ZoneEntity summon, ZoneEntity? killer, long now)
    {
        var st = summon.Summon!;
        summon.CurHp = 0;
        summon.Dead = true;
        st.TargetId = 0;
        st.ResumeAttackTargetId = 0;
        ClearSummonPendingSkill(st);
        st.MoveOrder = false;
        SetMoveActive(summon, false);
        summon.MovePath.Clear();
        SetPendingHit(summon, null);
        st.DecayAtMs = now + SummonCorpseMs;
        if (st.Pet is { } pet && OwnerOf(summon) is { } petOwner)
            PetDied(petOwner, summon, pet, now);
        var watchers = KnownWatchers(summon.ObjectId);
        foreach (int w in watchers)
        {
            if (_byId.TryGetValue(w, out var p) && p.Session is { } ws && p.Intent.AutoAttackTargetId == summon.ObjectId)
                p.Intent.AutoAttackTargetId = 0;
        }
        if (watchers.Count > 0)
            NetBridge?.FanoutDie(watchers, summon.ObjectId, RequireWireGeneration(summon), killer == null ? 0 : CreditOf(killer).ObjectId);
        summon.SoulshotCharged = false;
        summon.SpiritshotCharge = 0;
        if (OwnerOf(summon) is { } shotOwner)
            DisableAllBeastAutoShots(shotOwner);
        summon.CombatUntilUnixMs = 0;
        StopSummonAttackStanceDisplay(summon);
        SendSummonInfo(summon);
    }

    /// <summary>Hit on a summon (melee, skill): CP/HP, bars to the owner, PvP for a player attacker, death.</summary>
    DamageSplit DamageSummon(ZoneEntity attacker, ZoneEntity summon, int damage, long now)
    {
        DuelNoteOutsideHit(attacker, summon);
        RefreshCombatStanceActor(attacker, now);
        if (OwnerOf(summon) is { } dmgOwner)
            RefreshSharedOwnerCombatStance(dmgOwner, now);
        if (damage <= 0 || summon.Dead)
            return DamageSplit.None;
        var dealt = ApplyTargetDamage(summon, attacker, damage);
        FanoutVitals(summon, StatusFor(summon));
        SyncNeedRegen(summon);
        if (summon.CurHp <= 0)
            SummonDied(summon, attacker, now);
        else
            SendSummonInfo(summon);
        return dealt.Split;
    }

    void UnsummonOnLeave(ZoneEntity player)
    {
        if (SummonOf(player) is { } summon)
        {
            if (summon.Summon?.Pet != null)
                StorePet(player, summon, commitBag: true);
            RemoveSummon(summon, 4);
        }
        player.SummonObjectId = 0;
    }

    /// <summary>Mobius <c>OlympiadGame.removals</c>: pets leave; servitors stay but lose buffs and orders.</summary>
    void PrepareOlympiadSummons(ZoneEntity player)
    {
        if (SummonOf(player) is not { Summon: { } st } summon)
            return;
        if (st.Pet != null)
        {
            UnsummonOnLeave(player);
            return;
        }
        st.TargetId = 0;
        st.PendingSkillId = 0;
        st.MoveOrder = false;
        st.Following = false;
        SetMoveActive(summon, false);
        summon.MovePath.Clear();
        summon.Abnormals.Clear();
    }

    /// <summary>Mobius <c>Player.teleToLocation</c> takes the summon along.</summary>
    void SummonFollowTeleport(ZoneEntity owner)
    {
        if (SummonOf(owner) is not { } summon || summon.Dead)
            return;
        var st = summon.Summon!;
        st.TargetId = 0;
        st.PendingSkillId = 0;
        st.MoveOrder = false;
        SetMoveActive(summon, false);
        summon.MovePath.Clear();
        summon.InstanceId = owner.InstanceId;
        summon.X = owner.X + 20;
        summon.Y = owner.Y + 20;
        summon.Z = owner.Z;
        _aoi.Move(summon.ObjectId, summon.X, summon.Y);
        RefreshNpcWatchers(summon);
        BroadcastNpcMove(summon, summon.X, summon.Y, summon.Z);
    }

    // ---------------------------------------------------------------- tick

    void TickSummons(long now)
    {
        if (_summonIds.Count == 0)
            return;
        foreach (int id in _summonIds.ToArray())
        {
            if (!_byId.TryGetValue(id, out var s) || s.Summon is not { } st)
            {
                _summonIds.Remove(id);
                continue;
            }
            var owner = OwnerOf(s);
            if (owner?.Session == null)
            {
                RemoveSummon(s, 4);
                continue;
            }
            if (st.Pet is { } pet && owner.Inventory?.Find(pet.ControlObjectId) == null)
            {
                // The collar left the owner's bag (traded, dropped, destroyed): the pet goes back.
                UnsummonPet(owner, s, 0);
                continue;
            }
            if (s.Dead || s.CurHp <= 0)
            {
                if (st.DecayAtMs > 0 && now >= st.DecayAtMs)
                {
                    if (st.Pet is { } deadPet)
                        PetDecayed(owner, s, deadPet);
                    else
                        RemoveSummon(s, 3);
                }
                continue;
            }
            if (st.Pet is { } fedPet)
            {
                if (now >= fedPet.NextFeedMs)
                {
                    fedPet.NextFeedMs = now + PetFeedTickMs;
                    if (!TickPetFeed(owner, s, fedPet, now))
                        continue;
                }
                if (fedPet.Fed <= 0)
                    continue; // aCis: PET_REFUSING_ORDER (1864) on commands; no follow / attack while at 0 feed
                if (ThinkPetPickup(owner, s, fedPet, now))
                    continue;
            }
            if (now >= st.NextLifeTickMs)
            {
                st.NextLifeTickMs = now + SummonLifeTickMs;
                if (!TickSummonLife(owner, s, st))
                    continue;
            }
            ThinkSummon(owner, s, st, now);
        }
    }

    /// <summary>Mobius <c>Servitor.run</c>: −5 s of life, upkeep item on its interval, SetSummonRemainTime.</summary>
    bool TickSummonLife(ZoneEntity owner, ZoneEntity s, SummonState st)
    {
        st.LifeRemainingMs -= SummonLifeTickMs;
        var session = owner.Session!;
        if (st.LifeRemainingMs < 0)
        {
            SelfLine(session, SysMsgServitorPassedAway, "Servitor passed away.");
            RemoveSummon(s, 1);
            return false;
        }
        if (st.UpkeepIntervalMs > 0 && st.UpkeepItemId > 0 && st.UpkeepCount > 0)
        {
            st.UpkeepRemainingMs -= SummonLifeTickMs;
            if (st.UpkeepRemainingMs <= 0)
            {
                var inventory = owner.Inventory;
                var changes = new List<InventoryUpdateEntryMsg>();
                if (inventory != null && RecordConsume(owner, st.UpkeepItemId, st.UpkeepItemId, st.UpkeepCount, changes))
                {
                    FanInventory(session, Collapse(changes));
                    SaveInventory(session, inventory);
                    string item = _game.Items.Require(st.UpkeepItemId).Name;
                    SelfLine(session, SysMsgSummonedMonsterUses, $"A summoned monster uses {item}.", item);
                    st.UpkeepRemainingMs = st.UpkeepIntervalMs;
                }
                else
                {
                    SelfLine(session, SysMsgServitorUpkeepFailed,
                        "Since you do not have enough items to maintain the servitor's stay, the servitor will disappear.");
                    RemoveSummon(s, 2);
                    return false;
                }
            }
        }
        SendSummonInfo(s);
        return true;
    }

    void ThinkSummon(ZoneEntity owner, ZoneEntity s, SummonState st, long now)
    {
        if (IsActionBlocked(s) || IsImmobilized(s))
            return;
        if (s.CastingUntilMs > now)
            return;
        if (st.TargetId == 0 && st.PendingSkillId == 0 && st.Pet?.PickupTargetId is not > 0 && !st.MoveOrder)
            st.Following = st.StartFollow;

        ZoneEntity? target = null;
        ZoneEntity? skillTarget = null;
        if (st.PendingSkillId != 0)
        {
            int skillTargetId = st.PendingSkillTargetId > 0 ? st.PendingSkillTargetId : st.TargetId;
            if (skillTargetId > 0 && _byId.TryGetValue(skillTargetId, out var stgt) &&
                ValidSummonSkillTarget(owner, s, stgt, st.PendingSkillId))
                skillTarget = stgt;
            else
            {
                CompleteSummonSkillOrder(st);
                SendSummonInfo(s);
            }
        }

        if (st.TargetId != 0)
        {
            if (_byId.TryGetValue(st.TargetId, out var t) && ValidSummonTarget(owner, s, t))
                target = t;
            else if (st.PendingSkillId == 0)
            {
                st.TargetId = 0;
                st.Following = st.StartFollow;
                SendSummonInfo(s);
            }
        }

        if (skillTarget != null)
        {
            TrySummonSkill(s, st, skillTarget, owner, now);
            return;
        }

        if (target != null)
        {
            int reach = AttackReachAgainst(s, target);
            if (!ZoneCombat.Within(s.X, s.Y, target.X, target.Y, reach) || !CanSeeTarget(s, target))
            {
                SummonApproach(s, target, reach, now);
                return;
            }
            if (s.MoveActive)
            {
                StopTimedMove(s);
                BroadcastNpcMove(s, s.X, s.Y, s.Z);
            }
            // NextAttackMs: the post-skill delay; the swing in flight is the attack state (ready-to-act re-thinks).
            if (now < st.NextAttackMs || !CanStartSwing(s, now))
                return;
            SummonSwing(s, target, now);
            return;
        }

        if (st.MoveOrder)
        {
            if (!s.MoveActive)
                st.MoveOrder = false;
            return;
        }
        if (!st.Following || owner.InstanceId != s.InstanceId)
            return;
        if (!ZoneCombat.Within(s.X, s.Y, owner.X, owner.Y, SummonFollowRange))
            SummonApproach(s, owner, SummonFollowStop, now);
    }

    /// <summary>
    /// Skill-order target: combat skills keep <see cref="ValidSummonTarget"/>; support / owner-target skills
    /// may land on the owner or the summon itself (Mobius <c>useMagic</c> on <c>player.getTarget()</c> / owner).
    /// </summary>
    bool ValidSummonSkillTarget(ZoneEntity owner, ZoneEntity s, ZoneEntity t, int skillId)
    {
        var template = _game.Skills.Find(skillId);
        if (template != null && IsCorpseMobSkill(template))
        {
            if (t.InstanceId != s.InstanceId || !ZoneCombat.Within(s.X, s.Y, t.X, t.Y, SummonMaxChase))
                return false;
            return t.Kind == ZoneEntityKind.Npc && t.Dead && ZoneCombat.TakesNpcCombatDamage(t.NpcType, t.Attackable);
        }

        if (template != null && (IsAuraTarget(template) || IsFrontAuraTarget(template)) && !SummonSkillIsFriendly(skillId))
            return ReferenceEquals(t, s) && !t.Dead && t.CurHp > 0 && t.InstanceId == s.InstanceId;

        if (t.Dead || t.CurHp <= 0 || t.InstanceId != s.InstanceId)
            return false;
        if (!ZoneCombat.Within(s.X, s.Y, t.X, t.Y, SummonMaxChase))
            return false;
        if (SummonSkillIsFriendly(skillId))
            return ReferenceEquals(t, owner) || ReferenceEquals(t, s) || t.Kind is ZoneEntityKind.Player or ZoneEntityKind.Npc;
        if (t.SiegeNpc?.Role is SiegeNpcRole.Door or SiegeNpcRole.Flag)
        {
            var st = s.Summon;
            return st != null && IsSiegeServitor(st) && SummonSiegeStructureAttackAllowed(owner, t);
        }
        return ValidSummonTarget(owner, s, t);
    }

    bool SummonSkillIsFriendly(int skillId)
    {
        if (_skillCombat.TryGet(skillId, out _))
            return false;
        var template = _game.Skills.Find(skillId);
        if (template == null)
            return false;
        if (template.IsDebuffSkill)
            return false;
        if (template.IsAcisDrain)
            return false;
        if (_skillEffects.TryGet(skillId, out var rows))
        {
            foreach (var row in rows)
            {
                if (row.Name.Equals("DamOverTime", StringComparison.OrdinalIgnoreCase) ||
                    row.Name.Equals("Debuff", StringComparison.OrdinalIgnoreCase) ||
                    row.Name.Equals("Root", StringComparison.OrdinalIgnoreCase))
                    return false;
            }
        }
        return true;
    }

    bool ValidSummonTarget(ZoneEntity owner, ZoneEntity s, ZoneEntity t)
    {
        if (ReferenceEquals(t, s) || ReferenceEquals(t, owner) || t.Dead || t.CurHp <= 0)
            return false;
        if (t.Kind is not (ZoneEntityKind.Npc or ZoneEntityKind.Player) || t.InstanceId != s.InstanceId)
            return false;
        if (!ZoneCombat.Within(s.X, s.Y, t.X, t.Y, SummonMaxChase))
            return false;
        if (t.SiegeNpc?.Role is SiegeNpcRole.Door or SiegeNpcRole.Flag)
        {
            var st = s.Summon;
            return st != null && IsSiegeServitor(st) && SummonSiegeStructureAttackAllowed(owner, t);
        }

        return true;
    }

    /// <summary>
    /// Walk a summon to <paramref name="reach"/> of its target. The stop folds the target height in
    /// (<see cref="ApproachStopDistance"/>), the same way the player and mob approaches do, so the follow-up
    /// <c>Within(…, reach)</c> gate is satisfiable.
    /// </summary>
    void SummonApproach(ZoneEntity s, ZoneEntity target, int reach, long now)
    {
        double dx = target.X - s.X, dy = target.Y - s.Y;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        double stopAt = ApproachStopDistance(reach, Math.Abs(target.Z - s.Z));
        if (dist <= stopAt)
            return;
        int destX = (int)Math.Round(target.X - dx / dist * stopAt);
        int destY = (int)Math.Round(target.Y - dy / dist * stopAt);
        long ddx = destX - (long)s.MoveDestX, ddy = destY - (long)s.MoveDestY;
        if (s.MoveActive && ddx * ddx + ddy * ddy <= 40L * 40L)
            return;
        StartNpcMove(s, destX, destY, target.Z, now);
    }

    void SummonSwing(ZoneEntity s, ZoneEntity target, long now)
    {
        int pAtkSpd = NpcPAtkSpd(s);
        int atkMs = ZoneCombat.AttackTimeMs(pAtkSpd);
        bool hadSoulshot = s.SoulshotCharged;
        var (damage, flags) = NpcMeleeRoll(s, target);
        bool rechargeBeast = hadSoulshot && !s.SoulshotCharged;
        if (OwnerOf(s) is { } owner)
            RefreshSharedOwnerCombatStance(owner, now);
        var attack = new AttackMsg
        {
            AttackerObjectId = s.ObjectId,
            AttackerWireGeneration = RequireWireGeneration(s),
            TargetObjectId = target.ObjectId,
            TargetWireGeneration = RequireWireGeneration(target),
            Damage = damage,
            Flags = flags,
            AttackerX = s.X,
            AttackerY = s.Y,
            AttackerZ = s.Z,
            TargetX = target.X,
            TargetY = target.Y,
            TargetZ = target.Z
        };
        StartSwing(s, target, attack, atkMs, now, "summon",
            [new SwingHit(damage, flags, atkMs / 2, RechargeShots: rechargeBeast)],
            ("npcId", s.NpcId), ("pAtkSpd", pAtkSpd));
    }

    /// <summary>Ordered skill: run into cast range, then cast it like an NPC attack skill (owner gets the credit).</summary>
    void TrySummonSkill(ZoneEntity s, SummonState st, ZoneEntity target, ZoneEntity owner, long now)
    {
        int skillId = st.PendingSkillId;
        int level = st.PendingSkillLevel;
        if (level <= 0)
        {
            var known = st.Skills.FirstOrDefault(k => k.SkillId == skillId);
            level = known.SkillId == 0 ? 0 : known.Level;
        }
        if (level <= 0)
        {
            CompleteSummonSkillOrder(st);
            return;
        }

        if (_skillCombat.TryGet(skillId, out var combat) && combat != null)
        {
            level = Math.Clamp(level, 1, Math.Max(1, combat.Levels));
            if (s.SkillReuseUntilMs.TryGetValue(skillId, out long until) && until > now)
            {
                CompleteSummonSkillOrder(st);
                return;
            }
            if (s.CurMp < combat.MpAt(level) + combat.MpInitialAt(level))
            {
                CompleteSummonSkillOrder(st);
                return;
            }
            int range = combat.CastRange > 0
                ? SkillCastReach(combat.CastRange, s, target)
                : AttackReachAgainst(s, target);
            if (!ReferenceEquals(s, target) &&
                (!ZoneCombat.Within(s.X, s.Y, target.X, target.Y, range) || !CanSeeTarget(s, target)))
            {
                if (st.PendingSkillShift)
                {
                    if (OwnerOf(s)?.Session is { } session)
                        SelfLine(session, SysMsgTargetOutOfRange, "Your target is out of range.");
                    CompleteSummonSkillOrder(st);
                    return;
                }
                SummonApproach(s, target, range, now);
                return;
            }
            if (s.MoveActive)
            {
                StopTimedMove(s);
                BroadcastNpcMove(s, s.X, s.Y, s.Z);
            }
            bool forced = st.PendingSkillForced;
            CompleteSummonSkillOrder(st);
            if (CastSummonCombatSkill(s, owner, target, skillId, level, combat, forced, now))
            {
                st.NextAttackMs = s.CastingUntilMs;
                RefreshSharedOwnerCombatStance(owner, now);
            }
            return;
        }

        var template = _game.Skills.Require(skillId);
        if (!template.TryLevelData(level, out var levelData))
        {
            CompleteSummonSkillOrder(st);
            return;
        }
        if (s.SkillReuseUntilMs.TryGetValue(skillId, out long supportUntil) && supportUntil > now)
        {
            CompleteSummonSkillOrder(st);
            return;
        }
        if (s.CurMp < levelData.MpConsume + levelData.MpInitialConsume)
        {
            CompleteSummonSkillOrder(st);
            return;
        }
        if (levelData.HpConsume > 0 && s.CurHp <= levelData.HpConsume)
        {
            CompleteSummonSkillOrder(st);
            return;
        }
        int supportRange = template.CastRange > 0
            ? SkillCastReach(template.CastRange, s, target)
            : AttackReachAgainst(s, target);
        if (!ReferenceEquals(s, target) &&
            (!ZoneCombat.Within(s.X, s.Y, target.X, target.Y, supportRange) || !CanSeeTarget(s, target)))
        {
            if (st.PendingSkillShift)
            {
                if (OwnerOf(s)?.Session is { } session)
                    SelfLine(session, SysMsgTargetOutOfRange, "Your target is out of range.");
                CompleteSummonSkillOrder(st);
                return;
            }
            SummonApproach(s, target, supportRange, now);
            return;
        }
        if (s.MoveActive)
        {
            StopTimedMove(s);
            BroadcastNpcMove(s, s.X, s.Y, s.Z);
        }
        bool supportForced = st.PendingSkillForced;
        CompleteSummonSkillOrder(st);
        CastSummonSupportSkill(s, owner, target, template, levelData, level, supportForced, now);
        st.NextAttackMs = s.CastingUntilMs;
    }

    bool CastSummonCombatSkill(
        ZoneEntity s,
        ZoneEntity owner,
        ZoneEntity primary,
        int skillId,
        int level,
        SkillCombatData combat,
        bool forced,
        long now)
    {
        var template = _game.Skills.Find(skillId);
        if (template is { } areaTemplate && (IsMultiHostileTarget(areaTemplate) || IsCorpseMobSkill(areaTemplate)))
        {
            int mpInitial = combat.MpInitialAt(level);
            int mp = combat.MpAt(level);
            if (s.CurMp < mpInitial + mp)
                return false;
            s.CurMp = Math.Max(0, s.CurMp - mpInitial);
            var times = NpcCastTimes(s, skillId, level);
            int hitTime = times.HitMs;
            int castTime = times.CastMs;
            int reuse = combat.ReuseDelayMs;
            if (reuse > 0)
                s.SkillReuseUntilMs[skillId] = now + reuse;
            s.Heading = ZoneCombat.HeadingFrom(s.X, s.Y, primary.X, primary.Y);
            FanoutNpcMagicSkillUse(s, primary, skillId, level, hitTime, reuse, castTime);
            s.CastingUntilMs = now + castTime;
            s.NextMobAttackMs = s.CastingUntilMs;
            BeginSummonCastShots(s);
            SetPendingHit(s, new PendingSkillHit(primary.ObjectId, 0, now + hitTime, combat, level)
            {
                SkillId = skillId,
                EscapeRange = 0,
                TargetIsNpc = true,
                SpiritshotAtEffect = -1,
                Apply = (Action<ZoneEntity, long>)((_, at) =>
                {
                    s.CurMp = Math.Max(0, s.CurMp - mp);
                    ApplySummonMultiTargetCombatHits(s, owner, primary, areaTemplate, level, combat, skillId, forced, at);
                })
            });
            if (hitTime == 0)
                ResolveNpcPendingHit(s, now);
            return true;
        }

        if (CastNpcAttackSkill(s, primary, new NpcAiSkill(skillId, level), combat, now))
        {
            // Single-target hits get PvP credit in ApplyNpcSkillDamage; stash forced on pending hit via recheck at damage time is already owner-based.
            return true;
        }
        return false;
    }

    /// <summary>
    /// Mobius AREA / AURA center skills include the selected target even when AOI iteration skips it
    /// (fresh spawns, edge of visible set). Player casts use the same <see cref="HostileAffectTargets"/> set.
    /// </summary>
    void ApplySummonMultiTargetCombatHits(
        ZoneEntity s,
        ZoneEntity owner,
        ZoneEntity primary,
        SkillDefinition template,
        int level,
        SkillCombatData combat,
        int skillId,
        bool forced,
        long now)
    {
        int affectRange = ResolveAffectRange(template, level);
        var victims = HostileAffectTargets(s, primary, template, level);
        CaptureSummonEffectShots(s);
        var st = s.Summon!;
        bool soulCap = combat.IsPhysical && st.EffectSoulshot;
        int spiritCap = st.EffectSpiritshot;
        var hit = new HashSet<int>();
        foreach (var victim in victims)
        {
            hit.Add(victim.ObjectId);
            ApplySummonCombatSkillHit(s, owner, victim, combat, level, skillId, forced, now, soulCap, spiritCap);
        }

        if (!primary.Dead && primary.CurHp > 0 && !hit.Contains(primary.ObjectId) &&
            IsAttackable(s, primary) && !RefusedHostileSkillVictim(s, primary, primary) &&
            primary.InstanceId == s.InstanceId)
        {
            int cx = IsAuraTarget(template) || IsFrontAuraTarget(template) ? s.X : primary.X;
            int cy = IsAuraTarget(template) || IsFrontAuraTarget(template) ? s.Y : primary.Y;
            if (ZoneCombat.InCastRange(cx, cy, primary.X, primary.Y, affectRange))
                ApplySummonCombatSkillHit(s, owner, primary, combat, level, skillId, forced, now, soulCap, spiritCap);
        }

        CommitSummonCastShots(s, combat);
    }

    void ApplySummonCombatSkillHit(
        ZoneEntity s,
        ZoneEntity owner,
        ZoneEntity target,
        SkillCombatData combat,
        int level,
        int skillId,
        bool forced,
        long now,
        bool soulshotCaptured = false,
        int spiritshotCaptured = 0)
    {
        if (owner.Session is { } session &&
            !SummonTargetAllowed(session, owner, s, target, forced))
            return;
        var roll = RollNpcSkillDamage(s, target, combat, level,
            combat.IsPhysical ? soulshotCaptured : null,
            spiritshotCaptured > 0 ? spiritshotCaptured : null,
            dischargeShots: false);
        if (roll.Damage <= 0 && roll.Lethal == ZoneCombat.LethalOutcome.None)
            return;
        var template = _game.Skills.Find(skillId) ?? _game.Skills.Require(skillId);
        FlagHostileSkillPvP(owner, target, now);
        var reflect = RollAcisSkillReflect(target, template, s);
        var (damage, magicRedirect, physicalVengeance) = ResolveSkillReflectDamage(s, target, template, roll.Damage, reflect);
        int displayed = magicRedirect ? 0 : damage;
        if (magicRedirect && damage > 0)
            ApplyAcisMagicVengeanceRedirect(target, s, damage, now, roll.Flags);
        else if (damage > 0)
            ApplyNpcSkillDamage(s, target, damage, now, skillId, level, roll.Flags);
        if (physicalVengeance > 0)
        {
            bool chargeStyle = string.Equals(template.AcisSkillType, "CHARGEDAM", StringComparison.OrdinalIgnoreCase);
            ApplyAcisSkillVengeanceDamage(target, s, physicalVengeance, skillId, now, roll.Flags, chargeDamStyle: chargeStyle);
        }

        FanoutSkillHitLaunched(s, skillId, level, target, displayed, roll.Flags);
        if (template.IsDebuffSkill && template.TryLevelData(level, out var debuffLevel))
        {
            int prev = s.EffectSpiritshotCharge;
            if (spiritshotCaptured > 0)
                s.EffectSpiritshotCharge = spiritshotCaptured;
            try
            {
                if (ZoneCombat.SkillReflectSucceedApplies(reflect, template.AcisSkillType, damageSkillPath: true))
                {
                    if (s.Dead || s.CurHp <= 0)
                        return;
                    TryApplyReflectedDamageSkillAbnormal(s, target, template, level, now, reflect);
                }
                else
                    ApplyAbnormalFromSkill(template, debuffLevel, target, now, attacker: s,
                        shieldDefenseOverride: roll.AcisShieldDefense);
            }
            finally
            {
                s.EffectSpiritshotCharge = prev;
            }
        }
    }

    static void ClearSummonPendingSkill(SummonState st)
    {
        st.PendingSkillId = 0;
        st.PendingSkillLevel = 0;
        st.PendingSkillTargetId = 0;
        st.PendingSkillShift = false;
        st.PendingSkillForced = false;
        st.PendingSkillReturnToFollow = false;
    }

    void CompleteSummonSkillOrder(SummonState st)
    {
        bool returnToFollow = st.PendingSkillReturnToFollow;
        if (st.ResumeAttackTargetId > 0)
        {
            ClearSummonPendingSkill(st);
            st.TargetId = st.ResumeAttackTargetId;
            st.ResumeAttackTargetId = 0;
            return;
        }
        ClearSummonPendingSkill(st);
        if (returnToFollow)
        {
            st.TargetId = 0;
            st.Following = st.StartFollow;
        }
    }

    void CastSummonSupportSkill(
        ZoneEntity s,
        ZoneEntity owner,
        ZoneEntity target,
        Fineage.Game.Skills.SkillDefinition template,
        Fineage.Game.Skills.SkillLevelData levelData,
        int level,
        bool forced,
        long now)
    {
        var skill = new Fineage.Zone.Npcs.NpcAiSupportSkill(
            template.SkillId,
            level,
            template.ReuseDelayMsAt(level),
            levelData.MpConsume,
            levelData.MpInitialConsume,
            Amount: levelData.Power,
            AbnormalTimeSeconds: template.AbnormalTimeSeconds,
            AbnormalLevel: levelData.AbnormalLevel,
            Slot: template.AbnormalType);
        var kind = template.IsDebuffSkill ? NpcSupportKind.Debuff
            : template.IsBuffSkill ? NpcSupportKind.Buff
            : NpcSupportKind.Heal;
        s.CurMp = Math.Max(0, s.CurMp - skill.MpInitial);
        BeginSummonCastShots(s);
        var times = NpcCastTimes(s, skill.SkillId, skill.Level);
        int hitTime = times.HitMs;
        if (skill.ReuseDelayMs > 0)
            s.SkillReuseUntilMs[skill.SkillId] = now + skill.ReuseDelayMs;
        s.Heading = ZoneCombat.HeadingFrom(s.X, s.Y, target.X, target.Y);
        int castTime = times.CastMs;
        FanoutNpcMagicSkillUse(s, target, skill.SkillId, skill.Level, hitTime, skill.ReuseDelayMs, castTime);
        s.CastingUntilMs = now + castTime;
        s.NextMobAttackMs = s.CastingUntilMs;
        int mpStep = skill.Mp;
        int hpStep = levelData.HpConsume;
        SetPendingHit(s, new PendingSkillHit(target.ObjectId, 0, now + hitTime, null, skill.Level)
        {
            SkillId = skill.SkillId,
            EscapeRange = ReferenceEquals(s, target) ? 0 : Math.Max(template.EffectRange, 600),
            TargetIsNpc = target.Kind == ZoneEntityKind.Npc,
            SpiritshotAtEffect = -1,
            Apply = (Action<ZoneEntity, long>)((_, at) =>
            {
                CaptureSummonEffectShots(s);
                s.CurMp = Math.Max(0, s.CurMp - mpStep);
                if (hpStep > 0)
                    s.CurHp = Math.Max(1, s.CurHp - hpStep); // hp-write: summon skill HP cost (Mobius reduceHp isHPConsumption)
                foreach (var recipient in CollectSummonSupportRecipients(s, owner, target, template, level))
                    ApplySummonSupportEffect(s, owner, recipient, template, levelData, level, skill, kind, forced, at);
                CommitSummonCastShots(s, spiritTemplate: template);
            })
        });
        if (hitTime == 0)
            ResolveNpcPendingHit(s, now);
    }

    List<ZoneEntity> CollectSummonSupportRecipients(
        ZoneEntity s,
        ZoneEntity owner,
        ZoneEntity primary,
        SkillDefinition template,
        int level)
    {
        if (template.TargetType.Equals("PARTY", StringComparison.OrdinalIgnoreCase))
            return CollectPartyEscapeTargets(owner, template, level);

        if (IsAuraTarget(template) || IsFrontAuraTarget(template))
        {
            if (template.IsDebuffSkill || IsMultiHostileTarget(template))
                return HostileAffectTargets(s, primary, template, level);
            return [primary];
        }

        if (IsAreaTarget(template) || IsFrontAreaTarget(template))
        {
            if (template.IsDebuffSkill || IsMultiHostileTarget(template))
                return HostileAffectTargets(s, primary, template, level);
        }

        return [primary];
    }

    void ApplySummonSupportEffect(
        ZoneEntity caster,
        ZoneEntity owner,
        ZoneEntity target,
        Fineage.Game.Skills.SkillDefinition template,
        Fineage.Game.Skills.SkillLevelData levelData,
        int level,
        Fineage.Zone.Npcs.NpcAiSupportSkill skill,
        NpcSupportKind kind,
        bool forced,
        long now)
    {
        if (template.IsDebuffSkill && owner.Session is { } session &&
            !SummonTargetAllowed(session, owner, caster, target, forced))
            return;
        var targetPc = CreditOf(target);
        if (template.IsDebuffSkill && targetPc.Kind == ZoneEntityKind.Player && !ReferenceEquals(targetPc, owner))
            UpdatePvPStatus(owner, targetPc, now);
        else if (!template.IsDebuffSkill && kind != NpcSupportKind.Debuff)
            FlagForcedSupport(owner, target, forced, now);
        if (OwnerOf(caster) is { } supportOwner && SummonSupportRefreshesOwnerCombat(template, kind))
            RefreshSharedOwnerCombatStance(supportOwner, now);
        if (HasRecoveryAmount(template, levelData, level))
            ApplyRecoveryEffects(caster, target, template, levelData, level);
        if (_skillEffects.TryGet(template.SkillId, out var rows))
        {
            foreach (var row in rows)
            {
                if (!row.Name.Equals("DispelBySlot", StringComparison.OrdinalIgnoreCase) &&
                    !row.Name.Equals("DispelBySlotProbability", StringComparison.OrdinalIgnoreCase))
                    continue;
                int rate = row.Rate > 0 ? row.Rate : 100;
                if (row.Name.Equals("DispelBySlotProbability", StringComparison.OrdinalIgnoreCase) &&
                    Rng(_combatRandom, caster).Next(100) >= rate)
                    continue;
                int removed = 0;
                foreach (var (slot, count) in CleansedSlots([row], level))
                    removed += ZoneAbnormals.DispelBySlot(target.Abnormals, slot, count);
                if (removed > 0)
                    FanoutAbnormal(target);
            }
        }
        if (template.AppliesAbnormal)
            ApplyAbnormalFromSkill(template, levelData, target, now, attacker: caster, force: !template.IsDebuff);
        else if (kind == NpcSupportKind.Heal && !HasRecoveryAmount(template, levelData, level) && skill.Amount > 0)
            ApplyNpcSupportEffect(caster, target, skill, NpcSupportKind.Heal, now);
    }

    static bool SummonSupportRefreshesOwnerCombat(SkillDefinition template, NpcSupportKind kind) =>
        template.IsDebuffSkill || kind == NpcSupportKind.Debuff
        || (kind != NpcSupportKind.Heal && kind != NpcSupportKind.Buff && !template.IsBuffSkill);

    // ---------------------------------------------------------------- commands

    public Task<string?> TrySummonCommandAsync(ZoneSession session, SummonCommandNetMsg msg, CancellationToken ct)
    {
        if (!IsLive(session))
            return Task.FromResult<string?>("world");
        return Task.FromResult(WithDeferredInventoryPersist(() => TrySummonCommand(session, msg)));
    }

    string? TrySummonCommand(ZoneSession session, SummonCommandNetMsg msg)
    {
        if (RefuseClientTeleportPendingForSession(session) is { } teleportPending)
            return teleportPending;
        if (!_byId.TryGetValue(session.ObjectId, out var owner) || owner.Session == null)
            return "world";
        if (SummonOf(owner) is not { Summon: { } st } s)
            return null; // Mobius RequestActionUse with no summon: ActionFailed only.
        long now = NowUnixMs();
        bool dead = s.Dead || s.CurHp <= 0;
        if (dead && msg.Kind != SummonCommandKind.Unsummon)
            return null;
        if (owner.Dead && msg.Kind != SummonCommandKind.Unsummon)
            return null;
        var pet = st.Pet;
        if (pet != null && pet.Fed <= 0 && msg.Kind is not (SummonCommandKind.Unsummon or SummonCommandKind.TakeItem or SummonCommandKind.GiveItem or SummonCommandKind.UseItem))
        {
            SelfLine(session, SysMsgPetUnresponsive, "Your pet/servitor is unresponsive and will not obey any orders.");
            return null;
        }
        if (pet != null && msg.Kind != SummonCommandKind.PickUp)
            pet.PickupTargetId = 0;

        switch (msg.Kind)
        {
            case SummonCommandKind.Follow:
                OrderFollow(s, st);
                return null;
            case SummonCommandKind.Stay:
                OrderStay(s, st);
                return null;
            case SummonCommandKind.Stop:
                OrderStop(s, st);
                return null;
            case SummonCommandKind.Move:
                st.StartFollow = false;
                st.Following = false;
                ClearSummonOrder(st, s, halt: false);
                st.MoveOrder = true;
                StartNpcMove(s, msg.X, msg.Y, msg.Z, now);
                break;
            case SummonCommandKind.Attack:
                {
                    int targetId = msg.TargetObjectId > 0 ? msg.TargetObjectId : session.SelectedTargetId;
                    if (targetId > 0 && _byId.TryGetValue(targetId, out var target))
                        OrderAttack(session, owner, s, st, target, msg.Forced);
                    return null;
                }
            case SummonCommandKind.UseSkill:
                {
                    int targetId = msg.TargetObjectId > 0 ? msg.TargetObjectId : session.SelectedTargetId;
                    if (!_byId.TryGetValue(targetId, out var target) || !SummonTargetAllowed(session, owner, s, target, msg.Forced))
                    {
                        SelfLine(session, SysMsgSummonWrongTarget, "The target of the summoned monster is wrong.");
                        return null;
                    }
                    if (!st.Skills.Any(k => k.SkillId == msg.SkillId))
                        return null;
                    bool hadPendingSkill = st.PendingSkillId != 0;
                    st.PendingSkillId = msg.SkillId;
                    st.PendingSkillLevel = 0;
                    st.PendingSkillTargetId = 0;
                    st.PendingSkillShift = false;
                    st.PendingSkillForced = msg.Forced;
                    if (!hadPendingSkill)
                        st.PendingSkillReturnToFollow = st.TargetId == 0 && st.ResumeAttackTargetId == 0;
                    if (st.TargetId > 0 && st.TargetId != target.ObjectId && st.ResumeAttackTargetId == 0)
                        st.ResumeAttackTargetId = st.TargetId;
                    st.TargetId = target.ObjectId;
                    st.MoveOrder = false;
                    break;
                }
            case SummonCommandKind.Unsummon when pet != null:
                OrderUnsummonPet(session, owner, s, st, now);
                return null;
            case SummonCommandKind.PickUp when pet != null:
                if (dead || !_byId.TryGetValue(msg.TargetObjectId > 0 ? msg.TargetObjectId : session.SelectedTargetId, out var ground) ||
                    ground.Kind != ZoneEntityKind.GroundItem)
                    return null;
                st.TargetId = 0;
                st.ResumeAttackTargetId = 0;
                ClearSummonPendingSkill(st);
                st.MoveOrder = false;
                pet.PickupTargetId = ground.ObjectId;
                break;
            case SummonCommandKind.GiveItem when pet != null:
                GiveItemToPet(session, owner, s, pet, msg.ItemObjectId, msg.Count);
                return null;
            case SummonCommandKind.TakeItem when pet != null:
                TakeItemFromPet(session, owner, s, pet, msg.ItemObjectId, msg.Count);
                return null;
            case SummonCommandKind.UseItem when pet != null:
                PetUseItem(session, owner, s, pet, msg.ItemObjectId);
                return null;
            case SummonCommandKind.Unsummon:
                OrderUnsummonServitor(session, s, st, now);
                return null;
            default:
                // Pet-only commands (pick up, pet inventory) are not for servitors.
                return null;
        }

        SendSummonInfo(s);
        return null;
    }

    void HaltSummon(ZoneEntity s)
    {
        if (!s.MoveActive)
            return;
        StopTimedMove(s);
        BroadcastNpcMove(s, s.X, s.Y, s.Z);
    }

    /// <summary>
    /// Mobius <c>Summon.doAttack</c> / <c>useMagic</c> gates for an owner's order: no self, no owner, a living creature
    /// in sight; a monster always, a peaceful NPC never; a player (or another player's summon) only when the owner could
    /// attack it (Ctrl for a white player, no peace zone, no protected level).
    /// </summary>
    bool SummonTargetAllowed(ZoneSession session, ZoneEntity owner, ZoneEntity s, ZoneEntity target, bool forced)
    {
        if (!ValidSummonTarget(owner, s, target))
            return false;
        var victim = CreditOf(target);
        if (ReferenceEquals(victim, owner))
            return false;
        if (victim.Kind == ZoneEntityKind.Npc)
        {
            if (target.SiegeNpc?.Role == SiegeNpcRole.Door)
                return s.Summon != null && IsSiegeServitor(s.Summon) && SummonSiegeStructureAttackAllowed(owner, target);
            return ZoneCombat.TakesNpcCombatDamage(target.NpcType, target.Attackable) || target.SiegeNpc != null;
        }
        if (!forced && NeedsForce(owner, victim))
            return false;
        if (HostilePlayableRefused(session, owner, victim, badSkill: false))
            return false;
        // Mobius Summon.doAttack goes through Creature.doAttack, which judges getActingPlayer().isSiegeFriend(target):
        // a summon cannot hit a siege ally its owner could not hit either.
        if (SiegeFriendRefused(session, owner, victim))
            return false;
        if (PeacePlayableRefused(session, owner, victim, notify: true))
            return false;
        return true;
    }

    // ---------------------------------------------------------------- test hooks

    internal ZoneEntity? SummonOfOnStep(ZoneEntity player)
    {
        using (_affinity.Step())
            return SummonOf(player);
    }

    internal bool TryGetEntity(int objectId, out ZoneEntity? entity)
    {
        using (_affinity.Step())
        {
            bool found = _byId.TryGetValue(objectId, out var e);
            entity = e;
            return found;
        }
    }

    internal void AdvanceSummons()
    {
        using (_affinity.Step())
            TickSummons(NowUnixMs());
    }

    internal ZoneEntity? SpawnServitor(ZoneEntity owner, int skillId, int level)
    {
        using (_affinity.Step())
        {
            var skill = _summonSkills.Find(skillId) ?? throw new ArgumentException($"no summon skill {skillId}");
            return SpawnServitor(owner, skill, skill.At(level)!, level, NowUnixMs());
        }
    }
}
