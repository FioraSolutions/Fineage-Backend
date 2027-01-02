using Fineage.Zone.Geo;
using Fineage.Game;
using Fineage.Game.Quests;
using Fineage.Accounts;
using Fineage.Protocol;
using Fineage.Zone.Chat;
using Fineage.Zone.Combat;
using Fineage.Zone.Interest;
using Fineage.Zone.Spawns;
using Fineage.Zone.Drops;
using Fineage.Zone.Bosses;
using Fineage.Game.Shops;
using Fineage.Zone.NpcHtml;
using Fineage.Zone.Shops;
using Fineage.Zone.SevenSigns;
using Fineage.Zone.Dungeons;
using Fineage.Zone.Siege;
using Fineage.Zone.Olympiad;
using Fineage.Game.Services;

namespace Fineage.Zone.World;

readonly record struct UnlinkPersistSnapshot(ZoneSession Session, ZoneEntity Entity);

public enum ZoneEntityKind
{
    Npc = 0,
    GroundItem = 1,
    Player = 2
}

/// <summary>Ground-item fields composed off <see cref="ZoneEntity"/> (#353).</summary>
sealed class ZoneGroundItemPayload
{
    public int ItemId { get; set; }
    public int Count { get; set; } = 1;
    public bool Stackable { get; set; }
    public int Enchant { get; set; }
    public int OwnerId { get; set; }
    public long ProtectUntilMs { get; set; }
    public long ExpireAtMs { get; set; }
}

/// <summary>NPC spoil/sweep corpse fields composed off <see cref="ZoneEntity"/> (#353).</summary>
sealed class ZoneNpcSpoilPayload
{
    public int SpoilerObjectId { get; set; }
    public List<Drops.DropStack> SweepItems { get; } = [];
    public bool CorpseAwaitingSweep { get; set; }
    /// <summary>Mobius <c>Attackable._seed</c> / <c>_seederObjId</c>: the seed picked by the seed item, before Sowing lands.</summary>
    public int SeedId { get; set; }
    public int SeederObjectId { get; set; }
    /// <summary>Mobius <c>_seeded</c>: Sowing succeeded; the crop below waits for the seeder's Harvester.</summary>
    public bool Seeded { get; set; }
    public int HarvestItemId { get; set; }
    public int HarvestCount { get; set; }
}

/// <summary>NPC merchant tax/town fields composed off <see cref="ZoneEntity"/> (#353).</summary>
sealed class ZoneNpcMerchantPayload
{
    public int MerchantCastleId { get; set; }
    public string? MerchantTown { get; set; }
    public int MerchantBaseTaxPercent { get; set; }
}

