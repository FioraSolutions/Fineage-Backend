using Fineage.Game.Economy;
using Fineage.Accounts;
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
/// Pets after Mobius CT 0 (<c>SummonItems</c>, <c>SummonPet</c>, <c>Pet</c>, <c>PetStat</c>, <c>PetInventory</c>): a
/// collar (control item) summons its pet after a 5 s cast; the pet keeps level, exp, HP / MP, meal meter and its own
/// bag under the collar's object id (<c>pets</c> table). It eats every 10 s (more in battle) and eats food from its
/// bag when hungry; at 0 it stops obeying and may run away. Kill exp is split with the owner by the level row's
/// <c>get_exp_type</c>; the collar's enchant shows the pet level. A dead pet loses exp and must be resurrected within
/// 20 minutes, or it is gone with its collar (its items go to the owner).
/// </summary>
public sealed partial class ZoneWorld
{
    public const int SysMsgCannotMoveSitting = 31;
    public const int SysMsgCannotSummonInCombat = 578;
    public const int SysMsgCannotSummonTrade = 577;
    public const int SysMsgPetCannotCarry = 544;
    public const int SysMsgPetBagFull = 545;
    public const int SysMsgPetTooHeavy = 546;
    public const int SysMsgDeadPetCannotReturn = 589;
    public const int SysMsgPetInBattle = 579;
    public const int SysMsgHungryPetNoReturn = 594;
    public const int SysMsgPetLeftStarving = 593;
    /// <summary>aCis <c>SystemMessageId.YOUR_PET_IS_VERY_HUNGRY</c> (595): warning at 0 feed before loss roll.</summary>
    public const int SysMsgPetVeryHungry = 595;
    public const int SysMsgPetAteStillHungry = 596;
    /// <summary>aCis <c>SystemMessageId.YOUR_PET_IS_VERY_HUNGRY_PLEASE_BE_CAREFUL</c> (597): fed &lt; 10 % of max.</summary>
    public const int SysMsgPetVeryHungryCareful = 597;
    public const int SysMsgPetCannotUseItem = 972;
    public const int SysMsgPetGainedExp = 1014;
    public const int SysMsgPetPickedUp = 1020;
    public const int SysMsgPetPickedUpCount = 1021;
    public const int SysMsgPetPickedUpAdena = 1023;
    public const int SysMsgPetKilled = 1519;
    public const int SysMsgPetAteFood = 1527;
    public const int SysMsgPetUnresponsive = 1864;
    public const int SysMsgItemDisappeared = 301;
    /// <summary>Mobius <c>THIS_IS_ALREADY_IN_USE_BY_ANOTHER_PET</c>.</summary>
    public const int SysMsgPetNameInUse = 584;
    /// <summary>Mobius <c>AN_INVALID_CHARACTER_IS_INCLUDED_IN_THE_PET_S_NAME</c>.</summary>
    public const int SysMsgPetNameInvalid = 591;
    /// <summary>Mobius <c>YOU_CANNOT_SET_THE_NAME_OF_THE_PET</c> (already named).</summary>
    public const int SysMsgPetNameAlreadySet = 695;
    /// <summary>Mobius <c>YOU_DO_NOT_HAVE_A_PET</c> (servitor out, or no pet).</summary>
    public const int SysMsgDoNotHaveAPet = 2312;
    public const int PetNameMinLength = 3;
    public const int PetNameMaxLength = 16;
    const string PetNameLengthText = "Your pet's name can be up to 16 characters in length.";
    const string PetNameInUseText = "This name is already in use by another pet.";
    const string PetNameInvalidText = "An invalid character is included in the pet's name.";
    const string PetNameAlreadySetText = "You cannot set the name of the pet.";
    const string DoNotHaveAPetText = "You do not have a pet.";

    /// <summary>Mobius <c>Pet.startFeed</c>: <c>scheduleAtFixedRate(FeedTask, 10000, 10000)</c>.</summary>
    public const int PetFeedTickMs = 10_000;
    /// <summary>Mobius <c>DecayTaskManager</c> for a pet: 20 minutes to resurrect it (SysMsg 1519).</summary>
    public const int PetCorpseMs = 20 * 60 * 1000;
    /// <summary>Mobius <c>INVENTORY_MAXIMUM_PET</c>.</summary>
    public const int PetInventorySlots = 12;
    /// <summary>aCis petdata <c>unsummonLimit</c> 0.4 / <c>RequestActionUse</c>: meal under 40 % cannot return.</summary>
    public const int PetReturnMinFedPercent = 40;
    /// <summary>aCis <c>L2PetInstance.FeedTask</c>: <c>Rnd.get(100) &lt; 30</c> when <c>getCurrentFed() == 0</c>.</summary>
    public const int PetStarvationLeaveChanceAtZero = 30;
    /// <summary>aCis <c>L2PetInstance.FeedTask</c>: <c>Rnd.get(100) &lt; 3</c> when fed &lt; 10 % of max.</summary>
    public const int PetStarvationLeaveChanceBelowTenPercent = 3;
    /// <summary>aCis <c>L2PetInstance.FeedTask</c>: loss warning threshold <c>0.10 * getPetMaxFeed()</c>.</summary>
    public const double PetStarvationLowFedFraction = 0.10;
    /// <summary>Mobius <c>SummonPet</c>: <c>spawnMe(owner + 50, owner + 100)</c>.</summary>
    const int PetSpawnDx = 50, PetSpawnDy = 100;
    /// <summary>Collar summon skill (Mobius 2046 "Summon Pet", static, hitTime 5000).</summary>
    public const int PetSummonSkillId = 2046;
    /// <summary>Blessed Scroll of Resurrection for Pets and its skill (Mobius 2179, hitTime 15000, power 100).</summary>
    public const int PetResurrectScrollId = 6387;
    public const int PetResurrectSkillId = 2179;

    readonly PetCatalog _pets = PetCatalog.LoadDefault();
    /// <summary>Pets kept here when the world runs without an account store (tests, dev).</summary>
    readonly Dictionary<int, StoredPet> _petMemory = [];
    readonly Random _petRandom;

    internal PetCatalog Pets => _pets;

    static PetState? PetOf(ZoneEntity summon) => summon.Summon?.Pet;

    ZoneEntity? PetEntityOf(ZoneEntity player) => SummonOf(player) is { Summon.Pet: not null } s ? s : null;

    /// <summary>Object id of the collar of the pet the player has out, 0 when none (quests 421).</summary>
    internal int PetControlObjectIdOf(ZoneEntity player) => PetEntityOf(player)?.Summon?.Pet?.ControlObjectId ?? 0;

    // ---------------------------------------------------------------- collar use

