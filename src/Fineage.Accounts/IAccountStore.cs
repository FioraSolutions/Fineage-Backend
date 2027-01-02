using Fineage.Game.Economy;
using Fineage.Game.Quests;
using Fineage.Game.Verification;

namespace Fineage.Accounts;

public interface IAccountStore
{
    /// <summary>Next item instance id this store will assign (Mobius character_items sequence).</summary>
    int NextItemObjectId { get; }

    /// <summary>
    /// Reserves <paramref name="count"/> contiguous item instance ids and returns the first. Every process that
    /// shares this store (login creating starter kits, each zone allocating loot/shop items) draws from the same
    /// durable counter, so ids never collide across processes. A per-process copy of <see cref="NextItemObjectId"/>
    /// is not a valid allocator once a second process writes items.
    /// </summary>
    int ReserveItemObjectIds(int count);

    bool AccountExists(string account);

    AddAccountStatus TryAddAccount(string name, string passwordHash, string passwordSalt, int iterations, string? email);

    bool TryGetCredentialByEmail(string email, out AccountCredential credential);

    bool TryGetCredential(string account, out AccountCredential credential);

    /// <summary>Replaces stored password material after verify (rehash-on-login).</summary>
    bool TryUpdateAccountPassword(string account, string passwordHash, string passwordSalt, int iterations);

    /// <summary>
    /// The account's player language (<see cref="Fineage.Game.L10n.PlayerLocale.Default"/> when unset).
    /// Language is an account preference: every character on the account shares it, and the zone session copies it at enter.
    /// </summary>
    string GetLanguage(string account);

    /// <summary>Stores a normalized player language on the account. False when the account does not exist.</summary>
    bool TrySetLanguage(string account, string language);

    /// <summary>Last server chosen on the login server-select screen (0 when never chosen).</summary>
    int GetLastServerId(string account);

    /// <summary>Stores the last server-select choice. False when the account does not exist.</summary>
    bool TrySetLastServerId(string account, int serverId);

    /// <summary>Accumulated account playtime across characters (seconds). Zero when the account does not exist.</summary>
    long GetTotalPlaytimeSeconds(string account);

    /// <summary>Verification row and playtime for policy checks. Unverified snapshot when the account does not exist.</summary>
    AccountVerificationState GetAccountVerificationState(string account);

    /// <summary>Stores verification material for an account. Used by verification flows and integration tests.</summary>
    bool TrySetAccountVerification(
        string account,
        long? telegramUserId,
        byte[]? phoneHash,
        byte[]? phoneSalt,
        DateTimeOffset? verifiedAt,
        bool reverifyRequired);

    /// <summary>Updates playtime accumulator for tests and future session accounting.</summary>
    bool TrySetTotalPlaytimeSeconds(string account, long totalPlaytimeSeconds);

    /// <summary>Sets the economy-freeze flag (antibot admin). False when the account does not exist.</summary>
    bool TrySetAccountEconomyFrozen(string account, bool economyFrozen);

    /// <summary>Sets <c>reverify_required</c> without changing other verification fields.</summary>
    bool TrySetAccountReverifyRequired(string account, bool reverifyRequired);

    /// <summary>
    /// Every account sharing <paramref name="account"/>'s telegram id or phone hash (including the seed when it exists).
    /// </summary>
    IReadOnlyList<string> ListAccountsLinkedByVerification(string account);

    /// <summary>Account that owns <paramref name="telegramUserId"/>, when bound.</summary>
    bool TryGetAccountByTelegramUserId(long telegramUserId, out string account);

    /// <summary>Account that owns <paramref name="phoneHash"/>, when bound.</summary>
    bool TryGetAccountByPhoneHash(ReadOnlySpan<byte> phoneHash, out string account);

    /// <summary>Account whose stored salted hash matches <paramref name="normalizedPhone"/>.</summary>
    bool TryGetAccountByNormalizedPhone(string normalizedPhone, PhoneVerificationHasher hasher, out string account);