/// <summary>NPC template / identity combat fields composed off <see cref="ZoneEntity"/> (#353).</summary>
sealed class ZoneNpcTemplatePayload
{
    public string NpcType { get; set; } = "";
    public int NpcId { get; set; }
    public bool Attackable { get; set; }
    public long RewardExp { get; set; }
    public int RewardSp { get; set; }
    public double PAtk { get; set; }
    public double HpRegen { get; set; }
    public double MpRegen { get; set; }
    public double PDef { get; set; }
    public int PAtkSpd { get; set; }
    public int MAtkSpd { get; set; }
    public int AttackRange { get; set; }
    public string AttackType { get; set; } = "";
    public int Rhand { get; set; }
    public int Lhand { get; set; }
    public int CollisionRadius { get; set; }
    public bool Aggressive { get; set; }
    public int AggroRange { get; set; }
    public int ClanHelpRange { get; set; }
    public IReadOnlyList<string>? Clans { get; set; }
    public IReadOnlyList<int>? IgnoreNpcIds { get; set; }
    public double BaseAccuracy { get; set; }
    public double BaseEvasion { get; set; }
    public int BaseCritical { get; set; }
    public int RandomDamage { get; set; }
    /// <summary>Mobius <c>getSTR()</c> (default 40); only the blow crit rate reads it.</summary>
    public int Str { get; set; } = 40;
    /// <summary>
    /// Mobius <c>Creature.isLethalable</c>: written from the template / spawn row by
    /// <see cref="ZoneWorld.MaterializeNpc"/>. No initializer — an unset payload is a materialization bug, not a
    /// lethalable NPC, and <see cref="ZoneEntity.NpcLethalable"/> refuses to answer for one.
    /// </summary>
    public bool? Lethalable { get; set; }
    public int ShieldDef { get; set; }
    public int ShieldRate { get; set; }
    public double MAtk { get; set; }
    public double MDef { get; set; }
    public int NpcSoulShotLeft { get; set; }
    public int NpcSoulShotChance { get; set; }
    public int NpcSpiritShotLeft { get; set; }
    public int NpcSpiritShotChance { get; set; }
    /// <summary>Mobius <c>Npc._shotsMask</c> SOULSHOTS bit: charged by <c>rechargeShots</c>, kept on a miss.</summary>
    public bool NpcSoulshotCharged { get; set; }
    /// <summary>Mobius <c>Npc._shotsMask</c> SPIRITSHOTS bit.</summary>
    public bool NpcSpiritshotCharged { get; set; }
    public IReadOnlyDictionary<string, double>? DefenceTraits { get; set; }
    public IReadOnlyList<Fineage.Zone.Npcs.NpcAiSkill>? AiSkills { get; set; }
    public IReadOnlyList<Fineage.Zone.Npcs.NpcAiSupportSkill>? AiHealSkills { get; set; }
    public IReadOnlyList<Fineage.Zone.Npcs.NpcAiSupportSkill>? AiBuffSkills { get; set; }
    public IReadOnlyList<Fineage.Zone.Npcs.NpcAiSupportSkill>? AiDebuffSkills { get; set; }
    public IReadOnlyList<Fineage.Zone.Npcs.NpcAiSupportSkill>? AiImmobilizeSkills { get; set; }
    public IReadOnlyList<Fineage.Zone.Npcs.NpcAiSupportSkill>? AiSilenceSkills { get; set; }
    public IReadOnlyList<Fineage.Zone.Npcs.NpcAiSupportSkill>? AiSuicideSkills { get; set; }
    public int MinSkillChance { get; set; } = 7;
    public int MaxSkillChance { get; set; } = 15;
    /// <summary>aCis <c>NpcTemplate.AIType</c> (data/npc-ai-types.json).</summary>
    public Npcs.NpcAiType NpcAiType { get; set; } = Npcs.NpcAiType.Default;
    /// <summary>aCis <c>L2Attackable.canSeeThroughSilentMove</c> from scripted <c>SeeThroughSilentMove</c> onSpawn.</summary>
    public bool SeeThroughSilentMove { get; set; }
}