    /// <summary>Mobius <c>SummonItems.onItemUse</c> refusals, then the 5 s static cast; the pet appears at hit time.</summary>
    string? TryUseCollar(ZoneSession session, ZoneEntity player, ItemInstance collar, PetTemplate template)
    {
        long now = NowUnixMs();
        if (player.Dead || now < player.CastingUntilMs || player.PendingHit != null)
            return null;
        if (player.Sitting)
        {
            SelfLine(session, SysMsgCannotMoveSitting, "You cannot move while sitting.");
            return null;
        }
        if (SummonOf(player) != null)
        {
            SelfLine(session, SysMsgAlreadyHavePet, "You already have a pet.");
            return null;
        }
        if (player.CombatUntilUnixMs > now)
        {
            SelfLine(session, SysMsgCannotSummonInCombat, "You cannot summon during combat.");
            return null;
        }
        if (_tradeByPlayer.ContainsKey(player.ObjectId) || player.PrivateStoreType != 0)
        {
            SelfLine(session, SysMsgCannotSummonTrade, "You cannot summon during a trade or while using the private shops.");
            return null;
        }
        if (_summonTemplates?.ById.ContainsKey(template.NpcId) == false)
            return null;

        // The summon item's own cast time (summon-items data, Mobius SummonItems) is the hit; the whole cast adds skill 2046's
        // data coolTime through the shared formula, so the packet and CastingUntilMs never fall back to "cast = hit".
        var summonTimes = ZoneCombat.UnscaledSkillCast(template.SummonCastMs, _game.Skills.Require(PetSummonSkillId).CoolTimeMsAt(1));
        int hitMs = summonTimes.HitMs;
        var cast = new MagicSkillUseMsg
        {
            CasterObjectId = player.ObjectId,
            CasterPos = player.ToWorldPoint(),
            TargetObjectId = player.ObjectId,
            TargetPos = player.ToWorldPoint(),
            SkillId = PetSummonSkillId,
            SkillLevel = 1,
            HitTimeMs = hitMs,
            CastTimeMs = summonTimes.CastMs,
            ReuseDelayMs = 0
        };
        StopForCast(player, player, now);
        FanoutSkill(player, player, cast, targetStatus: null, CasterMpStatus(player));
        player.CastingUntilMs = now + summonTimes.CastMs;
        var skill = new SkillDefinition(PetSummonSkillId, "Summon Pet", passive: false, operateType: "A1", targetType: "SELF",
            castRange: 0, reuseDelayMs: 0, abnormalTimeSeconds: 0, isDebuff: false,
            levels: [new SkillLevelData(1, mpConsume: 0, power: 0)])
        {
            MagicType = 2
        };
        int controlObjectId = collar.ObjectId;
        ScheduleEffect(player, player, skill, 1, now, hitMs, (_, at) =>
        {
            if (player.Dead || SummonOf(player) != null)
            {
                if (SummonOf(player) != null)
                    SelfLine(session, SysMsgAlreadyHavePet, "You already have a pet.");
                return;
            }
            // Mobius SummonPet: the collar must still be the player's.
            if (player.Inventory?.Find(controlObjectId) is not { } item || item.ItemId != template.ItemId)
                return;
            SpawnPet(player, item, template, at);
        });
        return null;
    }

    // ---------------------------------------------------------------- spawn

    ZoneEntity? SpawnPet(ZoneEntity owner, ItemInstance collar, PetTemplate template, long now)
    {
        _summonTemplates ??= NpcCatalog.LoadDefault();
        var npc = _summonTemplates.Get(template.NpcId);

        var stored = LoadPet(collar.ObjectId);
        if (stored != null && stored.NpcId != template.NpcId)
        {
            if (stored.OwnerCharacterId != owner.ObjectId)
                stored = null;
            else
            {
                // Q421 flute → strider bugle: same control object id, new item/npc — keep exp, meal and bag.
                stored = stored with { NpcId = template.NpcId };
                if (_persist.Enabled)
                    _persist.SavePet(stored);
                else
                    _petMemory[stored.ControlObjectId] = stored;
            }
        }
        // #984: a saved pet item without a template refuses the summon with the names; skipping it would let the
        // next pet save delete the row.
        Fineage.Zone.Persistence.StoredStateAudit.RequireLoadable(stored, _game.Items);
        // Mobius Pet.spawnPet: a new pet starts at the template level (the collar's level when it already has one,
        // e.g. a strider bugle handed out by quest 421); Sin Eater follows the owner.
        int level = stored?.Level ?? Math.Max(template.MinLevel, Math.Max(npc.Level, collar.EnchantLevel));
        if (template.SyncLevel)
            level = owner.Level;
        level = Math.Clamp(level, template.MinLevel, template.MaxLevel);
        var bag = new PlayerInventory(_game.Items, _itemIds);
        var pet = new PetState
        {
            Template = template,
            ControlObjectId = collar.ObjectId,
            ControlItemId = collar.ItemId,
            Exp = stored?.Exp ?? template.ExpForLevel(level),
            Fed = stored?.Fed ?? template.At(level).MaxMeal,
            Inventory = bag,
            Name = stored?.Name ?? "",
            NextFeedMs = now + PetFeedTickMs
        };
        if (stored?.Items is { Count: > 0 } savedBag)
            RestorePetBag(pet, template.NpcId, savedBag);

        int objectId = AllocateQuestNpcObjectId();
        int x = owner.X + PetSpawnDx, y = owner.Y + PetSpawnDy, z = owner.Z;
        if (_geo.HasGeo(x, y))
            z = _geo.GetHeight(x, y, z);
        // Mobius Pet.spawnPet: the pet is its datapack template, renamed to the owner's pet name and levelled to the
        // collar; the builder supplies the same stats the template row does, then ApplyPetLevel rescales them.
        var def = SpawnCatalog.FromTemplate(objectId, npc, x, y, z, owner.Heading,
            name: pet.Name.Length > 0 ? pet.Name : npc.Name, attackable: false);
        def = def with { Aggressive = false, AggroRange = 0 };
        var entity = BuildNpcPawn(def);
        entity.InstanceId = owner.InstanceId;
        entity.Title = owner.Name;
        entity.Running = true;
        entity.HomeSet = false;
        entity.Summon = new SummonState
        {
            OwnerObjectId = owner.ObjectId,
            Kind = SummonKindNet.Pet,
            NextLifeTickMs = long.MaxValue,
            Pet = pet
        };
        ApplyPetLevel(entity, pet, npc, level, refillVitals: stored == null);
        if (stored != null)
        {
            entity.CurHp = Math.Min(entity.MaxHp, stored.CurHp);
            entity.CurMp = Math.Min(entity.MaxMp, stored.CurMp);
        }
        RegisterNpcPawn(entity);
        _summonIds.Add(objectId);
        owner.SummonObjectId = objectId;
        FanoutNewNpc(entity);

        // Mobius: a pet stored dead comes back dead with a fresh decay timer.
        if (stored != null && entity.CurHp <= 0)
        {
            entity.CurHp = 0;
            entity.Dead = true;
            entity.Summon.DecayAtMs = now + PetCorpseMs;
            if (owner.Session is { } deadSession)
                SelfLine(deadSession, SysMsgPetKilled, PetKilledText);
        }
        else if (entity.CurHp < entity.MaxHp || entity.CurMp < entity.MaxMp)
        {
            SyncNeedRegen(entity);
        }

        SetCollarLevel(owner, pet, entity.Level);
        if (stored == null && owner.Session is { } spawnSession)
            QueuePetUpsert(spawnSession, owner, BuildStoredPetRow(owner, entity, pet));
        RefreshPetHungryGait(owner, entity, pet);
        SendPetInventory(owner, entity);
        SendPlayerActionState(owner);
        ZoneLog.Info($"pet spawn owner={owner.ObjectId} collar={collar.ObjectId} npc={npc.NpcId} lv{entity.Level} object={objectId} new={stored == null}");
        return entity;
    }