    CreateCharacterStatus TryAddCharacter(
        string account,
        string name,
        int classId,
        int race,
        int sex,
        out CharacterRecord? created,
        IReadOnlyList<StoredItem>? items = null,
        DateTimeOffset? createdAt = null,
        DateTimeOffset? now = null,
        int hairStyle = 0,
        int hairColor = 0,
        int face = 0,
        bool hasPosition = false,
        int x = 0,
        int y = 0,
        int z = 0,
        int level = 1,
        int maxHp = 0,
        int hp = 0,
        int maxMp = 0,
        int mp = 0,
        int sp = 0,
        long adena = 0,
        string title = "",
        int? maxCharacters = null);

    /// <summary>Replaces the saved bag. An empty list is a real save; it does not mean "grant the kit".</summary>
    bool TryReplaceItems(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredItem> items);

    /// <summary>Replaces the private warehouse. An empty list is an empty warehouse.</summary>
    bool TryReplaceWarehouse(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredItem> items);

    /// <summary>Replaces freight packages stored for this character.</summary>
    bool TryReplaceFreight(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredItem> items);

    /// <summary>
    /// Inserts <paramref name="entries"/> and applies every bag in <paramref name="bags"/> in one transaction.
    /// A failure leaves the ledger and every bag, warehouse, and freight hold as they were.
    /// A null list on a bag means that container is not part of this commit. An empty list clears it.
    /// </summary>
    /// <remarks>
    /// <paramref name="worldState"/> is every dirty world subsystem the same batch saw (#996): the lottery ticket, the
    /// monster race bet or the championship claim commits with the ledger rows that paid for it, or not at all. A
    /// document older than the stored one (lower revision) is skipped, never written over a newer one.
    /// </remarks>
    EconomyCommitResult CommitEconomy(
        IReadOnlyList<LedgerEntry> entries,
        IReadOnlyList<EconomyBagWrite> bags,
        IReadOnlyList<WorldStateDocument>? worldState = null,
        IReadOnlyList<EconomyPetBagWrite>? petBags = null);

    /// <summary>Every saved world subsystem document (#996). Read at zone start and by the login ban gate.</summary>
    IReadOnlyList<WorldStateDocument> LoadWorldState();

    /// <summary>One saved world subsystem document, or null when that system has never been saved.</summary>
    WorldStateDocument? LoadWorldState(string system);

    /// <summary>
    /// Inserts an empty punishment <c>world_state</c> row at revision 1 when that system has never been saved.
    /// Safe under concurrency; at most one row is written.
    /// </summary>
    void SeedEmptyPunishmentIfMissing();

    /// <summary>
    /// Writes <paramref name="document"/> and its import record in one transaction when the system has no saved
    /// document yet. False (nothing written) when it already has one: the caller decides whether that is the same
    /// import finishing or a second source of truth.
    /// </summary>
    bool TryImportWorldState(WorldStateDocument document, WorldStateImport import);

    /// <summary>Every legacy sidecar imported so far.</summary>
    IReadOnlyList<WorldStateImport> ListWorldStateImports();

    /// <summary>Writes the last world position. When <paramref name="lastAccess"/> is set and later than the stored value, updates last played.</summary>
    bool TrySavePresence(
        string account,
        int characterId,
        AccountSessionFence fence,
        int x,
        int y,
        int z,
        DateTimeOffset? lastAccess);

    /// <summary>Writes current HP/MP after zone play. Maxima are unchanged.</summary>
    bool TrySaveVitals(string account, int characterId, AccountSessionFence fence, int hp, int mp, int cp);

    /// <summary>Writes level, experience, SP, and the vitals that a level change may have raised.</summary>
    bool TrySaveProgress(string account, int characterId, AccountSessionFence fence, int level, long exp, int sp, int maxHp, int hp, int maxMp, int mp, int maxCp, int cp);