/// <summary>Player race/clan/PvP identity fields composed off <see cref="ZoneEntity"/> (#353).</summary>
sealed class ZonePlayerIdentityPayload
{
    public int Race { get; set; }
    public int Sex { get; set; }
    public bool Hero { get; set; }
    /// <summary>Block G1: Mobius <c>isNoble</c>, persisted in the class state.</summary>
    public bool Noble { get; set; }
    /// <summary>Mobius <c>getBaseClass</c>; 0 = same as the active class (never subclassed).</summary>
    public int BaseClassId { get; set; }
    /// <summary>Mobius <c>getClassIndex</c>: 0 = base class active, 1–3 = that subclass active.</summary>
    public int ClassIndex { get; set; }
    /// <summary>Every class slot that is not active (base parked at index 0 while a subclass plays).</summary>
    public List<Fineage.Accounts.StoredClassSlot> ClassSlots { get; set; } = [];
    public bool InClan { get; set; }
    public bool ClanLeader { get; set; }
    public int PledgeClass { get; set; }
    public int CastleId { get; set; }
    public int HideoutId { get; set; }
    public int InClanHallZoneId { get; set; }
    public double HallRegenHpMult { get; set; } = 1d;
    public double HallRegenMpMult { get; set; } = 1d;
    public int PledgeType { get; set; }
    public int PowerGrade { get; set; }
    public int ClanPrivileges { get; set; }
    public int ClanCrestId { get; set; }
    public int LargeCrestId { get; set; }
    public int AllyId { get; set; }
    public int AllyCrestId { get; set; }
    /// <summary>Active clan warehouse window (Mobius setActiveWarehouse(clan WH)).</summary>
    public bool ClanWarehouseOpen { get; set; }
    public bool PvpFlagged { get; set; }
    public long PvpFlagUntilMs { get; set; }
    public bool PvpFlagBlink { get; set; }
    public int PkKills { get; set; }
    public int PvpKills { get; set; }
    public int Karma { get; set; }
    public int SavedKarmaBeforeCurse { get; set; }
    public int SavedPkKillsBeforeCurse { get; set; }
    /// <summary>Mobius <c>getCursedWeaponEquippedId</c>; 0 when none.</summary>
    public int CursedWeaponItemId { get; set; }
    public int ClanId { get; set; }
    public bool Newbie { get; set; } = true;

    /// <summary>aCis <c>Player.getNewbie()</c> reward bitmask (MissQueen coupon bits 16 and 32).</summary>
    public int NewbieRewardMask { get; set; }

    /// <summary>Mobius wedding: <c>_coupleId</c> / <c>_partnerId</c> / <c>_married</c>.</summary>
    public int CoupleId { get; set; }
    public int PartnerId { get; set; }
    public bool Married { get; set; }
}

/// <summary>Transient wedding ceremony / engage UI state (Mobius marry request flags).</summary>
sealed class ZoneWeddingSessionPayload
{
    public int EngageInviterId { get; set; }
    public bool MarryRequest { get; set; }
    public bool MarryAccepted { get; set; }
}

/// <summary>Shared HP/MP/XP/sitting/death fields composed off <see cref="ZoneEntity"/> (#353).</summary>
sealed class ZoneEntityVitalsPayload
{
    public int CurHp { get; set; }
    public int MaxHp { get; set; }
    public int CurMp { get; set; }
    public int MaxMp { get; set; }
    public int CurCp { get; set; }
    public int MaxCp { get; set; }
    public int Level { get; set; } = 1;
    public long Exp { get; set; }
    /// <summary>Mobius <c>_expBeforeDeath</c>: exp snapshot taken before the death penalty, used by resurrection restore.</summary>
    public long ExpBeforeDeath { get; set; }
    public int Sp { get; set; }
    public bool Sitting { get; set; }
    /// <summary>Mobius <c>_sittingInProgress</c>: unix ms the sit/stand animation lock ends, 0 when idle.</summary>
    public long SitTransitionDueMs { get; set; }
    /// <summary>The running transition is a stand (logical sitting clears when it completes).</summary>
    public bool SitTransitionStanding { get; set; }
    /// <summary>Mobius <c>_isFakeDeath</c>: the pawn plays dead without being flagged dead.</summary>
    public bool FakeDeath { get; set; }
    /// <summary>aCis <c>Player.isRecentFakeDeath()</c> until ms (Config PlayerFakeDeathUpProtection).</summary>
    public long RecentFakeDeathUntilMs { get; set; }
    public bool Dead { get; set; }
    /// <summary>Mobius <c>_reviveRequested</c>: a skill resurrection ConfirmDlg is outstanding.</summary>
    public bool ReviveRequested { get; set; }
    /// <summary>Mobius <c>_revivePower</c>: restore percent offered by the pending resurrection.</summary>
    public double RevivePower { get; set; }
}