    const string PetKilledText =
        "Your pet has been killed! Make sure you resurrect your pet within 20 minutes or your pet and all of it's items will disappear forever!";

    static double LevelMod(int level) => (level + 89) / 100d;

    /// <summary>
    /// Pet stats at <paramref name="level"/>: the npc template is the pet at its template level; other levels scale it
    /// by the Mobius <c>org_*</c> level row (× level modifier for P.Atk / P.Def / M.Def, × its square for M.Atk, the
    /// same curve Mobius applies on top of the row).
    /// </summary>
    void ApplyPetLevel(ZoneEntity s, PetState pet, NpcTemplate npc, int level, bool refillVitals = false)
    {
        int hp = s.CurHp, mp = s.CurMp;
        bool dead = s.Dead || hp <= 0;
        var at = pet.Template.At(level);
        var baseRow = pet.Template.At(npc.Level);
        double m = LevelMod(level), m0 = LevelMod(npc.Level);
        static double Scale(double template, double now, double then, double mod) =>
            then > 0 && now > 0 ? template * now / then * mod : template;
        s.Level = level;
        s.MaxHp = Math.Max(1, (int)Math.Round(Scale(npc.Hp, at.Hp, baseRow.Hp, 1)));
        s.MaxMp = Math.Max(1, (int)Math.Round(Scale(npc.Mp, at.Mp, baseRow.Mp, 1)));
        s.PAtk = Scale(npc.PAtk, at.PAtk, baseRow.PAtk, m / m0);
        s.PDef = Scale(npc.PDef, at.PDef, baseRow.PDef, m / m0);
        s.MDef = Scale(npc.MDef, at.MDef, baseRow.MDef, m / m0);
        s.MAtk = Scale(npc.MAtk, at.MAtk, baseRow.MAtk, m * m / (m0 * m0));
        s.HpRegen = Scale(npc.HpRegen, at.HpRegen, baseRow.HpRegen, 1);
        s.MpRegen = Scale(npc.MpRegen, at.MpRegen, baseRow.MpRegen, 1);
        s.Summon!.Skills = PetSkillsAt(pet.Template, level);
        ApplyEquippedPetGear(s, pet, npc);
        if (refillVitals)
        {
            s.CurHp = s.MaxHp;
            s.CurMp = s.MaxMp;
        }
        else if (!dead)
        {
            s.CurHp = Math.Min(hp, s.MaxHp);
            s.CurMp = Math.Min(mp, s.MaxMp);
        }
        RefreshRunSpeed(s);
    }

    /// <summary>Mobius <c>Pet.getSkillLevel</c>: level / 10, past 70 seven plus one per 5 levels; attack skills only.</summary>
    IReadOnlyList<(int SkillId, int Level)> PetSkillsAt(PetTemplate template, int level)
    {
        var list = new List<(int, int)>();
        foreach (var row in template.Skills)
        {
            if (row.MinLevel > level || !_skillCombat.TryGet(row.SkillId, out var combat) || combat == null)
                continue;
            int skillLevel = row.SkillLevel > 0 ? row.SkillLevel : level > 70 ? 7 + (level - 70) / 5 : level / 10;
            list.Add((row.SkillId, Math.Clamp(skillLevel, 1, Math.Max(1, combat.Levels))));
        }
        return list;
    }

    /// <summary>Mobius <c>SummonPet</c> / level-up: <c>controlItem.setEnchantLevel(pet.getLevel())</c>.</summary>
    void SetCollarLevel(ZoneEntity owner, PetState pet, int level)
    {
        if (owner.Inventory?.Find(pet.ControlObjectId) is not { } collar || collar.EnchantLevel == level)
            return;
        try
        {
            owner.Inventory.SetEnchantLevel(collar, Math.Clamp(level, 0, 127));
        }
        catch (ArgumentOutOfRangeException)
        {
            return;
        }
        if (owner.Session is { } session)
        {
            SaveInventory(session, owner.Inventory);
        }
    }

    // ---------------------------------------------------------------- packets

    void FillPetInfo(SummonInfoNetMsg info, ZoneEntity s, PetState pet)
    {
        info.Mountable = pet.Template.Mountable;
        info.Exp = pet.Exp;
        info.ExpLevelStart = pet.Template.ExpForLevel(s.Level);
        info.ExpLevelEnd = pet.Template.ExpForLevel(s.Level + 1);
        info.Feed = pet.Fed;
        info.MaxFeed = pet.Template.At(s.Level).MaxMeal;
        info.Load = (int)Math.Min(int.MaxValue, pet.Inventory.TotalWeight);
        info.MaxLoad = pet.Template.Load;
    }

    void SendPetInventory(ZoneEntity owner, ZoneEntity summon)
    {
        if (NetBridge == null || owner.Session == null || PetOf(summon) is not { } pet)
            return;
        NetBridge.FanoutPetInventory([owner.ObjectId], new PetInventoryNetMsg
        {
            PetObjectId = summon.ObjectId,
            Items = pet.Inventory.Items.Select(static i => new PetItemNet
            {
                ObjectId = i.ObjectId,
                ItemId = i.ItemId,
                Count = i.Count,
                EnchantLevel = i.EnchantLevel,
                Equipped = i.IsEquipped
            }).ToArray()
        });
    }

    // ---------------------------------------------------------------- feeding

    bool PetHungry(ZoneEntity s, PetState pet) =>
        pet.Fed < pet.Template.HungryLimit / 100d * pet.Template.At(s.Level).MaxMeal;