    /// <summary>Writes the class after a class transfer (Mobius setClassId / setBaseClass).</summary>
    bool TrySaveClass(string account, int characterId, AccountSessionFence fence, int classId);

    /// <summary>Writes subclass slots, the active class index, base class and noblesse (Mobius character_subclasses).</summary>
    bool TrySaveClassState(string account, int characterId, AccountSessionFence fence, CharacterClassState state);

    /// <summary>
    /// Writes the Death Penalty level (Mobius <c>characters.death_penalty_level</c>, <c>Player.java:337</c>). It
    /// outlives the session, so the zone writes it the moment a death rolls it up.
    /// </summary>
    bool TrySaveDeathPenalty(string account, int characterId, AccountSessionFence fence, int level);

    /// <summary>
    /// Writes the three henna dye slot ids (Mobius <c>character_hennas</c> / player henna array).
    /// </summary>
    bool TrySaveHenna(string account, int characterId, AccountSessionFence fence, int dye1, int dye2, int dye3);

    /// <summary>
    /// Writes karma / PK / PvP kill counters (Mobius <c>characters.karma|pkkills|pvpkills</c>).
    /// </summary>
    bool TrySaveKarmaPk(string account, int characterId, AccountSessionFence fence, int karma, int pkKills, int pvpKills);

    /// <summary>Writes aCis <c>Player.getNewbie()</c> one-time reward bits (MissQueen coupon flags).</summary>
    bool TrySaveNewbieRewardMask(string account, int characterId, AccountSessionFence fence, int mask);

    /// <summary>Replace the character's known craft recipe list ids (Mobius recipe book).</summary>
    bool TryReplaceKnownRecipes(string account, int characterId, AccountSessionFence fence, IReadOnlyList<int> recipeIds);

    /// <summary>Replace the character's friend list (Mobius character_friends relation=0).</summary>
    bool TryReplaceFriends(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredSocial> friends);

    /// <summary>Replace the character's block list + block-all flag (Mobius relation=1 / blockAll).</summary>
    bool TryReplaceBlocked(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredSocial> blocked, bool blockAll);

    /// <summary>Global character lookup by id (names are unique across accounts).</summary>
    CharacterRecord? FindByCharacterId(int characterId);

    /// <summary>Global character lookup by name (case-insensitive).</summary>
    CharacterRecord? FindByCharacterName(string name);

    /// <summary>Replaces the character's quest rows. An empty list is a real save.</summary>
    bool TryReplaceQuests(string account, int characterId, AccountSessionFence fence, IReadOnlyList<QuestSaveRow> quests);

    /// <summary>Replaces the character's hotbar (Mobius character_shortcuts). An empty list is a real save.</summary>
    bool TryReplaceShortcuts(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredShortcut> shortcuts);

    /// <summary>Replaces enabled auto-shot item ids (Mobius character_auto_shots). An empty list is a real save.</summary>
    bool TryReplaceAutoShots(string account, int characterId, AccountSessionFence fence, IReadOnlyList<int> itemIds);

    /// <summary>Replaces the character's macros (Mobius character_macroses). An empty list is a real save.</summary>
    bool TryReplaceMacros(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredMacro> macros);

    /// <summary>Replaces the character's learned skills (Mobius character_skills). An empty list is a real save.</summary>
    bool TryReplaceLearnedSkills(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredSkill> skills);

    /// <summary>Replaces active effects (Mobius character_skills_save). An empty list clears stored buffs.</summary>
    bool TryReplaceEffects(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredEffect> effects);

    bool TrySetLastAccess(string account, int characterId, DateTimeOffset when);

    bool TrySetDeleteAt(string account, int characterId, DateTimeOffset deleteAt);

    bool TryClearDeletion(string account, int characterId);

    /// <summary>Removes the character and the items stored on it. The name can be used again.</summary>
    bool TryHardDelete(string account, int characterId);

    CharacterRecord? FindById(string account, int characterId);