/// <summary>Shared combat timing / DEX / enchant/decay fields composed off <see cref="ZoneEntity"/> (#353).</summary>
sealed class ZoneEntityCombatPayload
{
    public int Dex { get; set; } = 30;
    public long CombatUntilUnixMs { get; set; }
    public long CastingUntilMs { get; set; }
    /// <summary>Mobius <c>_castInterruptTime</c>: until this moment Escape may <c>abortCast</c>; aftercast lies beyond it.</summary>
    public long CastAbortUntilMs { get; set; }
    public PendingSkillHit? PendingHit { get; set; }
    public int ActiveEnchantObjectId { get; set; }
    public bool AugmentCancelWindow { get; set; }
    /// <summary>Variation make UI: selected target, life stone, gemstone.</summary>
    public int AugmentTargetObjectId { get; set; }
    public int AugmentRefinerObjectId { get; set; }
    public int AugmentGemstoneObjectId { get; set; }
    public long AugmentGemstoneCount { get; set; }
    public long DecayAtMs { get; set; }
}

/// <summary>Shared move / swim / path fields composed off <see cref="ZoneEntity"/> (#353).</summary>
sealed class ZoneEntityMovePayload
{
    /// <summary>
    /// Mobius <c>CreatureStat.getGmSpeedMultiplier()</c> — the <c>//gmspeed</c> AdminGmSpeed multiplier
    /// (1 = off, the Mobius default). Folded in <c>FoldSpeed</c> after the stat funcs, before the GM cap.
    /// </summary>
    public double GmSpeedMultiplier { get; set; } = 1d;

    public float BaseRunSpeed { get; set; }
    public float? LiveRunSpeed { get; set; }
    public float BaseWalkSpeed { get; set; }
    public float? LiveWalkSpeed { get; set; }
    public float BaseSwimRunSpeed { get; set; }
    public float BaseSwimWalkSpeed { get; set; }
    public float? LiveSwimRunSpeed { get; set; }
    public float? LiveSwimWalkSpeed { get; set; }
    public bool Running { get; set; } = true;
    public bool InWater { get; set; }
    public bool InSwamp { get; set; }
    public double SwampMoveBonus { get; set; } = 1d;
    public long DamageZoneNextAtMs { get; set; }
    public long NoLandingDismountAtMs { get; set; }
    public bool MoveActive { get; set; }
    public int MoveDestX { get; set; }
    public int MoveDestY { get; set; }
    public int MoveDestZ { get; set; }
    public long MoveLastTickMs { get; set; }
    public Queue<(int X, int Y, int Z)> MovePath { get; } = new();
    public bool MoveSegmentDirty { get; set; }
    public int AoiRefreshX { get; set; }
    public int AoiRefreshY { get; set; }
    /// <summary>AOI grid cell of the last knownlist refresh (<see cref="Interest.GridAoi.CellKeyAt"/>).</summary>
    public long AoiRefreshCell { get; set; }
    /// <summary>L2 geodata cell (16 u, <see cref="SpatialCells.KeyAt"/>) of the last mid-move <see cref="Geo.GeoEngine.GetHeight"/> snap.</summary>
    public long MoveGeoHeightCell { get; set; }
    /// <summary>Whether <see cref="MoveGeoHeightCell"/> is set (cell key 0 is a valid geo cell).</summary>
    public bool MoveGeoHeightCellValid { get; set; }
    /// <summary>A* path not ready yet; resolved by the <c>npc.paths</c> stage before movement runs.</summary>
    public bool PathfindPending { get; set; }
    public int PathWantX { get; set; }
    public int PathWantY { get; set; }
    public int PathWantZ { get; set; }
}