    /// <summary>aCis <c>L2PetInstance.FeedTask.run</c>: consume feed, auto-eat below 55 %, warnings then permanent loss.</summary>
    bool TickPetFeed(ZoneEntity owner, ZoneEntity s, PetState pet, long now)
    {
        var session = owner.Session!;
        var row = pet.Template.At(s.Level);
        int maxFeed = row.MaxMeal;
        int use = owner.CombatUntilUnixMs > now ? row.MealBattle : row.MealNormal;
        pet.Fed = pet.Fed > use ? pet.Fed - use : 0;

        if (pet.Template.Food.Count == 0)
        {
            if (pet.Fed <= 0)
            {
                SelfLine(session, SysMsgPetLeftStarving, "Starving, grumpy and fed up, your pet has left.");
                PetStarvationLost(owner, s, pet);
                return false;
            }

            if (PetHungry(s, pet))
                SelfLine(session, SysMsgPetVeryHungry, "Your pet is very hungry.");
            RefreshPetHungryGait(owner, s, pet);
            return true;
        }

        ItemInstance? food = null;
        foreach (var f in pet.Template.Food)
        {
            food = pet.Inventory.FindByItemId(f.ItemId);
            if (food != null)
                break;
        }

        if (food != null && PetHungry(s, pet))
        {
            string name = ItemName(session.Language, food.ItemId);
            SelfLine(session, SysMsgPetAteFood, $"Your pet was hungry so it ate {name}.", name);
            if (PetEat(owner, s, pet, food))
            {
                SavePetVitals(owner, s);
                CommitPetBag(session, owner, s);
            }
        }
        else if (pet.Fed <= 0)
        {
            SelfLine(session, SysMsgPetVeryHungry, "Your pet is very hungry.");
            if (_petRandom.Next(100) < PetStarvationLeaveChanceAtZero)
            {
                SelfLine(session, SysMsgPetLeftStarving, "Starving, grumpy and fed up, your pet has left.");
                PetStarvationLost(owner, s, pet);
                return false;
            }
        }
        else if (pet.Fed < PetStarvationLowFedFraction * maxFeed)
        {
            SelfLine(session, SysMsgPetVeryHungryCareful, "Your pet is very hungry. Please be careful.");
            if (_petRandom.Next(100) < PetStarvationLeaveChanceBelowTenPercent)
            {
                SelfLine(session, SysMsgPetLeftStarving, "Starving, grumpy and fed up, your pet has left.");
                PetStarvationLost(owner, s, pet);
                return false;
            }
        }

        RefreshPetHungryGait(owner, s, pet);
        return true;
    }

    /// <summary>aCis <c>L2PetInstance.FeedTask</c>: hungry pets walk instead of run; well-fed pets run again.</summary>
    void RefreshPetHungryGait(ZoneEntity owner, ZoneEntity s, PetState pet)
    {
        bool shouldRun = !PetHungry(s, pet);
        if (s.Running != shouldRun)
        {
            s.Running = shouldRun;
            if (NetWatchersOf(s) is { Count: > 0 })
                FanoutNetMoveType(s);
        }

        SendSummonInfo(s);
    }

    string ItemName(string? locale, int itemId)
    {
        string english = _game.Items.Require(itemId).Name;
        return _pages.Name(locale, "item", itemId, english);
    }

    /// <summary>Mobius <c>PetFood.useFood</c> for a pet: one piece from its bag, + the food skill's feed, cap at max.</summary>
    bool PetEat(ZoneEntity owner, ZoneEntity s, PetState pet, ItemInstance food)
    {
        if (pet.Template.FoodFor(food.ItemId) is not { } kind)
        {
            if (owner.Session is { } refusal)
                SelfLine(refusal, SysMsgPetCannotUseItem, "This pet cannot use this item.");
            return false;
        }
        RecordPetBagChange(owner, pet, LedgerTxKind.PetFeed, food.ItemId, () => pet.Inventory.TakeOne(food));
        pet.Fed = Math.Min(pet.Template.At(s.Level).MaxMeal, pet.Fed + kind.Feed);
        var cast = new MagicSkillUseMsg { CasterObjectId = s.ObjectId, CasterPos = s.ToWorldPoint(), TargetObjectId = s.ObjectId, TargetPos = s.ToWorldPoint(), SkillId = 2048, SkillLevel = 1, HitTimeMs = 0, CastTimeMs = 0 };
        if (NetBridge != null && KnownWatchers(s.ObjectId) is { Count: > 0 } watchers)
            NetBridge.FanoutMagicSkillUse(watchers, cast);
        TryBabyPetBuffAfterFeed(owner, s, pet);
        if (PetHungry(s, pet) && owner.Session is { } session)
            SelfLine(session, SysMsgPetAteStillHungry, "Your pet ate a little, but is still hungry.");
        SendPetInventory(owner, s);
        SendSummonInfo(s);
        return true;
    }

    static bool IsBabyPet(PetTemplate template) => template.Food.Any(f => f.ItemId == 7582);

    /// <summary>Mobius <c>BabyPet</c>: when well fed after eating baby spice, casts a heal skill on the owner.</summary>
    void TryBabyPetBuffAfterFeed(ZoneEntity owner, ZoneEntity s, PetState pet)
    {
        if (!IsBabyPet(pet.Template) || PetHungry(s, pet))
            return;
        var skills = pet.Template.Skills
            .Where(row => row.MinLevel <= s.Level
                && _skillEffects.TryGet(row.SkillId, out var fx) && fx.Any(e => e.Name == "Heal"))
            .Select(row =>
            {
                int skillLevel = row.SkillLevel > 0 ? row.SkillLevel
                    : s.Level > 70 ? 7 + (s.Level - 70) / 5 : Math.Max(1, s.Level / 10);
                return (row.SkillId, skillLevel);
            })
            .ToArray();
        if (skills.Length == 0)
            return;
        var (skillId, skillLevel) = skills[_petRandom.Next(skills.Length)];
        if (!_skillEffects.TryGet(skillId, out var effects))
            return;
        var heal = effects.FirstOrDefault(e => e.Name == "Heal");
        if (string.IsNullOrEmpty(heal.Name))
            return;
        int amount = (int)Math.Round(heal.PowerAt(skillLevel));
        if (amount <= 0 || owner.CurHp >= owner.MaxHp)
            return;
        owner.CurHp = Math.Min(owner.MaxHp, owner.CurHp + amount);
        FanoutVitals(owner, PlayerVitalsStatus(owner));
        SyncNeedRegen(owner);
        // Mobius BabyPet.castSkill -> useMagic: a real cast, so the packet carries the template's hit + cool of this rank.
        var healTemplate = _game.Skills.Require(skillId);
        var healTimes = ZoneCombat.UnscaledSkillCast(healTemplate.HitTimeMsAt(skillLevel), healTemplate.CoolTimeMsAt(skillLevel));
        var buff = new MagicSkillUseMsg
        {
            CasterObjectId = s.ObjectId,
            CasterPos = s.ToWorldPoint(),
            TargetObjectId = owner.ObjectId,
            TargetPos = owner.ToWorldPoint(),
            SkillId = skillId,
            SkillLevel = skillLevel,
            HitTimeMs = healTimes.HitMs,
            CastTimeMs = healTimes.CastMs
        };
        if (NetBridge != null && KnownWatchers(s.ObjectId) is { Count: > 0 } watchers)
            NetBridge.FanoutMagicSkillUse(watchers, buff);
    }