    CharacterRecord? FindByName(string account, string name);

    /// <summary>Creation order, after hard-deleting characters whose delete time is already in the past.</summary>
    IReadOnlyList<CharacterRecord> List(string account, DateTimeOffset now);

    IReadOnlyList<CharacterRecord> List(string account);

    /// <summary>
    /// Player cabinet reads: no delete purge, no Postgres memory reconcile, no snapshot emission.
    /// </summary>
    IReadOnlyList<CharacterRecord> ListCharactersReadOnly(string account);

    /// <summary>
    /// Player cabinet reads: same isolation guarantees as <see cref="ListCharactersReadOnly"/>.
    /// </summary>
    CharacterRecord? FindCharacterReadOnly(string account, int characterId);

    IReadOnlyList<ClanRecord> ListClans();

    ClanRecord? FindClan(int clanId);

    ClanRecord? FindClanByName(string name);

    /// <summary>Assigns a new id. Sets <see cref="CharacterRecord.ClanId"/> on every member. Leader penalties come from <paramref name="leader"/>.</summary>
    ClanRecord? InsertClan(ClanRecord draft, CharacterClanState leader);

    /// <summary>Replaces the clan row and writes <paramref name="characters"/>.</summary>
    bool UpdateClan(ClanRecord clan, IReadOnlyList<CharacterClanState> characters);

    bool DeleteClan(int clanId, IReadOnlyList<CharacterClanState> characters);

    bool TrySetCharacterClanState(CharacterClanState state);

    IReadOnlyList<CastleSave> ListCastles();

    IReadOnlyList<SiegeClanSave> ListSiegeClans();

    /// <summary>Replaces castle rows and siege registrations, and writes each clan's <see cref="ClanRecord.CastleId"/>.</summary>
    bool SaveSiege(IReadOnlyList<CastleSave> castles, IReadOnlyList<SiegeClanSave> clans, IReadOnlyDictionary<int, int> clanCastleIds);

    IReadOnlyList<ManorProductionSave> ListManorProduction();

    IReadOnlyList<ManorProcureSave> ListManorProcure();

    /// <summary>Replaces every castle manor row (Mobius <c>CastleManorManager.storeMe</c>).</summary>
    bool SaveManor(IReadOnlyList<ManorProductionSave> production, IReadOnlyList<ManorProcureSave> procure);

    /// <summary>Stores a crest blob and returns its new id (Mobius <c>CrestTable.createCrest</c>).</summary>
    CrestSave? InsertCrest(int kind, byte[] data);

    CrestSave? FindCrest(int crestId);

    IReadOnlyList<CrestSave> ListCrests();

    bool DeleteCrest(int crestId);

    IReadOnlyList<ClanHallSave> ListClanHalls();

    bool SaveClanHalls(IReadOnlyList<ClanHallSave> halls);

    IReadOnlyList<SiegableClanHallSave> ListSiegableClanHalls();

    bool SaveSiegableClanHalls(IReadOnlyList<SiegableClanHallSave> halls);

    /// <summary>
    /// Every character on every account, ordered by id, deleted-pending rows included: the startup state audit
    /// (#984) reads all saved bags at once to check them against the data catalogs and the replayed ledger.
    /// </summary>
    IReadOnlyList<CharacterRecord> ListAllCharacters();

    /// <summary>
    /// Just the saved character ids, ordered. The ledger closure of a deleted owner (#984) needs to know which
    /// containers the store still has without materializing every bag.
    /// </summary>
    IReadOnlyList<int> ListCharacterIds();

    /// <summary>Just the stored pet control object ids, ordered (see <see cref="ListCharacterIds"/>).</summary>
    IReadOnlyList<int> ListPetIds();

    /// <summary>
    /// Pending character deletes, oldest first, from the <c>character_deleted</c> outbox (#1181). Only queued events are
    /// read — never every stored owner — and the zone drains this on a slow stage and at boot.
    /// </summary>
    IReadOnlyList<CharacterDeletedEvent> ListCharacterDeletedEvents();