/// <summary>Player skill / abnormal / shortcut fields composed off <see cref="ZoneEntity"/> (#353).</summary>
sealed class ZonePlayerSkillsPayload
{
    public Dictionary<int, Fineage.Accounts.StoredShortcut> Shortcuts { get; } = [];
    /// <summary>Mobius MacroList keyed by macro id.</summary>
    public Dictionary<int, Fineage.Accounts.StoredMacro> Macros { get; } = [];
    /// <summary>Mobius MacroList._revision (starts at 1).</summary>
    public int MacroRevision { get; set; } = 1;
    /// <summary>Next id when creating (Mobius starts at 1000).</summary>
    public int MacroNextId { get; set; } = Fineage.Accounts.StoredMacro.FirstId;
    public Dictionary<int, int> LearnedSkills { get; } = [];
    public bool HasStatAbnormal { get; set; }
    /// <summary>The PAtkSpd the last remote spawn frame (CharInfo) carried for this player; see <c>PeerVisiblePAtkSpd</c>.</summary>
    public int PeerPAtkSpd { get; set; }
    /// <summary>The MAtkSpd the last remote spawn frame carried for this player; see <c>PeerVisibleMAtkSpd</c>.</summary>
    public int PeerMAtkSpd { get; set; }
    public List<ZoneAbnormalEntry> Abnormals { get; } = [];
    public Dictionary<int, int> KnownSkills { get; } = [];
    /// <summary>
    /// Mobius <c>Clan.addSkillEffects</c> rows (Clan Might 376, Aegis 377, …). Not persisted on the character —
    /// refreshed from the clan skill book on join / enter / leave via <c>RefreshClanSkills</c>.
    /// Folded into combat mods via <c>PassiveSkillLevels</c>.
    /// </summary>
    public Dictionary<int, int> ClanSkills { get; } = [];
    /// <summary>
    /// Ephemeral equip + complete armor-set skills (Mobius <c>Inventory.addSkill(..., false)</c>).
    /// Rebuilt by <c>RefreshGearSkills</c>; never persisted.
    /// </summary>
    public Dictionary<int, int> GearSkills { get; } = [];
    /// <summary>Ephemeral Zariche / Akamanah passive while the blade is active (Mobius <c>addSkill(false)</c>).</summary>
    public Dictionary<int, int> CursedSkills { get; } = [];
    /// <summary>Equipped <c>item_skill</c> rows already warned as missing from stat catalogs (per login).</summary>
    internal HashSet<(int ItemId, int SkillId)> ReportedMissingEquipSkills { get; } = [];
    public Dictionary<int, long> SkillReuseUntilMs { get; } = [];
    public Dictionary<int, long> ItemReuseUntilMs { get; } = [];
    /// <summary>Bumped when <see cref="ZoneWorld.InvalidatePlayerStatModsCache"/> runs; invalidates cached folds.</summary>
    internal int StatModsCacheGeneration { get; set; }
    internal int StatModsCachedGeneration { get; set; } = -1;
    internal StatFoldGateContext StatModsCacheGate { get; set; }
    internal bool StatModsCachedEmpty { get; set; }
    internal CombatStatMods? StatModsCached { get; set; }
    internal int CombatStatsCachedGeneration { get; set; } = -1;
    internal StatFoldGateContext CombatStatsCacheGate { get; set; }
    internal PlayerCombatStats? CachedCombatStats { get; set; }
    internal int ActivePassiveLevelsGeneration { get; set; } = -1;
    internal int ActivePassiveLevelsFingerprint { get; set; }
    internal Dictionary<int, int>? CachedActivePassiveLevels { get; set; }
}

