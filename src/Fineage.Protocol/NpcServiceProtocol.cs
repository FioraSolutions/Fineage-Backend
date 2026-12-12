namespace Fineage.Protocol;

/// <summary>
/// Gatekeeper, Newbie Helper, and private warehouse.
/// Layout: <c>docs/npc-services-v2-protocol.md</c>.
/// Client requests sit at 105–109. Replies sit at 1105–1109.
/// System message ids on <see cref="MsgType.SystemMessage"/> are 190–209.
/// Shops are reserved at 96–99 / 1095–1098 / 180–189. Olympiad is reserved at 60–64 / 1070–1073 / 160–179.
/// </summary>
public static class NpcServiceProtocol
{
    public const ushort TeleportSelect = 105;
    public const ushort WarehouseDeposit = 106;
    public const ushort WarehouseWithdraw = 107;
    public const ushort SupportMagic = 108;
    public const ushort GiveBlessing = 109;

    public const ushort TeleportList = 1105;
    public const ushort WarehouseDepositList = 1106;
    public const ushort WarehouseWithdrawList = 1107;
    public const ushort NewbieBuffResult = 1108;
    public const ushort BlessingResult = 1109;

    /// <summary>
    /// A destination is on a loaded map when some spawned NPC is within this 2D radius.
    /// Talking Island local spots sit inside it once the village spawn is loaded.
    /// A town square sits inside it once that town's spawn map is enabled.
    /// </summary>
    public const int LoadedZoneRadius = 8000;

    /// <summary>Mobius <c>MaxOffsetOnTeleport</c>. The server default is this value unless <c>FINEAGE_TELEPORT_OFFSET</c> overrides it.</summary>
    public const int DefaultTeleportOffset = 50;

    public const int NotEnoughAdena = 190;
    public const int DestinationUnloaded = 191;
    public const int SiegeBlocked = 192;
    public const int Teleported = 193;
    public const int WarehouseFull = 194;
    public const int InventoryFull = 195;
    public const int WeightLimit = 196;
    public const int WarehouseAdena = 197;
    public const int TransactionComplete = 198;
    public const int BuffLevelLow = 199;
    public const int BuffLevelHigh = 200;
    public const int BuffNotNewbie = 201;
    public const int BuffThirdClass = 202;
    public const int BlessingRefused = 203;
    public const int UnknownTeleport = 204;
    /// <summary>Mobius TeleportHolder: noblesse lists refuse a non-noble (Block G1).</summary>
    public const int NoblesOnly = 205;
    public const int CannotStore = 206;
    public const int FreightDeferred = 207;
    /// <summary>Mobius TeleportHolder: <c>AltKarmaPlayerCanUseGK = False</c> refuses players with karma.</summary>
    public const int KarmaTeleportRefused = 210;
    public const string KarmaTeleportRefusedText = "Go away, you're not welcome here.";
    public const int BuffNone = 208;
    public const int EnchantOpen = 209;

    /// <summary>Stable log/report code for a gatekeeper refusal's system message (load test and zone log share it).</summary>
    public static string TeleportRefusalCode(int messageId) =>
        TryTeleportRefusalCode(messageId, out string code)
            ? code
            : throw new ArgumentOutOfRangeException(nameof(messageId), messageId, "not a gatekeeper refusal message");

    /// <summary>True when <paramref name="messageId"/> is a gatekeeper refusal; a client classifying replies uses this.</summary>
    public static bool TryTeleportRefusalCode(int messageId, out string code)
    {
        code = messageId switch
        {
            NotEnoughAdena => "not_enough_fee",
            DestinationUnloaded => "destination_unloaded",
            SiegeBlocked => "siege",
            UnknownTeleport => "unknown_teleport",
            NoblesOnly => "nobles_only",
            KarmaTeleportRefused => "karma",
            _ => ""
        };
        return code.Length > 0;
    }

    public const string NotEnoughAdenaText = "You do not have enough adena.";
    public const string DestinationUnloadedText = "That destination is not on a loaded map.";
    public const string SiegeBlockedText = "You cannot teleport to a village that is in a siege.";
    public const string TeleportedText = "You have been teleported.";
    public const string WarehouseFullText = "Your warehouse is full.";
    public const string InventoryFullText = "Your inventory is full.";
    public const string WeightLimitText = "You have exceeded the weight limit.";
    public const string TransactionCompleteText = "The transaction is complete.";
    public const string BuffLevelLowText = "You are too low level for supplemental magic.";
    public const string BuffLevelHighText = "You are too high level for supplemental magic.";
    public const string BuffNotNewbieText = "Only new characters may receive supplemental magic.";
    public const string BuffThirdClassText = "Only adventurers who have not completed their 3rd class transfer may receive these buffs.";
    public const string BlessingRefusedText = "The Blessing of Protection is only for characters under level 40 who have not completed their second class transfer.";
    public const string UnknownTeleportText = "That teleport is not available.";
    public const string NoblesOnlyText = "Only a Noblesse can use the Noblesse Only Teleport.";
    public const string CannotStoreText = "That item cannot be stored.";
    public const string BuffNoneText = "There is no supplemental magic for your level.";
    public const string EnchantOpenText = "Finish enchanting before using the warehouse.";
    public const string NotWarehouseText = "Only a warehouse keeper can store items.";
    public const string NotEnoughFeeText = "You do not have enough of the teleport fee.";