    /// <summary>
    /// Writes the closing ledger rows the caller hands over and marks the events handled, in one transaction.
    /// <paramref name="entries"/> is what the journal handed to the caller (<c>ILedgerJournal.CommitThrough</c>), so the
    /// store never writes the ledger beside the journal. A crash before the commit leaves the events queued and no row
    /// written, so the replay writes the same rows again; a replay of already-closed events is impossible, because the
    /// event and its rows commit together.
    /// </summary>
    int CommitCharacterDeletedClosures(
        IReadOnlyList<Fineage.Game.Economy.LedgerEntry> entries,
        IReadOnlyList<CharacterDeletedEvent> events);

    /// <summary>
    /// Captures the account session lease with a monotonic fencing generation. Handoff tickets use
    /// <see cref="AccountSessionLeaseCaptureMode.HandoffTicket"/>; contention tests use
    /// <see cref="AccountSessionLeaseCaptureMode.Exclusive"/>.
    /// </summary>
    AccountSessionLeaseAcquireStatus TryAcquireAccountSessionLease(
        string account,
        int characterId,
        string zoneId,
        Guid sessionId,
        AccountSessionLeaseCaptureMode mode,
        out AccountSessionFence fence);

    /// <summary>Refreshes the lease while the session lives. False when the fence is stale.</summary>
    bool TryRefreshAccountSessionLease(string account, AccountSessionFence fence);

    /// <summary>
    /// Classifies a bag's session fence before <see cref="CommitEconomy"/> without per-bag Postgres refresh.
    /// Postgres uses the in-memory lease mirror; durable enforcement stays in <see cref="CommitEconomy"/>.
    /// </summary>
    AccountSessionFencePersistResult ResolveEconomyOwnerBagFence(
        string account,
        int characterId,
        AccountSessionFence captured,
        bool logoutOfflineWhenStale) =>
        AccountSessionFenceForPersist.ResolveEconomyOwnerBag(
            this, account, characterId, captured, logoutOfflineWhenStale);

    /// <summary>
    /// The account session fence when a lease exists and is bound to <paramref name="characterId"/>; false when the
    /// character is not the leased one.
    /// </summary>
    bool TryGetActiveSessionFence(string account, int characterId, out AccountSessionFence fence);

    /// <summary>Drops the lease on leave when the fence still matches.</summary>
    bool TryReleaseAccountSessionLease(string account, int characterId, AccountSessionFence fence);

    /// <summary>
    /// Whether a live session currently holds the character: its lease exists and has not run past
    /// <see cref="CharacterSessionLease.LengthMs"/>. The store compares against its own clock (Postgres against the
    /// database clock), so a caller-side clock cannot decide this.
    /// </summary>
    bool IsCharacterInSession(int characterId);

    /// <summary>
    /// Drops every lease for the given zone ids. A zone calls this once at start with its own id: after a restart it
    /// holds nobody in the world, so any lease in its name is a leftover of the process that died.
    /// </summary>
    int ReleaseSessionLeases(IReadOnlyList<string> zoneIds);
    /// <summary>Every stored pet row, ordered by control object id (startup state audit, #984).</summary>
    IReadOnlyList<StoredPet> ListAllPets();

    /// <summary>The pet behind a collar (Mobius <c>Pet.restore</c> by control item object id), or null for a new pet.</summary>
    StoredPet? FindPet(int controlObjectId);

    /// <summary>
    /// Inserts or updates pet vitals and metadata (Mobius <c>Pet.storeMe</c> without touching the bag).
    /// Pet <see cref="StoredPet.Items"/> are written only through <see cref="CommitEconomy"/>.
    /// </summary>
    bool SavePet(StoredPet pet);

    /// <summary>Deletes the pet row (Mobius <c>destroyControlItem</c> / decayed corpse).</summary>
    bool DeletePet(int controlObjectId);