/// <summary>Inputs to the passive / penalty fold that are not stored inside <see cref="CombatStatMods"/>.</summary>
internal readonly record struct StatFoldGateContext(
    bool Night,
    bool Running,
    bool Moving,
    bool Resting,
    int HpPercent,
    int AbnormalFingerprint,
    int PassiveSourcesFingerprint,
    int WeightPenaltyLevel,
    int WeaponGradePenalty,
    int ArmorGradePenalty,
    int DeathPenaltyLevel,
    int GradePenaltyLevel,
    int HennaFingerprint,
    int GearPaperdollFingerprint)
{
    public static StatFoldGateContext For(ZoneEntity player, bool isNight)
    {
        double hpPercent = player.MaxHp <= 0 ? 100d : 100d * player.CurHp / player.MaxHp;
        return new(
            isNight,
            player.MoveActive && player.Running,
            player.MoveActive,
            player.Sitting,
            (int)Math.Round(hpPercent),
            AbnormalFingerprintOf(player),
            PassiveSourcesFingerprintOf(player),
            player.WeightPenaltyLevel,
            player.WeaponGradePenalty,
            player.ArmorGradePenalty,
            player.DeathPenaltyLevel,
            player.GradePenaltyLevel,
            HennaFingerprintOf(player),
            GearPaperdollFingerprintOf(player));
    }

    static int AbnormalFingerprintOf(ZoneEntity player)
    {
        int mix = player.Abnormals.Count;
        foreach (var a in player.Abnormals)
            mix ^= (a.Id * 397) ^ (a.SkillLevel * 31) ^ a.Value;
        return mix;
    }

    static int PassiveSourcesFingerprintOf(ZoneEntity player)
    {
        int mix = 0;
        Mix(player.KnownSkills);
        Mix(player.GearSkills);
        Mix(player.ClanSkills);
        Mix(player.CursedSkills);
        return mix;

        void Mix(IReadOnlyDictionary<int, int> map)
        {
            foreach (var (id, level) in map)
                mix ^= (id * 397) ^ (level * 31);
        }
    }

    static int HennaFingerprintOf(ZoneEntity player) =>
        (player.HennaDye1 * 397) ^ (player.HennaDye2 * 31) ^ (player.HennaDye3 * 17)
        ^ (player.HennaStr * 13) ^ (player.HennaCon * 11) ^ (player.HennaDex * 7)
        ^ (player.HennaInt * 5) ^ (player.HennaMen * 3) ^ (player.HennaWit * 2);

    /// <summary>Paperdoll item ids and enchant levels — gear bases sit outside <see cref="CombatStatMods"/>.</summary>
    static int GearPaperdollFingerprintOf(ZoneEntity player)
    {
        if (player.Inventory == null)
            return 0;
        int mix = 0;
        foreach (PaperdollSlot slot in Enum.GetValues<PaperdollSlot>())
        {
            var item = player.Inventory.GetEquipped(slot);
            if (item == null)
                continue;
            mix ^= ((int)slot * 397) ^ (item.ItemId * 31) ^ (item.EnchantLevel * 17);
        }

        return mix;
    }
}

/// <summary>Player penalty / shot / regen-carry fields composed off <see cref="ZoneEntity"/> (#353).</summary>
sealed class ZonePlayerStatusPayload
{
    public int ExpertiseBonus { get; set; }
    public int WeaponGradePenalty { get; set; }
    public int ArmorGradePenalty { get; set; }
    public int GradePenaltyLevel { get; set; }
    public int DeathPenaltyLevel { get; set; }
    public int WeightPenaltyLevel { get; set; }
    public double RegenCarryHp { get; set; }
    public double RegenCarryMp { get; set; }
    public double RegenCarryCp { get; set; }
    public bool SoulshotCharged { get; set; }
    public int SpiritshotCharge { get; set; }
    public int EffectSpiritshotCharge { get; set; }
    /// <summary>Mobius RollingDice flood gate: unix ms when the next roll is allowed.</summary>
    public long DiceReadyAtMs { get; set; }
    /// <summary>Mobius EtcStatusUpdate charges (Sonic Focus / Focus Force stacks).</summary>
    public int ForceCharges { get; set; }
    /// <summary>Mobius <c>ResetChargesTask</c>: unix ms when stacks clear after 10 min idle (0 = none scheduled).</summary>
    public long ForceChargeResetAtUnixMs { get; set; }
    public HashSet<int> AutoShots { get; } = [];
    /// <summary>Mobius henna dye ids in the three tattoo slots (0 = empty).</summary>
    public int HennaDye1 { get; set; }
    public int HennaDye2 { get; set; }
    public int HennaDye3 { get; set; }
    /// <summary>Cached sum of worn henna STR/CON/… (recomputed when dyes change).</summary>
    public int HennaStr { get; set; }
    public int HennaCon { get; set; }
    public int HennaDex { get; set; }
    public int HennaInt { get; set; }
    public int HennaMen { get; set; }
    public int HennaWit { get; set; }