    // ---------------------------------------------------------------- exp

    /// <summary>
    /// aCis <c>PlayerStat.addExpAndSp</c> pet share (pinned <c>PlayerStat.java</c>): subtract the pet portion so owner +
    /// pet total is exact. <c>OwnerExpTaken</c> on each level row is the pinned <c>expType</c> (owner %).
    /// </summary>
    (double Exp, double Sp) SharePetExp(ZoneEntity player, double exp, double sp, ZoneEntity? killedNpc)
    {
        if (exp <= 0 && sp <= 0)
            return (exp, sp);
        if (PetEntityOf(player) is not { } s || PetOf(s) is not { } pet || s.Dead || s.CurHp <= 0 ||
            !ZoneCombat.Within(player.X, player.Y, s.X, s.Y, QuestPartyRange) || s.InstanceId != player.InstanceId)
            return (exp, sp);

        long ownerDamage = killedNpc?.DamageBy.GetValueOrDefault(player.ObjectId) ?? 0;
        long petDamage = killedNpc?.DamageBy.GetValueOrDefault(s.ObjectId) ?? 0;
        var (petExp, petSp) = AcisPetExpSplitRules.Split(
            pet.Template.At(s.Level).OwnerExpTaken, exp, sp, ownerDamage, petDamage);
        if (petExp != 0)
            AddPetExp(player, s, pet, petExp);
        return (exp - petExp, sp - petSp);
    }

    void AddPetExp(ZoneEntity owner, ZoneEntity s, PetState pet, long gained)
    {
        if (gained == 0)
            return;
        int max = pet.Template.MaxLevel;
        long cap = pet.Template.ExpForLevel(max + 1) - 1;
        pet.Exp = Math.Clamp(pet.Exp + gained, 0, Math.Max(0, cap));
        if (gained > 0 && owner.Session is { } session)
            SelfLine(session, SysMsgPetGainedExp, $"Your pet gained {gained} experience points.", gained.ToString(System.Globalization.CultureInfo.InvariantCulture));

        int level = s.Level;
        while (level < max && pet.Exp >= pet.Template.ExpForLevel(level + 1))
            level++;
        while (level > pet.Template.MinLevel && pet.Exp < pet.Template.ExpForLevel(level))
            level--;
        if (level != s.Level)
        {
            bool up = level > s.Level;
            double hp = s.CurHp, mp = s.CurMp;
            _summonTemplates ??= NpcCatalog.LoadDefault();
            ApplyPetLevel(s, pet, _summonTemplates.Get(s.NpcId), level, refillVitals: up);
            if (!up)
            {
                s.CurHp = (int)Math.Min(s.MaxHp, hp);
                s.CurMp = (int)Math.Min(s.MaxMp, mp);
            }
            if (up && NetBridge != null && KnownWatchers(s.ObjectId) is { Count: > 0 } watchers)
                NetBridge.FanoutSocialAction(watchers, s.ObjectId, RequireWireGeneration(s), SocialActionId.LevelUp);
            FanoutVitals(s, StatusFor(s));
            SetCollarLevel(owner, pet, level);
            SavePetVitals(owner, s);
            BroadcastPetPeerRefresh(s, owner.ObjectId);
        }
        SendSummonInfo(s);
    }

    // ---------------------------------------------------------------- death / resurrection / decay

    /// <summary>Mobius <c>Pet.deathPenalty</c>: (−0.07 × level + 6.5) % of the level's exp span, outside PvP zones.</summary>
    void PetDeathPenalty(ZoneEntity owner, ZoneEntity s, PetState pet)
    {
        pet.ExpBeforeDeath = pet.Exp;
        if (InArenaOnly(s))
            return;
        int level = s.Level;
        double percent = -0.07 * level + 6.5;
        long span = pet.Template.ExpForLevel(level + 1) - pet.Template.ExpForLevel(level);
        long lost = (long)Math.Round(span * percent / 100d);
        if (lost > 0)
        {
            pet.Exp = Math.Max(pet.Template.ExpForLevel(pet.Template.MinLevel), pet.Exp - lost);
            int newLevel = level;
            while (newLevel > pet.Template.MinLevel && pet.Exp < pet.Template.ExpForLevel(newLevel))
                newLevel--;
            if (newLevel != level)
            {
                _summonTemplates ??= NpcCatalog.LoadDefault();
                ApplyPetLevel(s, pet, _summonTemplates.Get(s.NpcId), newLevel, refillVitals: false);
                s.CurHp = 0;
                s.CurMp = 0;
                SetCollarLevel(owner, pet, newLevel);
            }
        }
    }

    void PetDied(ZoneEntity owner, ZoneEntity s, PetState pet, long now)
    {
        PetDeathPenalty(owner, s, pet);
        s.Summon!.DecayAtMs = now + PetCorpseMs;
        pet.PickupTargetId = 0;
        if (owner.Session is { } session)
            SelfLine(session, SysMsgPetKilled, PetKilledText);
        SavePetVitals(owner, s);
    }

    /// <summary>Mobius <c>Pet.doRevive(power)</c>: back to life, <paramref name="power"/> % of the lost exp restored.</summary>
    void RevivePet(ZoneEntity s, double power)
    {
        if (PetOf(s) is not { } pet || !s.Dead || OwnerOf(s) is not { } owner)
            return;
        if (pet.ExpBeforeDeath > pet.Exp && power > 0)
            AddPetExp(owner, s, pet, (long)Math.Round((pet.ExpBeforeDeath - pet.Exp) * Math.Min(100, power) / 100d));
        pet.ExpBeforeDeath = 0;
        s.Dead = false;
        s.Summon!.DecayAtMs = 0;
        // Mobius Creature.doRevive: 70 % HP / MP unless the restore was 100 %.
        s.CurHp = Math.Max(1, (int)(s.MaxHp * 0.7));
        s.CurMp = (int)(s.MaxMp * 0.7);
        pet.NextFeedMs = NowUnixMs() + PetFeedTickMs;
        FanoutRevive(s);
        FanoutVitals(s, StatusFor(s));
        SyncNeedRegen(s);
        SavePetVitals(owner, s);
        SendSummonInfo(s);
    }