    /// <summary>
    /// Mobius <c>PetNameTable.doesPetNameExist</c>: another pet of the same npc already uses <paramref name="name"/>
    /// (excluding <paramref name="exceptControlObjectId"/>).
    /// </summary>
    bool PetNameExists(string name, int npcId, int exceptControlObjectId);

    /// <summary>Writes the character title (Mobius <c>RequestGiveNickName</c> / <c>setTitle</c>).</summary>
    bool TrySetCharacterTitle(string account, int characterId, AccountSessionFence fence, string title);

    /// <summary>Next couple id this store will assign (Mobius <c>CoupleManager</c> sequence).</summary>
    int NextWeddingCoupleId { get; }

    /// <summary>All couples (Mobius <c>mods_wedding</c>).</summary>
    IReadOnlyList<WeddingCoupleRecord> ListWeddingCouples();

    /// <summary>Replaces the couple table and next id (Mobius <c>CoupleManager</c> persistence).</summary>
    bool SaveWeddingCouples(IReadOnlyList<WeddingCoupleRecord> couples, int nextCoupleId);

    /// <summary>Removes couples that reference a deleted character (Mobius <c>GameClient</c> cleanup).</summary>
    bool PurgeWeddingCouplesForCharacter(int characterId);

    /// <summary>Mobius <c>cursed_weapons</c> table: active Zariche / Akamanah blades.</summary>
    IReadOnlyList<CursedWeaponRecord> ListCursedWeapons();

    /// <summary>Replaces persisted cursed weapon rows (one row per blade id).</summary>
    bool SaveCursedWeapons(IReadOnlyList<CursedWeaponRecord> rows);

    /// <summary>
    /// Inserts an opaque Login→Zone handoff ticket (SEC-3). Only the SHA-256 hash is stored; the plaintext
    /// <paramref name="token"/> is returned to the client once via <see cref="HandoffTicket"/>.
    /// </summary>
    HandoffTicket IssueZoneTicket(CharacterRecord character, string token, DateTimeOffset now, string zoneId);

    /// <summary>
    /// Atomically consumes a ticket when <paramref name="token"/>, <paramref name="account"/>, and
    /// <paramref name="zoneId"/> match an unexpired row. Wrong account or zone does not mark the ticket consumed.
    /// </summary>
    ZoneTicketConsumeStatus TryConsumeZoneTicket(
        string token,
        string account,
        string zoneId,
        DateTimeOffset now,
        out ConsumedZoneTicket? consumed);

    /// <summary>
    /// Creates or replaces the active device token row for <paramref name="deviceId"/>.
    /// <paramref name="tokenHash"/> is the HMAC digest; plaintext tokens never reach the store.
    /// </summary>
    bool UpsertDeviceToken(
        string account,
        string deviceId,
        string? deviceName,
        byte[] tokenHash,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        DeviceTokenScope scope);

    /// <summary>
    /// Rotates the device token when <paramref name="presentedHash"/> matches the stored hash.
    /// A match on <c>previous_token_hash</c> revokes the device and returns <see cref="DeviceTokenRotateStatus.ReplayRevoked"/>.
    /// </summary>
    DeviceTokenRotateStatus TryRotateDeviceToken(
        string account,
        string deviceId,
        byte[] presentedHash,
        byte[] newHash,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        out DateTimeOffset expiresAtUtc);

    bool RevokeDeviceToken(string account, string deviceId, DateTimeOffset now);

    int RevokeAllDeviceTokens(string account, DateTimeOffset now);

    /// <summary>
    /// Read-only validation for cabinet / web logout. Matches active <see cref="DeviceTokenScope.Web"/> rows only.
    /// </summary>
    DeviceTokenValidateStatus TryValidateWebDeviceToken(
        string deviceId,
        byte[] presentedHash,
        DateTimeOffset now,
        out string account);
}