    /// <summary>
    /// Mobius <c>Player._elementSeedTime</c>: after this unix ms every element seed count reads as zero until
    /// a new seed is added.
    /// </summary>
    public long ElementSeedWindowUntilMs { get; set; }

    /// <summary>Mobius per-element seed counters (<c>_elementSeeds</c>) while the window above is active.</summary>
    public Dictionary<string, int> ElementSeedCounts { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Mobius <c>Player._isInvul</c> (admin_invul / skills). Blocks incoming HP damage.</summary>
    public bool Invulnerable { get; set; }

    /// <summary>aCis <c>_isTeleporting</c> until client <c>Appearing</c> or a server fallback completes <c>onTeleported</c>.</summary>
    public bool ClientTeleportPending { get; set; }

    /// <summary>Unix ms when <see cref="ClientTeleportPending"/> is force-completed if <c>Appearing</c> never arrives.</summary>
    public long ClientTeleportPendingUntilMs { get; set; }

    /// <summary>aCis spawn protection after <c>onTeleported</c> (<c>setProtection(true)</c>).</summary>
    public long SpawnProtectedUntilMs { get; set; }

    /// <summary>Mobius GM hide / invis: non-GM peers omit this player from their knownlist.</summary>
    public bool Invisible { get; set; }

    /// <summary>Mobius CA1 channel: skill still ticking until this unix ms. 0 = not channeling.</summary>
    public long ChannelUntilMs { get; set; }
    public int ChannelSkillId { get; set; }
    public int ChannelSkillLevel { get; set; }
    public int ChannelX { get; set; }
    public int ChannelY { get; set; }
    public int ChannelZ { get; set; }
    public long ChannelNextTickMs { get; set; }
    public int ChannelTickMs { get; set; }
    public int ChannelMpPerTick { get; set; }
    public int ChannelAffectRange { get; set; }
    /// <summary>Mobius <c>onMagicHitTimer</c> launch MP still owed for an active CA1 channel.</summary>
    public bool ChannelLaunchMpPending { get; set; }
    public long ChannelLaunchMpDueMs { get; set; }

    /// <summary>Set by <see cref="ZoneWorld.PaySkillCost"/>; consumed when a deferred cast is scheduled.</summary>
    public bool SkillCastChargeLaunchMp { get; set; }
}

/// <summary>Player private-store / manufacture fields composed off <see cref="ZoneEntity"/> (#353).</summary>
sealed class ZonePlayerStorePayload
{
    public byte PrivateStoreType { get; set; }
    public string PrivateStoreMessage { get; set; } = "";
    public List<PrivateStoreSellListing> PrivateSellList { get; } = [];
    public List<PrivateStoreBuyListing> PrivateBuyList { get; } = [];
    public List<ManufactureListing> ManufactureList { get; } = [];
    public HashSet<int> KnownRecipes { get; } = [];
}

/// <summary>NPC aggro / chase / return-home runtime fields composed off <see cref="ZoneEntity"/> (#353).</summary>
sealed class ZoneNpcAggroPayload
{
    public Dictionary<int, long> HateList { get; } = [];
    public Dictionary<int, long> DamageBy { get; } = [];
    /// <summary>Highest level credited for deep-blue drops among every attacker who damaged or hostile-skilled this mob.</summary>
    public int HighestAttackerLevel { get; set; }
    /// <summary>Mobius <c>_overhit</c> armed by <c>skill.isOverhit()</c> until <c>setOverhitValues</c> or clear.</summary>
    public bool OverhitArmed { get; set; }
    /// <summary>Excess damage on the killing over-hit strike (<c>Attackable._overhitDamage</c>).</summary>
    public double OverhitDamage { get; set; }
    /// <summary>Attacker object id from <c>setOverhitValues</c> (<c>_overhitAttacker</c>).</summary>
    public int OverhitAttackerObjectId { get; set; }
    public long NextAggroScanMs { get; set; }
    /// <summary>Mobius <c>_globalAggro</c> starts at -10 and steps toward 0 once per think.</summary>
    public int GlobalAggro { get; set; } = -10;
    /// <summary>Legacy unix-ms gate. Think uses <see cref="GlobalAggro"/>.</summary>
    public long ProactiveAggroAtMs { get; set; }
    /// <summary>Mobius <c>_attackTimeout</c>: unix ms when thinkAttack drops the target. 0 = not attacking.</summary>
    public long AttackTimeoutAtMs { get; set; }
    /// <summary>Mobius <c>Monster.getLeader()</c>. 0 = not a minion.</summary>
    public int LeaderObjectId { get; set; }
    /// <summary>Mobius <c>isRaidMinion</c>: follow offset is 500 instead of 200.</summary>
    public bool RaidMinion { get; set; }
    /// <summary>Privates already spawned for this master (Mobius <c>MinionList.spawnMinions</c>).</summary>
    public bool PrivatesSpawned { get; set; }
    public List<int> MinionIds { get; } = [];
    public long NextClanCallMs { get; set; }
    public bool StanceShown { get; set; }
    public int AggroTargetId { get; set; }
    public long NextMobAttackMs { get; set; }
    public int ChaseDestX { get; set; }
    public int ChaseDestY { get; set; }
    public bool Chasing { get; set; }
    public long LastAiTickMs { get; set; }
    /// <summary>Mobius <c>AttackableThinkTaskManager</c> next <c>thinkActive</c> at this unix ms.</summary>
    public long NextThinkMs { get; set; }
    /// <summary>Wheel slot this NPC is queued in. −1 none, −2 the every-tick job list.</summary>
    public int ThinkWheelSlot { get; set; } = -1;
    /// <summary>Last geo <c>getValidLocation</c> for idle wander, keyed to <see cref="WanderGeoFromX"/>/<see cref="WanderGeoFromY"/>.</summary>
    public int WanderGeoFromX { get; set; }
    public int WanderGeoFromY { get; set; }
    public int WanderWantX { get; set; }
    public int WanderWantY { get; set; }
    public int WanderGeoDestX { get; set; }
    public int WanderGeoDestY { get; set; }
    public int WanderGeoDestZ { get; set; }
    public bool HomeSet { get; set; }
    public int HomeX { get; set; }
    public int HomeY { get; set; }
    public int HomeZ { get; set; }
    public bool ReturningHome { get; set; }
    /// <summary>Smallest squared XY distance to home during the current return walk (progress detection).</summary>
    public long ReturnHomeProgressDistSq { get; set; }
    /// <summary>Unix ms before <see cref="ZoneWorld"/> may re-issue <c>moveToLocation</c> after a stalled leg.</summary>
    public long ReturnHomeRetryAtMs { get; set; }
    /// <summary>A treasure box that has already been opened, smashed, or provoked (Mobius Chest._isInteracted).</summary>
    public bool ChestInteracted { get; set; }
    /// <summary>Successful Unlock: drop the chest's own table, not the smashed/mimic remap.</summary>
    public bool ChestSpecialDrop { get; set; }
    /// <summary>aCis <c>Chests</c> first-interaction roll: true = treasure box behavior, false = mimic.</summary>
    public bool ChestRevealedAsBox { get; set; }
}