    /// <summary>
    /// aCis <c>L2PetInstance.deleteMe</c>: pet inventory teardown, <c>destroyControlItem</c>, pets row removed. Uses
    /// <see cref="TryReturnPetBagOnDecay"/> so bag and collar share one <see cref="LedgerTxKind.PetBagReturn"/>.
    /// </summary>
    void PetStarvationLost(ZoneEntity owner, ZoneEntity s, PetState pet) => PetDecayed(owner, s, pet);

    /// <summary>Corpse decay after the 20-minute window — same permanent-loss path as starvation.</summary>
    void PetDecayed(ZoneEntity owner, ZoneEntity s, PetState pet)
    {
        var session = owner.Session;
        var inventory = owner.Inventory;
        if (inventory != null && session != null)
        {
            if (!TryReturnPetBagOnDecay(owner, session, pet))
            {
                ZoneLog.Warn(
                    $"pet decay bag return refused owner={owner.ObjectId} control={pet.ControlObjectId}");
                return;
            }

            QueuePetBagDelete(session, owner, pet.ControlObjectId, touchOwnerInventory: true, inventory: inventory);
        }
        else if (TryAccountForOfflineEconomy(owner.ObjectId, owner.Session, out _))
            QueuePetBagDelete(owner.Session, owner, pet.ControlObjectId);
        else
            ZoneLog.Warn(
                $"pet decay economy skipped: no account for owner={owner.ObjectId} control={pet.ControlObjectId}");

        ClearPetMemoryCache(pet.ControlObjectId);
        RemoveSummon(s, 3);
    }

    // ---------------------------------------------------------------- unsummon

    /// <summary>Mobius <c>Pet.unSummon</c>: stop feeding, store the pet, leave the world.</summary>
    void UnsummonPet(ZoneEntity owner, ZoneEntity s, int reason)
    {
        StorePet(owner, s, commitBag: true);
        RemoveSummon(s, reason);
    }

    // ---------------------------------------------------------------- bag

    /// <summary>
    /// Moves <paramref name="count"/> of <paramref name="item"/> between bags keeping the object id when the whole
    /// stack / piece moves (Mobius <c>transferItem</c>); a stack merges into the target's stack.
    /// </summary>
    static ItemInstance MovePetItem(PlayerInventory from, PlayerInventory to, ItemInstance item, int count,
        List<InventoryUpdateEntryMsg>? fromChanges, List<InventoryUpdateEntryMsg>? toChanges = null)
    {
        bool whole = count >= item.Count;
        if (item.IsEquipped)
            from.Unequip(item);
        if (whole)
        {
            from.Remove(item);
            fromChanges?.Add(InventoryMessages.Update(InventoryChange.Remove, item).Changes[0]);
        }
        else
        {
            from.TryReduce(item, count, out _);
            fromChanges?.Add(InventoryMessages.Update(InventoryChange.Modify, item).Changes[0]);
        }

        ItemInstance landed;
        bool merged = item.Template.Stackable && to.FindByItemId(item.ItemId) != null;
        if (merged || !whole)
            landed = to.Add(item.ItemId, count, item.Template.Stackable ? 0 : item.EnchantLevel);
        else
            landed = to.AddRestored(item.ObjectId, item.ItemId, count, item.EnchantLevel);
        (toChanges ?? fromChanges)?.Add(InventoryMessages.Update(merged ? InventoryChange.Modify : InventoryChange.Add, landed).Changes[0]);
        return landed;
    }

    long WeightOf(int itemId, int count) =>
        (long)_game.Items.Require(itemId).Weight * count;

    bool PetBagFits(PetState pet, ItemInstance item, int count, ZoneSession session)
    {
        bool merges = item.Template.Stackable && pet.Inventory.FindByItemId(item.ItemId) != null;
        if (!merges && pet.Inventory.Items.Count >= PetInventorySlots)
        {
            SelfLine(session, SysMsgPetBagFull, "Your pet cannot carry any more items. Remove some, then try again.");
            return false;
        }
        if (pet.Inventory.TotalWeight + WeightOf(item.ItemId, count) > pet.Template.Load)
        {
            SelfLine(session, SysMsgPetTooHeavy, "Unable to place item, your pet is too encumbered.");
            return false;
        }
        return true;
    }

    /// <summary>Mobius <c>RequestGiveItemToPet</c>.</summary>
    void GiveItemToPet(ZoneSession session, ZoneEntity owner, ZoneEntity s, PetState pet, int objectId, int count)
    {
        if (count <= 0 || owner.Inventory?.Find(objectId) is not { } item || count > item.Count)
            return;
        if (owner.PrivateStoreType != 0 || _tradeByPlayer.ContainsKey(owner.ObjectId))
            return;
        if (item.IsEquipped || _pets.IsCollar(item.ItemId) || !item.Template.CanDropTradeStore)
        {
            SelfLine(session, SysMsgPetCannotCarry, "Your pet cannot carry this item.");
            return;
        }
        if (s.Dead || s.CurHp <= 0)
        {
            SelfLine(session, SysMsgPetCannotCarry, "Your pet cannot carry this item.");
            return;
        }
        if (!PetBagFits(pet, item, count, session))
            return;
        if (!CommitPetOwnerTransfer(owner, pet, owner.Inventory, pet.Inventory, item, count, () =>
            {
                var changes = new List<InventoryUpdateEntryMsg>();
                MovePetItem(owner.Inventory, pet.Inventory, item, count, changes, new List<InventoryUpdateEntryMsg>());
                FanInventory(session, Collapse(changes));
            }))
            return;
        CommitOwnerInventoryAndPetBag(session, owner, s);
        SendPetInventory(owner, s);
        SendSummonInfo(s);
    }

    /// <summary>Mobius <c>RequestGetItemFromPet</c>.</summary>
    void TakeItemFromPet(ZoneSession session, ZoneEntity owner, ZoneEntity s, PetState pet, int objectId, int count)
    {
        if (count <= 0 || owner.Inventory == null || pet.Inventory.Find(objectId) is not { } item || count > item.Count)
            return;
        bool hadGear = item.IsEquipped;
        if (!CommitPetOwnerTransfer(owner, pet, pet.Inventory, owner.Inventory, item, count, () =>
            {
                var changes = new List<InventoryUpdateEntryMsg>();
                MovePetItem(pet.Inventory, owner.Inventory, item, count, null, changes);
                FanInventory(session, Collapse(changes));
            }))
            return;
        if (hadGear)
            ReapplyPetCombatStats(s, pet);
        CommitOwnerInventoryAndPetBag(session, owner, s);
        SendPetInventory(owner, s);
        SendSummonInfo(s);
    }