    public static bool InLoadedZone(int x, int y, IEnumerable<(int X, int Y)> anchors, int radius = LoadedZoneRadius)
    {
        long limit = (long)radius * radius;
        foreach (var (ax, ay) in anchors)
        {
            long dx = ax - (long)x;
            long dy = ay - (long)y;
            if (dx * dx + dy * dy <= limit)
                return true;
        }

        return false;
    }
}

/// <summary>Bypass intents the world applies. Handlers do not touch zone state.</summary>
public static class NpcServiceIntent
{
    public const string TeleportList = "teleport-list";
    public const string Teleport = "teleport";
    public const string Deposit = "deposit";
    public const string Withdraw = "withdraw";
    public const string SupportMagic = "support-magic";
    public const string SupportBlessing = "support-blessing";
    public const string GiveBlessing = "give-blessing";
    public const string SkillList = "skill-list";
    public const string LearnSkill = "learn-skill";
    /// <summary>Trainer <c>EnchantSkillList</c> (Mobius <c>Folk.showEnchantSkillList</c>): open the enchant offers window.</summary>
    public const string EnchantSkillList = "enchant-skill-list";
    public const string TerritoryStatus = "territory-status";
    /// <summary>Fisherman <c>FishSkillList</c>: the fishing guild skill window.</summary>
    public const string FishSkillList = "fish-skill-list";
    public const string FishingChampionship = "fishing-championship";
    public const string FishingChampionshipClaim = "fishing-championship-claim";
    /// <summary>Lottery seller <c>Loto N</c> (service id = N).</summary>
    public const string Loto = "loto";
    /// <summary>Race Manager bypass command (Mobius <c>BuyTicket</c>, <c>ShowOdds</c>, …).</summary>
    public const string MonsterRace = "monster-race";
    /// <summary>Black Marketeer of Mammon <c>SevenSigns 7 N</c>: N Ancient Adena for N adena (service id = N, −1 invalid).</summary>
    public const string AncientAdenaToAdena = "ancient-adena-to-adena";

    /// <summary>Mobius <c>VillageMaster</c> <c>Subclass N [p1] [p2]</c> (Block G1).</summary>
    public const string Subclass = "subclass";

    /// <summary>Mobius <c>Teleporter showNoblesSelect</c>: nobles_select.htm for a noble, not_nobles.htm otherwise.</summary>
    public const string NoblesSelect = "nobles-select";

    /// <summary>Interlude village master <c>RequestNobless</c> (Q247 gate; Mobius CT0 has no Java handler).</summary>
    public const string RequestNobless = "request-nobless";

    /// <summary>Mobius <c>OlympiadManager</c> <c>OlympiadDesc</c> / <c>OlympiadNoble</c> / <c>Olympiad</c> (Block G2).</summary>
    public const string Olympiad = "olympiad";

    /// <summary>Raid boss points ranking page (Mobius <c>RaidBossPointsManager</c> leaderboard HTML).</summary>
    public const string RaidBossRanking = "raid-boss-ranking";

    /// <summary>Mobius <c>WyvernManagerInstance</c> <c>RideWyvern</c>: rent wyvern for castle lord with B crystals.</summary>
    public const string WyvernRide = "wyvern-ride";

    /// <summary>Clan hall doorman <c>evolve N</c> (Mobius <c>PetManager.doEvolve</c>).</summary>
    public const string PetEvolve = "pet-evolve";

    /// <summary>Freight keeper <c>package_deposit</c> / <c>DepositF</c>: open account character list for shipping.</summary>
    public const string PackageDeposit = "package-deposit";

    /// <summary>Freight keeper <c>package_withdraw</c> / <c>WithdrawF</c>: open freight pickup window.</summary>
    public const string PackageWithdraw = "package-withdraw";

    /// <summary>Blacksmith variation make (<c>Augment 1</c>).</summary>
    public const string AugmentMake = "augment-make";

    /// <summary>Blacksmith variation cancel (<c>Augment 2</c>).</summary>
    public const string AugmentCancel = "augment-cancel";

    /// <summary>Mobius <c>EnterRift</c> / <c>ChangeRiftRoom</c> / <c>ExitRift</c> (Seven Signs rift HTML).</summary>
    public const string DimensionalRift = "dimensional-rift";

    /// <summary>Mobius festival guide <c>Festival</c> / <c>FestivalDesc</c> bypass commands.</summary>
    public const string Festival = "festival";

    public const string DoormanOpen = "doorman-open";
    public const string DoormanClose = "doorman-close";
    public const string HallLease = "hall-lease";
    public const string HallFunction = "hall-function";
    public const string HallSupport = "hall-support";
    public const string HallTeleport = "hall-teleport";
    public const string HallDeco = "hall-deco";
    public const string HallItemCreate = "hall-item-create";

    /// <summary>Gatekeeper Ziggurat <c>necro</c>/<c>cata</c> enter (Mobius Seven Signs dungeon HTML).</summary>
    public const string DungeonEnter = "dungeon-enter";

    /// <summary>Inner gatekeeper <c>exit</c> leave (Mobius Seven Signs dungeon HTML).</summary>
    public const string DungeonExit = "dungeon-exit";
}