    /// <summary>Mobius <c>RequestPetUseItem</c>: food, or toggle pet gear when <c>for_npc</c> and equippable.</summary>
    void PetUseItem(ZoneSession session, ZoneEntity owner, ZoneEntity s, PetState pet, int objectId)
    {
        if (pet.Inventory.Find(objectId) is not { } item)
            return;
        if (owner.Dead || s.Dead || s.CurHp <= 0)
        {
            string name = ItemName(session.Language, item.ItemId);
            SelfLine(session, SysMsgUnsuitableTerms, $"{name} cannot be used due to unsuitable terms.", name);
            return;
        }
        if (pet.Template.FoodFor(item.ItemId) is not null)
        {
            if (PetEat(owner, s, pet, item))
            {
                SavePetVitals(owner, s);
                CommitPetBag(session, owner, s);
            }
            return;
        }
        if (TryTogglePetGear(session, s, pet, item, out bool gearChanged))
        {
            if (gearChanged)
                CommitPetBag(session, owner, s);
            SendPetInventory(owner, s);
            SendSummonInfo(s);
            return;
        }
        SelfLine(session, SysMsgPetCannotUseItem, "This pet cannot use this item.");
    }

    // ---------------------------------------------------------------- pick up

    /// <summary>Mobius <c>Pet.doPickupItem</c> once the pet stands on the item: protection, slots, weight, into its bag.</summary>
    void PetPickUp(ZoneEntity owner, ZoneEntity s, PetState pet, ZoneEntity ground, long now)
    {
        pet.PickupTargetId = 0;
        var session = owner.Session!;
        string name = ItemName(session.Language, ground.GroundItemId);
        if (!CanPickupProtected(owner, ground, now) || IsHerb(ground.GroundItemId) || !_game.Items.TryGet(ground.GroundItemId, out var def) || def == null)
        {
            SelfLine(session, SysMsgFailedToPickup, $"You have failed to pick up {name}.", name);
            return;
        }
        bool merges = def.Stackable && pet.Inventory.FindByItemId(def.Id) != null;
        int pieces = def.Stackable ? 1 : ground.GroundCount;
        if (!merges && pet.Inventory.Items.Count + pieces > PetInventorySlots)
        {
            SelfLine(session, SysMsgPetBagFull, "Your pet cannot carry any more items. Remove some, then try again.");
            return;
        }
        if (pet.Inventory.TotalWeight + WeightOf(def.Id, ground.GroundCount) > pet.Template.Load)
        {
            SelfLine(session, SysMsgPetTooHeavy, "Unable to place item, your pet is too encumbered.");
            return;
        }
        int count = ground.GroundCount;
        var bag = LedgerAccount.Pet(pet.ControlObjectId);
        var move = BeginLedgerMove(LedgerTxKind.Pickup, owner.ObjectId, ground.ObjectId);
        ObserveLedger(move, bag);
        PostOffGround(move, ground);
        move.Post(bag, def.Id, count, PiecesOf(AddGroundStack(pet.Inventory, ground)));
        PickUpGroundItem(s, ground);
        move.Commit(LedgerHoldingsOf);
        if (def.Id == WarehouseRules.AdenaItemId)
            SelfLine(session, SysMsgPetPickedUpAdena, $"Your pet picked up {count} adena.", count.ToString());
        else if (count > 1)
            SelfLine(session, SysMsgPetPickedUpCount, $"Your pet picked up {count} {name}(s).", name, count.ToString());
        else
            SelfLine(session, SysMsgPetPickedUp, $"Your pet picked up {name}.", name);
        CommitPetBag(session, owner, s);
        SendPetInventory(owner, s);
        SendSummonInfo(s);
    }

    /// <summary>Pick-up order: run to the item, take it when within pick-up range.</summary>
    bool ThinkPetPickup(ZoneEntity owner, ZoneEntity s, PetState pet, long now)
    {
        if (pet.PickupTargetId == 0)
            return false;
        if (!_byId.TryGetValue(pet.PickupTargetId, out var ground) || ground.Kind != ZoneEntityKind.GroundItem ||
            ground.InstanceId != s.InstanceId || !ZoneCombat.Within(s.X, s.Y, ground.X, ground.Y, SummonMaxChase))
        {
            pet.PickupTargetId = 0;
            return false;
        }
        if (!ZoneCombat.InPickupRange(s.X, s.Y, ground.X, ground.Y))
        {
            SummonApproach(s, ground, 20, now);
            return true;
        }
        if (s.MoveActive)
        {
            StopTimedMove(s);
            BroadcastNpcMove(s, s.X, s.Y, s.Z);
        }
        PetPickUp(owner, s, pet, ground, now);
        return true;
    }

    // ---------------------------------------------------------------- pet resurrection

    /// <summary>
    /// A resurrection on a dead pet (skill or the pet scroll): revived at hit time with the skill's exp restore.
    /// Mobius asks the owner first when someone else casts it; here it lands directly.
    /// </summary>
    string? TrySkillUseResurrectPet(ZoneSession session, ZoneEntity player, ZoneEntity target, int skillId,
        SkillDefinition template, SkillLevelData levelData, int level, long now, double power)
    {
        var casterStatus = PaySkillCost(player, template, levelData);
        var (hitMs, reuseMs, castMs) = ScaledSkillTimes(player, template, level);
        if (reuseMs > 0)
            player.SkillReuseUntilMs[skillId] = now + reuseMs;
        var cast = BuildCast(player, target, skillId, level, hitMs, castMs, reuseMs);
        StopForCast(player, target, now);
        FanoutSkill(player, target, cast, targetStatus: null, casterStatus);
        player.CastingUntilMs = now + Math.Max(0, castMs);
        int petOwnerId = target.ObjectId;
        uint petWire = RequireWireGeneration(target);
        ScheduleEffect(player, player, template, level, now, hitMs, (_, _) =>
        {
            if (!_byId.TryGetValue(petOwnerId, out var ownerAtHit) || !ownerAtHit.Dead
                || RequireWireGeneration(ownerAtHit) != petWire || PetOf(ownerAtHit) == null)
                return;
            RevivePet(ownerAtHit, power);
        }, allowDeadTarget: true);
        return null;
    }

    /// <summary>Blessed Scroll of Resurrection for Pets (Mobius 2179): 15 s static cast on the dead pet, 100 % exp back.</summary>
    string? TryUsePetResurrectScroll(ZoneSession session, ZoneEntity player, ItemInstance scroll)
    {
        long now = NowUnixMs();
        if (player.Dead || now < player.CastingUntilMs)
            return null;
        int targetId = session.SelectedTargetId;
        if (!_byId.TryGetValue(targetId, out var target) || PetOf(target) == null || !target.Dead)
        {
            string name = ItemName(session.Language, scroll.ItemId);
            SelfLine(session, SysMsgUnsuitableTerms, $"{name} cannot be used due to unsuitable terms.", name);
            return null;
        }
        // Skill 2179 is a real static cast: hit + cool of the skills.json template (Mobius skills 02100-02199.xml), one formula.
        var template = _game.Skills.Require(PetResurrectSkillId);
        var times = ZoneCombat.UnscaledSkillCast(template.HitTimeMsAt(1), template.CoolTimeMsAt(1));
        if (!ZoneCombat.InCastRange(player.X, player.Y, target.X, target.Y, template.CastRange))
            return SkillProtocol.Range;
        var cast = BuildCast(player, target, PetResurrectSkillId, 1, times.HitMs, times.CastMs, 0);
        StopForCast(player, target, now);
        FanoutSkill(player, target, cast, targetStatus: null, CasterMpStatus(player));
        player.CastingUntilMs = now + times.CastMs;
        int scrollObjectId = scroll.ObjectId;
        ScheduleEffect(player, player, template, 1, now, times.HitMs, (_, _) =>
        {
            if (!_byId.ContainsKey(target.ObjectId) || !target.Dead || player.Inventory?.Find(scrollObjectId) is not { } item)
                return;
            player.Inventory.TryReduce(item, 1, out bool removed);
            SaveInventory(session, player.Inventory);
            RevivePet(target, 100);
        });
        return null;
    }

    // ---------------------------------------------------------------- test hooks

    internal void AdvancePetFeed(ZoneEntity player)
    {
        using (_affinity.Step())
        {
            if (PetEntityOf(player) is { } s && OwnerOf(s) is { } owner)
                TickPetFeed(owner, s, s.Summon!.Pet!, NowUnixMs());
        }
    }

    internal void AddPetExp(ZoneEntity player, long exp)
    {
        using (_affinity.Step())
        {
            if (PetEntityOf(player) is { } s && OwnerOf(s) is { } owner)
                AddPetExp(owner, s, s.Summon!.Pet!, exp);
        }
    }

    internal void KillSummon(ZoneEntity summon)
    {
        using (_affinity.Step())
            SummonDied(summon, null, NowUnixMs());
    }

    internal StoredPet? LoadPetOnStep(int controlObjectId)
    {
        using (_affinity.Step())
            return LoadPet(controlObjectId);
    }

    // ---------------------------------------------------------------- rename (Mobius RequestChangePetName)

    /// <summary>Mobius <c>RequestChangePetName</c>: set the name once while the pet is out.</summary>
    public Task<string?> TryChangePetNameAsync(ZoneSession session, ChangePetNameMsg request, CancellationToken ct)
    {
        if (!IsLive(session))
            return Task.FromResult<string?>("world");
        using (_affinity.Step())
            return Task.FromResult(TryChangePetName(session, request));
    }

    string? TryChangePetName(ZoneSession session, ChangePetNameMsg request)
    {
        if (!IsLive(session) || !_byId.TryGetValue(session.ObjectId, out var owner))
            return "world";

        var summon = SummonOf(owner);
        if (summon == null)
            return null;

        if (PetOf(summon) is not { } pet)
        {
            SelfLine(session, SysMsgDoNotHaveAPet, DoNotHaveAPetText);
            return null;
        }

        if (!string.IsNullOrEmpty(pet.Name))
        {
            SelfLine(session, SysMsgPetNameAlreadySet, PetNameAlreadySetText);
            return null;
        }

        string name = request.Name ?? "";
        if (PetNameTaken(name, summon.NpcId, pet.ControlObjectId))
        {
            SelfLine(session, SysMsgPetNameInUse, PetNameInUseText);
            return null;
        }

        if (name.Length < PetNameMinLength || name.Length > PetNameMaxLength)
        {
            ZoneLog.Warn(
                $"pet rename rejected object={owner.ObjectId} collar={pet.ControlObjectId}: length {name.Length} (need {PetNameMinLength}-{PetNameMaxLength})");
            SelfLine(session, 0, PetNameLengthText);
            return null;
        }

        if (!NameRules.IsPetName(name))
        {
            ZoneLog.Warn(
                $"pet rename rejected object={owner.ObjectId} collar={pet.ControlObjectId}: invalid name '{name}'");
            SelfLine(session, SysMsgPetNameInvalid, PetNameInvalidText);
            return null;
        }

        pet.Name = name;
        summon.Name = name;
        SavePetVitals(owner, summon);
        SendSummonInfo(summon);
        BroadcastPetName(summon, owner.ObjectId);
        ZoneLog.Info($"pet rename object={owner.ObjectId} collar={pet.ControlObjectId} name={name}");
        return null;
    }

    bool PetNameTaken(string name, int npcId, int exceptControlObjectId)
    {
        if (string.IsNullOrEmpty(name) || npcId <= 0)
            return false;

        foreach (int id in _summonIds)
        {
            if (!_byId.TryGetValue(id, out var s) || PetOf(s) is not { } other)
                continue;
            if (other.ControlObjectId == exceptControlObjectId || s.NpcId != npcId)
                continue;
            if (string.Equals(other.Name, name, StringComparison.Ordinal))
                return true;
        }

        if (_persist.Enabled)
            return _persist.PetNameExists(name, npcId, exceptControlObjectId);

        foreach (var row in _petMemory.Values)
        {
            if (row.ControlObjectId == exceptControlObjectId || row.NpcId != npcId)
                continue;
            if (string.Equals(row.Name, name, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>Mobius <c>Summon.broadcastNpcInfo</c>: peers get a fresh EntitySpawn with the new name.</summary>
    void BroadcastPetName(ZoneEntity summon, int ownerObjectId) =>
        BroadcastPetPeerRefresh(summon, ownerObjectId);

    /// <summary>aCis <c>broadcastNpcInfo</c>: level and other pawn fields seen by knownlist watchers.</summary>
    void BroadcastPetPeerRefresh(ZoneEntity summon, int ownerObjectId)
    {
        if (NetBridge == null)
            return;
        foreach (int watcher in KnownWatchers(summon.ObjectId))
        {
            if (watcher == ownerObjectId)
                continue;
            NetBridge.FanoutKnownlistDiff(watcher, [summon.ObjectId], []);
        }
    }
}
