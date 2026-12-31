using System.Linq;
using System.Text;
using System.Text.Json;
using Fineage.Game.Economy;
using Fineage.Game.Punishment;
using Fineage.Game.Quests;
using Npgsql;

namespace Fineage.Accounts;

/// <summary>
/// PostgreSQL-backed <see cref="IAccountStore"/>. In-process mutations reuse
/// <see cref="MemoryAccountStore"/>; normalized character/item/quest tables are the
/// durable character-domain source of truth. <c>store_snapshot</c> remains a backup export.
/// </summary>
public sealed partial class PostgresAccountStore
{
    public int NextItemObjectId => _inner.NextItemObjectId;

    /// <summary>
    /// Atomic block reservation on the shared <c>store_meta.next_item_object_id</c> row (row lock serialises login and
    /// every zone). The local memory counter is raised past the block so snapshot counters never rewind it.
    /// </summary>
    public int ReserveItemObjectIds(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        using (EnterPersist())
        {
            using var conn = OpenPgConnection();
            using var tx = conn.BeginTransaction();
            long first = NormalizedStoreMeta.ReserveItemObjectIds(conn, tx, _inner.NextItemObjectId, count);
            tx.Commit();
            ConcurrencyTestHooks.ReserveAfterSqlCommitBeforeMemorySync?.Invoke();
            if (first + count > int.MaxValue)
                throw new InvalidOperationException($"item object id space exhausted (reserved {first}+{count}).");
            _inner.SyncAllocationCounters(0, 0, first + count);
            return (int)first;
        }
    }

    public bool AccountExists(string account)
    {
        using var conn = OpenReadConnection();
        return NormalizedStoreReader.TryLoadAccount(conn, account) != null;
    }

    public AddAccountStatus TryAddAccount(string name, string passwordHash, string passwordSalt, int iterations, string? email)
    {
        if (AccountExists(name))
            return AddAccountStatus.NameTaken;

        var status = _inner.TryAddAccount(name, passwordHash, passwordSalt, iterations, email);
        if (status != AddAccountStatus.Created)
            return status;

        // Memory + snapshot JSON are not enough: characters.account FKs this row.
        string account = name.Trim();
        object? canonicalEmail = string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();
        using (EnterPersist())
        {
            using var conn = OpenPgConnection();
            using var tx = conn.BeginTransaction();
            NormalizedStoreWriter.UpsertAccountRow(
                conn, tx, account, canonicalEmail, passwordHash, passwordSalt, iterations);
            tx.Commit();
        }

        return status;
    }

    public bool TryGetCredentialByEmail(string email, out AccountCredential credential)
    {
        using var conn = OpenReadConnection();
        var row = NormalizedStoreReader.TryLoadAccountByEmail(conn, email);
        if (row is not { } loaded)
        {
            credential = new AccountCredential("", "", "", 0);
            return false;
        }

        credential = new AccountCredential(loaded.Name, loaded.PasswordHash, loaded.PasswordSalt, loaded.Iterations);
        return true;
    }

    public bool TryGetCredential(string account, out AccountCredential credential)
    {
        using var conn = OpenReadConnection();
        var row = NormalizedStoreReader.TryLoadAccount(conn, account);
        if (row is not { } loaded)
        {
            credential = new AccountCredential("", "", "", 0);
            return false;
        }

        credential = new AccountCredential(loaded.Name, loaded.PasswordHash, loaded.PasswordSalt, loaded.Iterations);
        return true;
    }

    public CreateCharacterStatus TryAddCharacter(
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
        int? maxCharacters = null)
    {
        created = null;
        DateTimeOffset clock = now ?? DateTimeOffset.UtcNow;
        using (EnterPersist())
        {
            bool previousEmit = _inner.EmitSnapshots;
            _inner.EmitSnapshots = false;
            try
            {
                PurgeExpiredCharactersFromSql(account, clock);
                ReconcileAccountInnerAgainstSql(account);

                CreateCharacterStatus status = _inner.TryAddCharacter(
                    account, name, classId, race, sex, out created, items, createdAt, now: null,
                    hairStyle, hairColor, face, hasPosition, x, y, z, level, maxHp, hp, maxMp, mp, sp, adena, title,
                    maxCharacters);
                if (status != CreateCharacterStatus.Ok || created == null)
                    return status;

                int createdId = created.Id;
                ConcurrencyTestHooks.TryAddCharacterAfterMemoryBeforeSqlCommit?.Invoke();
                try
                {
                    using var conn = OpenPgConnection();
                    using var tx = conn.BeginTransaction();
                    NormalizedStoreWriter.UpsertCharacterRecord(conn, tx, created);
                    var (nextCharacterId, nextClanId, nextItemObjectId) = _inner.AllocationCounters();
                    NormalizedStoreMeta.WriteAllocationCounters(
                        conn,
                        tx,
                        new NormalizedStoreMeta.AllocationCounters(nextCharacterId, nextClanId, nextItemObjectId));
                    tx.Commit();
                }
                catch (PostgresException ex) when (IsUniqueNameViolation(ex))
                {
                    _inner.EvictCharacter(account, createdId);
                    created = null;
                    return CreateCharacterStatus.NameTaken;
                }
                catch
                {
                    _inner.EvictCharacter(account, createdId);
                    created = null;
                    throw;
                }

                WriteSnapshotBackup(_inner.ExportSnapshot());
                return CreateCharacterStatus.Ok;
            }
            finally
            {
                _inner.EmitSnapshots = previousEmit;
            }
        }
    }

    public bool TryReplaceItems(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredItem> items) =>
        TryReplaceItemContainerDurable(account, characterId, fence, items, _inner.TryPrepareReplaceItems,
            MemoryAccountStore.PreparedItemContainerKind.Inventory);

    public bool TryReplaceWarehouse(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredItem> items) =>
        TryReplaceItemContainerDurable(account, characterId, fence, items, _inner.TryPrepareReplaceWarehouse,
            MemoryAccountStore.PreparedItemContainerKind.Warehouse);

    public bool TryReplaceFreight(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredItem> items) =>
        TryReplaceItemContainerDurable(account, characterId, fence, items, _inner.TryPrepareReplaceFreight,
            MemoryAccountStore.PreparedItemContainerKind.Freight);

    bool TryReplaceItemContainerDurable(
        string account,
        int characterId,
        AccountSessionFence fence,
        IReadOnlyList<StoredItem> items,
        TryPrepareItemContainer prepare,
        MemoryAccountStore.PreparedItemContainerKind kind)
    {
        using (EnterPersist())
        {
            if (!prepare(account, characterId, fence, items, out var prepared))
                return false;

            IReadOnlyList<StoredItem> sqlItems = _inner.MaterializePreparedItems(prepared);

            using var conn = OpenPgConnection();
            using var tx = conn.BeginTransaction();
            if (!NormalizedStoreWriter.TryBeginCharacterWrite(conn, tx, characterId, prepared.Fence))
                return false;
            EnsureCharacterRow(conn, account, characterId, tx);
            switch (kind)
            {
                case MemoryAccountStore.PreparedItemContainerKind.Inventory:
                    NormalizedStoreWriter.ReplaceInventory(conn, tx, characterId, sqlItems);
                    break;
                case MemoryAccountStore.PreparedItemContainerKind.Warehouse:
                    NormalizedStoreWriter.ReplaceWarehouse(conn, tx, characterId, sqlItems);
                    break;
                case MemoryAccountStore.PreparedItemContainerKind.Freight:
                    NormalizedStoreWriter.ReplaceFreight(conn, tx, characterId, sqlItems);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
            }

            if (prepared.ItemObjectIdCounterAdvanced)
            {
                NormalizedStoreMeta.WriteAllocationCounters(
                    conn,
                    tx,
                    new NormalizedStoreMeta.AllocationCounters(
                        prepared.NextCharacterId,
                        prepared.NextClanId,
                        prepared.NextItemObjectId));
            }

            tx.Commit();
            ConcurrencyTestHooks.ReplaceAfterSqlCommitBeforeApply?.Invoke();
            if (!_inner.TryApplyPreparedItemContainer(account, characterId, prepared, kind, emitSnapshot: false))
            {
                throw new InvalidOperationException(
                    $"durable item replace for character {characterId} committed in SQL but memory apply was rejected " +
                    "(session fence must remain stable while the persist gate is held)");
            }

            return true;
        }
    }

    delegate bool TryPrepareItemContainer(
        string account,
        int characterId,
        AccountSessionFence fence,
        IReadOnlyList<StoredItem> items,
        out MemoryAccountStore.PreparedItemContainerReplace prepared);

    public EconomyCommitResult CommitEconomy(
        IReadOnlyList<LedgerEntry> entries,
        IReadOnlyList<EconomyBagWrite> bags,
        IReadOnlyList<WorldStateDocument>? worldState = null,
        IReadOnlyList<EconomyPetBagWrite>? petBags = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(bags);
        worldState ??= [];
        petBags ??= [];
        foreach (var document in worldState)
            document.Validate();
        if (entries.Count == 0 && bags.Count == 0 && worldState.Count == 0 && petBags.Count == 0)
            return EconomyCommitResult.Ok;

        // Lock characters in a stable order so parallel economy commits cannot deadlock on row locks (#1581).
        IReadOnlyList<EconomyBagWrite> orderedBags = bags.Count <= 1
            ? bags
            : bags.OrderBy(static b => b.CharacterId, Comparer<int>.Default).ToList();

        // One connection and one transaction: the ledger insert and every item replace commit together.
        // The in-memory store is not touched here. FindById reads character_items, so a rollback leaves both views.
        // This write does not take _persistGate. Logout snapshot writers queue on that gate; the simulation
        // thread's economy commit must not sit behind them. Postgres row locks order two writers of one character.
        using var conn = OpenPgConnection();
        using var tx = conn.BeginTransaction();
        var leaseTouches = new List<(string Account, int CharacterId, AccountSessionFence Fence)>(orderedBags.Count);
        var superseded = new List<int>();
        foreach (var bag in orderedBags)
        {
            bool touches = bag.Inventory != null || bag.Warehouse != null || bag.Freight != null;
            if (!touches)
                continue;
            if (!bag.SessionFence.IsValid)
            {
                // Evicted-session economy (#1581): write without a fence even when a new handoff lease is already active.
                if (!NormalizedStoreWriter.TryBeginCharacterWrite(conn, tx, bag.CharacterId, bag.SessionFence))
                {
                    superseded.Add(bag.CharacterId);
                    continue;
                }

                continue;
            }

            if (!NormalizedStoreWriter.TryBeginCharacterWrite(conn, tx, bag.CharacterId, bag.SessionFence))
            {
                superseded.Add(bag.CharacterId);
                continue;
            }

            leaseTouches.Add((bag.Account, bag.CharacterId, bag.SessionFence));
        }

        if (superseded.Count > 0)
        {
            tx.Rollback();
            throw new EconomyFenceSupersededException(superseded);
        }

        long leaseRefreshStart = System.Diagnostics.Stopwatch.GetTimestamp();
        _ = NormalizedStoreWriter.RefreshAccountSessionLeasesBatch(conn, tx, leaseTouches);
        Fineage.Protocol.Telemetry.FineageTelemetry.PersistWriteMilliseconds.Record(
            System.Diagnostics.Stopwatch.GetElapsedTime(leaseRefreshStart).TotalMilliseconds,
            new KeyValuePair<string, object?>("kind", "economy_lease_refresh"));

        if (entries.Count > 0)
            PostgresLedgerJournal.Write(conn, tx, entries);
        foreach (var bag in orderedBags)
        {
            if (bag.Inventory != null)
            {
                CharacterInventory.Validate(bag.Inventory);
                NormalizedStoreWriter.ReplaceInventory(conn, tx, bag.CharacterId, bag.Inventory);
            }

            if (bag.Warehouse != null)
            {
                CharacterInventory.Validate(bag.Warehouse);
                NormalizedStoreWriter.ReplaceWarehouse(conn, tx, bag.CharacterId, bag.Warehouse);
            }

            if (bag.Freight != null)
            {
                CharacterInventory.Validate(bag.Freight);
                NormalizedStoreWriter.ReplaceFreight(conn, tx, bag.CharacterId, bag.Freight);
            }
        }

        foreach (var pet in petBags)
        {
            if (pet.DeletePetRow)
            {
                if (!NormalizedStoreWriter.TryBeginCharacterWrite(conn, tx, pet.OwnerCharacterId, pet.SessionFence))
                {
                    throw new InvalidOperationException(
                        $"session fence rejected economy pet delete control={pet.ControlObjectId} owner={pet.OwnerCharacterId} account={pet.Account}");
                }

                NormalizedStoreWriter.DeletePetRow(conn, tx, pet.ControlObjectId);
                continue;
            }

            StoredPet? row = pet.UpsertRow;
            if (row == null && pet.Items != null)
            {
                throw new InvalidOperationException(
                    $"economy pet bag control={pet.ControlObjectId} missing {nameof(EconomyPetBagWrite.UpsertRow)}");
            }

            if (row == null)
                continue;
            if (!NormalizedStoreWriter.TryBeginCharacterWrite(conn, tx, pet.OwnerCharacterId, pet.SessionFence))
            {
                throw new InvalidOperationException(
                    $"session fence rejected economy pet bag control={pet.ControlObjectId} owner={pet.OwnerCharacterId} account={pet.Account}");
            }

            pet.EconomyInsertedNewRow = NormalizedStoreWriter.UpsertPetFromEconomy(conn, tx, row, pet.ReplaceFullPetRow);
        }

        // #996: the world subsystems this batch changed (a lottery ticket, a race bet) commit with the ledger rows.
        if (worldState.Count > 0)
            WriteWorldState(conn, tx, worldState);
        tx.Commit();
        return EconomyCommitResult.Ok;
    }

    public bool TrySavePresence(
        string account,
        int characterId,
        AccountSessionFence fence,
        int x,
        int y,
        int z,
        DateTimeOffset? lastAccess) =>
        RunSilent(
            () => _inner.TrySavePresence(account, characterId, fence, x, y, z, lastAccess),
            conn => NormalizedStoreWriter.UpdatePresence(conn, characterId, fence, x, y, z, lastAccess));

    public bool TrySaveVitals(string account, int characterId, AccountSessionFence fence, int hp, int mp, int cp) =>
        RunSilent(
            () => _inner.TrySaveVitals(account, characterId, fence, hp, mp, cp),
            conn => NormalizedStoreWriter.UpdateVitals(conn, characterId, fence, hp, mp, cp));

    public bool TrySaveProgress(string account, int characterId, AccountSessionFence fence, int level, long exp, int sp, int maxHp, int hp, int maxMp, int mp, int maxCp, int cp) =>
        RunSilent(
            () => _inner.TrySaveProgress(account, characterId, fence, level, exp, sp, maxHp, hp, maxMp, mp, maxCp, cp),
            conn => NormalizedStoreWriter.UpdateProgress(conn, characterId, fence, level, exp, sp, maxHp, hp, maxMp, mp, maxCp, cp));

    public bool TrySaveClass(string account, int characterId, AccountSessionFence fence, int classId) =>
        RunSilent(
            () => _inner.TrySaveClass(account, characterId, fence, classId),
            conn => NormalizedStoreWriter.UpdateClass(conn, characterId, fence, classId));

    public bool TrySaveDeathPenalty(string account, int characterId, AccountSessionFence fence, int level) =>
        RunSilent(
            () => _inner.TrySaveDeathPenalty(account, characterId, fence, level),
            conn => NormalizedStoreWriter.UpdateDeathPenalty(conn, characterId, fence, level));

    public bool TrySaveClassState(string account, int characterId, AccountSessionFence fence, CharacterClassState state) =>
        RunSilent(
            () => _inner.TrySaveClassState(account, characterId, fence, state),
            conn => NormalizedStoreWriter.UpsertClassState(conn, null, characterId, fence, state));

    public bool TrySaveHenna(string account, int characterId, AccountSessionFence fence, int dye1, int dye2, int dye3) =>
        RunSilent(
            () => _inner.TrySaveHenna(account, characterId, fence, dye1, dye2, dye3),
            conn => NormalizedStoreWriter.UpdateHenna(conn, characterId, fence, dye1, dye2, dye3));

    public bool TrySaveKarmaPk(string account, int characterId, AccountSessionFence fence, int karma, int pkKills, int pvpKills) =>
        RunSilent(
            () => _inner.TrySaveKarmaPk(account, characterId, fence, karma, pkKills, pvpKills),
            conn => NormalizedStoreWriter.UpdateKarmaPk(conn, characterId, fence, karma, pkKills, pvpKills));

    public bool TryReplaceQuests(string account, int characterId, AccountSessionFence fence, IReadOnlyList<QuestSaveRow> quests) =>
        RunSilent(
            () => _inner.TryReplaceQuests(account, characterId, fence, quests),
            conn => ReplaceChildRows(conn, account, characterId, fence, (c, t, id) => NormalizedStoreWriter.ReplaceQuests(c, t, id, quests)));

    public bool TryReplaceLearnedSkills(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredSkill> skills) =>
        RunSilent(
            () => _inner.TryReplaceLearnedSkills(account, characterId, fence, skills),
            conn => ReplaceChildRows(conn, account, characterId, fence, (c, t, id) => NormalizedStoreWriter.ReplaceLearnedSkills(c, t, id, skills)));

    public bool TryReplaceEffects(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredEffect> effects) =>
        RunSilent(
            () => _inner.TryReplaceEffects(account, characterId, fence, effects),
            conn => ReplaceChildRows(conn, account, characterId, fence, (c, t, id) => NormalizedStoreWriter.ReplaceEffects(c, t, id, effects)));

    public bool TryReplaceKnownRecipes(string account, int characterId, AccountSessionFence fence, IReadOnlyList<int> recipeIds) =>
        RunSilent(
            () => _inner.TryReplaceKnownRecipes(account, characterId, fence, recipeIds),
            conn => ReplaceChildRows(conn, account, characterId, fence, (c, t, id) => NormalizedStoreWriter.ReplaceKnownRecipes(c, t, id, recipeIds)));

    public bool TryReplaceFriends(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredSocial> friends) =>
        RunSilent(
            () => _inner.TryReplaceFriends(account, characterId, fence, friends),
            conn => ReplaceChildRows(conn, account, characterId, fence, (c, t, id) => NormalizedStoreWriter.ReplaceFriends(c, t, id, friends)));

    public bool TryReplaceBlocked(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredSocial> blocked, bool blockAll) =>
        RunSilent(
            () => _inner.TryReplaceBlocked(account, characterId, fence, blocked, blockAll),
            conn => ReplaceChildRows(conn, account, characterId, fence, (c, t, id) => NormalizedStoreWriter.ReplaceBlocked(c, t, id, blocked, blockAll)));

    bool ReplaceChildRows(
        NpgsqlConnection conn,
        string account,
        int characterId,
        AccountSessionFence fence,
        Action<NpgsqlConnection, NpgsqlTransaction, int> write)
    {
        using var tx = conn.BeginTransaction();
        if (!NormalizedStoreWriter.TryBeginCharacterWrite(conn, tx, characterId, fence))
            return false;
        EnsureCharacterRow(conn, account, characterId, tx);
        write(conn, tx, characterId);
        tx.Commit();
        return true;
    }

    /// <summary>
    /// Every character as the normalized tables hold it. <see cref="CommitEconomy"/> writes only those tables, so the
    /// in-memory snapshot's containers go stale as soon as the zone commits; reading them made the startup audit and
    /// the economy reconcile report the pre-commit bags (#955).
    /// <para>
    /// The <c>characters</c> table is the enumeration, never <c>store_snapshot</c>: a character deleted anywhere is gone
    /// from SQL, so a stale backup JSON can no longer resurrect it as a ghost and fail the load with
    /// "in the account snapshot but not in the characters table".
    /// </para>
    /// </summary>
    public IReadOnlyList<CharacterRecord> ListAllCharacters()
    {
        using var conn = OpenPgConnection();
        var stubs = NormalizedStoreReader.ListAllCharacterStubs(conn);
        var records = new List<CharacterRecord>(stubs.Count);
        foreach (var stub in stubs)
            records.Add(LoadNormalized(conn, stub));
        return records;
    }

    /// <inheritdoc />
    public IReadOnlyList<int> ListCharacterIds()
    {
        using var conn = OpenPgConnection();
        return NormalizedStoreReader.ListAllCharacterStubs(conn).Select(stub => stub.Id).ToList();
    }

    /// <inheritdoc />
    public IReadOnlyList<int> ListPetIds()
    {
        using var conn = OpenReadConnection();
        return NormalizedStoreWriter.LoadAllPetIds(conn);
    }

    CharacterRecord LoadNormalized(NpgsqlConnection conn, NormalizedStoreReader.CharacterRef stub)
    {
        var record = NormalizedStoreReader.TryLoadById(conn, stub.Account, stub.Id)
            ?? throw new InvalidOperationException(
                $"character {stub.Id} (account {stub.Account}) was enumerated from the characters table but could not be loaded");
        Hydrate(conn, record);
        return record;
    }

    /// <summary>The normalized row, for the same reason as <see cref="ListAllCharacters"/>.</summary>
    public CharacterRecord? FindByCharacterId(int characterId)
    {
        if (characterId < 1)
            return null;
        using var conn = OpenPgConnection();
        var record = NormalizedStoreReader.TryLoadById(conn, characterId);
        if (record == null)
            return null;
        Hydrate(conn, record);
        return record;
    }

    public CharacterRecord? FindByCharacterName(string name) =>
        _inner.FindByCharacterName(name);

    public bool TryReplaceShortcuts(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredShortcut> shortcuts) =>
        RunSilent(
            () => _inner.TryReplaceShortcuts(account, characterId, fence, shortcuts),
            conn => ReplaceChildRows(conn, account, characterId, fence, (c, t, id) => NormalizedStoreWriter.ReplaceShortcuts(c, t, id, shortcuts)));

    public bool TryReplaceMacros(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredMacro> macros) =>
        RunSilent(
            () => _inner.TryReplaceMacros(account, characterId, fence, macros),
            conn => ReplaceChildRows(conn, account, characterId, fence, (c, t, id) => NormalizedStoreWriter.ReplaceMacros(c, t, id, macros)));

    public bool TrySetLastAccess(string account, int characterId, DateTimeOffset when) =>
        _inner.TrySetLastAccess(account, characterId, when);

    public bool TrySetDeleteAt(string account, int characterId, DateTimeOffset deleteAt) =>
        RunSilent(
            () => _inner.TrySetDeleteAt(account, characterId, deleteAt),
            conn =>
            {
                using var tx = conn.BeginTransaction();
                if (!NormalizedStoreWriter.SetCharacterDeleteAt(conn, tx, account, characterId, deleteAt))
                    throw new InvalidOperationException(
                        $"Character {characterId} for account '{account}' is missing from normalized characters.");
                tx.Commit();
                return true;
            });

    public bool TryClearDeletion(string account, int characterId) =>
        RunSilent(
            () => _inner.TryClearDeletion(account, characterId),
            conn =>
            {
                using var tx = conn.BeginTransaction();
                if (!NormalizedStoreWriter.SetCharacterDeleteAt(conn, tx, account, characterId, deleteAt: null))
                    throw new InvalidOperationException(
                        $"Character {characterId} for account '{account}' is missing from normalized characters.");
                tx.Commit();
                return true;
            });

    /// <summary>
    /// Deletes the character and its rows, updates the backup snapshot through the same path as every other write, and
    /// records the delete in the <c>character_deleted</c> outbox in the same transaction.
    /// <para>
    /// This used to run under <c>RunSilent</c>, which suppresses <c>AfterSaveSnapshot</c>: the SQL rows went away while
    /// <c>store_snapshot</c> kept the character, so the next boot resurrected it in memory and the first
    /// <c>ListAllCharacters</c> / enter-world hit "in the account snapshot but not in the characters table".
    /// </para>
    /// <para>
    /// A character in a live session is refused here (the lease is read inside the delete transaction), because Mobius
    /// deletes a character that is offline: the delete runs from the character selection screen, and a session that is
    /// still attached — or whose zone has not finished the logout — would keep writing rows the delete just removed.
    /// </para>
    /// <para>
    /// No ledger rows are written here: the auditable ledger has exactly one writer, the zone, and a login process must
    /// not become a second one. The outbox row is the hand-off; the zone posts the closing move and marks the event
    /// handled in the same transaction that writes the move, so nothing is lost when the zone restarts first.
    /// </para>
    /// </summary>
    public bool TryHardDelete(string account, int characterId)
    {
        bool previous = _inner.EmitSnapshots;
        _inner.EmitSnapshots = false;
        try
        {
            using (EnterPersist())
            {
                using var conn = OpenPgConnection();
                using var tx = conn.BeginTransaction();
                CharacterRecord? sqlRow = NormalizedStoreReader.TryLoadByIdForUpdate(conn, tx, account, characterId);
                if (sqlRow == null)
                {
                    tx.Rollback();
                    _inner.EvictCharacter(account, characterId);
                    return false;
                }

                if (sqlRow.ClanId != 0)
                    _ = NormalizedStoreReader.TryLoadClanForUpdate(conn, tx, sqlRow.ClanId);

                if (sqlRow.ClanId != 0
                    || NormalizedStoreReader.IsCharacterListedInAnyClan(conn, tx, characterId))
                {
                    tx.Rollback();
                    return false;
                }

                if (NormalizedStoreWriter.IsCharacterInSession(conn, tx, characterId))
                {
                    tx.Rollback();
                    FineageLogging.Write("accounts", "warning", "character_delete_refused_in_session",
                        ("account", account), ("character", characterId));
                    return false;
                }

                NormalizedStoreWriter.PurgeWeddingCouplesForCharacter(conn, tx, characterId);
                NormalizedStoreWriter.DeleteCharacter(conn, tx, characterId);
                // The outbox row goes in with the delete: a delete can never be forgotten by the zone.
                NormalizedStoreWriter.EnqueueCharacterDeleted(conn, tx, characterId);
                tx.Commit();
                _inner.EvictCharacter(account, characterId);
            }

            if (!_zoneRuntime)
                WriteSnapshotBackup(_inner.ExportSnapshot());
            return true;
        }
        finally
        {
            _inner.EmitSnapshots = previous;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<CharacterDeletedEvent> ListCharacterDeletedEvents()
    {
        using var conn = OpenReadConnection();
        return NormalizedStoreWriter.LoadCharacterDeletedEvents(conn);
    }

    /// <inheritdoc />
    public int CommitCharacterDeletedClosures(
        IReadOnlyList<LedgerEntry> entries,
        IReadOnlyList<CharacterDeletedEvent> events)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count == 0)
            return 0;
        using (EnterPersist())
        {
            using var conn = OpenPgConnection();
            using var tx = conn.BeginTransaction();
            int marked = NormalizedStoreWriter.CommitCharacterDeletedClosures(conn, tx, entries, events);
            tx.Commit();
            return marked;
        }
    }

    /// <inheritdoc />
    public AccountSessionLeaseAcquireStatus TryAcquireAccountSessionLease(
          string account,
          int characterId,
          string zoneId,
          Guid sessionId,
          AccountSessionLeaseCaptureMode mode,
          out AccountSessionFence fence)
    {
        using (EnterPersist())
        {
            using var conn = OpenPgConnection();
            using var tx = conn.BeginTransaction();
            long nowUnixMs = NormalizedStoreWriter.ReadDatabaseUnixMs(conn, tx);
            var status = NormalizedStoreWriter.TryAcquireAccountSessionLease(
                conn, tx, account, characterId, zoneId, sessionId, mode, nowUnixMs, out fence);
            tx.Commit();
            if (status == AccountSessionLeaseAcquireStatus.Acquired)
                _inner.MirrorAccountSessionLease(account, characterId, zoneId, fence, nowUnixMs);
            return status;
        }
    }

    /// <inheritdoc />
    public bool TryGetActiveSessionFence(string account, int characterId, out AccountSessionFence fence) =>
        _inner.TryGetActiveSessionFence(account, characterId, out fence);

    /// <inheritdoc />
    public bool TryRefreshAccountSessionLease(string account, AccountSessionFence fence)
    {
        using (EnterPersist())
        {
            using var conn = OpenPgConnection();
            bool refreshed = NormalizedStoreWriter.TryRefreshAccountSessionLease(conn, account, fence);
            if (!refreshed)
                return false;
            int characterId = ResolveCharacterIdForLease(account, fence);
            if (characterId <= 0)
                return false;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            return AccountSessionLeaseMirror.TryApplyDurableConfirmation(_inner, account, characterId, fence, now);
        }
    }

    int ResolveCharacterIdForLease(string account, AccountSessionFence fence)
    {
        using var conn = OpenReadConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT character_id
            FROM account_session_leases
            WHERE lower(account_id) = lower(@account)
              AND session_id = @session_id
              AND generation = @generation
            """;
        cmd.Parameters.AddWithValue("account", AccountLoginNames.Require(account));
        cmd.Parameters.AddWithValue("session_id", fence.SessionId);
        cmd.Parameters.AddWithValue("generation", fence.Generation);
        object? scalar = cmd.ExecuteScalar();
        return scalar == null || scalar is DBNull ? 0 : Convert.ToInt32(scalar);
    }

    /// <inheritdoc />
    public AccountSessionLeaseEnterResult TryConfirmAccountSessionLeaseAtEnter(
        string account,
        int characterId,
        AccountSessionFence fence)
    {
        if (!fence.IsValid)
            return new AccountSessionLeaseEnterResult(AccountSessionLeaseEnterStatus.DatabaseRefused);

        if (AccountSessionLeaseMirror.ShouldRefuseEnterFromMirror(_inner, account, characterId, fence))
            return new AccountSessionLeaseEnterResult(AccountSessionLeaseEnterStatus.MirrorRefused);

        using (EnterPersist())
        {
            using var conn = OpenPgConnection();
            using var tx = conn.BeginTransaction();
            long nowUnixMs = NormalizedStoreWriter.ReadDatabaseUnixMs(conn, tx);
            bool confirmed = NormalizedStoreWriter.TryConfirmAccountSessionLeaseAtEnter(
                conn, tx, account, characterId, fence, nowUnixMs, out string zoneId);
            if (!confirmed)
                return new AccountSessionLeaseEnterResult(AccountSessionLeaseEnterStatus.DatabaseRefused);
            tx.Commit();
            if (!AccountSessionLeaseMirror.TryApplyDurableConfirmation(
                    _inner, account, characterId, fence, nowUnixMs, zoneId))
                return new AccountSessionLeaseEnterResult(AccountSessionLeaseEnterStatus.DatabaseRefused);
            return new AccountSessionLeaseEnterResult(AccountSessionLeaseEnterStatus.Confirmed);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<AccountSessionLeaseOnlineSession> RefreshAccountSessionLeasesOnline(
        IReadOnlyList<AccountSessionLeaseOnlineSession> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        if (sessions.Count == 0)
            return [];

        var ordered = sessions.OrderBy(static s => s.CharacterId).ToList();
        var refused = new List<AccountSessionLeaseOnlineSession>();
        var touches = new List<(string Account, int CharacterId, AccountSessionFence Fence)>(ordered.Count);
        var touchSessions = new List<AccountSessionLeaseOnlineSession>(ordered.Count);

        foreach (var session in ordered)
        {
            if (!session.Fence.IsValid)
            {
                refused.Add(session);
                continue;
            }

            touches.Add((session.Account, session.CharacterId, session.Fence));
            touchSessions.Add(session);
        }

        using (EnterPersist())
        {
            HashSet<(string Account, AccountSessionFence Fence)> refreshed;
            var refreshedZones = new Dictionary<(string Account, AccountSessionFence Fence), string>();
            using (var conn = OpenPgConnection())
            using (var tx = conn.BeginTransaction())
            {
                refreshed = NormalizedStoreWriter.RefreshAccountSessionLeasesBatchReturning(
                    conn, tx, touches, refreshedZones);
                tx.Commit();
            }

            var mirrorTouches = new List<(int CharacterId, string Account, AccountSessionFence Fence)>(refreshed.Count);
            long nowUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach (var session in touchSessions)
            {
                if (!refreshed.Contains((session.Account, session.Fence)))
                {
                    refused.Add(session);
                    continue;
                }

                string? zoneId = refreshedZones.GetValueOrDefault((session.Account, session.Fence));
                if (!AccountSessionLeaseMirror.TryApplyDurableConfirmation(
                        _inner,
                        session.Account,
                        session.CharacterId,
                        session.Fence,
                        nowUnixMs,
                        zoneId))
                {
                    refused.Add(session);
                    continue;
                }

                mirrorTouches.Add((session.CharacterId, session.Account, session.Fence));
            }

            if (mirrorTouches.Count > 0)
            {
                try
                {
                    using var conn = OpenPgConnection();
                    using var tx = conn.BeginTransaction();
                    NormalizedStoreWriter.RefreshCharacterSessionHeartbeats(conn, tx, mirrorTouches);
                    tx.Commit();
                }
                catch (Exception ex)
                {
                    AccountsDiag.Warn(
                        $"session lease character heartbeat refresh failed: {ex.GetType().Name}: {ex.Message}");
                }
            }

            return refused;
        }
    }

    /// <inheritdoc />
    public AccountSessionFencePersistResult ResolveEconomyOwnerBagFence(
        string account,
        int characterId,
        AccountSessionFence captured,
        bool logoutOfflineWhenStale) =>
        AccountSessionFenceForPersist.ResolveEconomyOwnerBag(
            _inner, account, characterId, captured, logoutOfflineWhenStale);

    /// <inheritdoc />
    public bool TryReleaseAccountSessionLease(string account, int characterId, AccountSessionFence fence)
    {
        using (EnterPersist())
        {
            using var conn = OpenPgConnection();
            bool released = NormalizedStoreWriter.TryReleaseAccountSessionLease(conn, account, characterId, fence);
            if (released)
                _inner.TryReleaseAccountSessionLease(account, characterId, fence);
            return released;
        }
    }

    /// <inheritdoc />
    public bool IsCharacterInSession(int characterId)
    {
        using var conn = OpenReadConnection();
        return NormalizedStoreReader.IsCharacterInSession(conn, characterId);
    }

    /// <inheritdoc />
    public int ReleaseSessionLeases(IReadOnlyList<string> zoneIds)
    {
        ArgumentNullException.ThrowIfNull(zoneIds);
        if (zoneIds.Count == 0)
            return 0;
        using (EnterPersist())
        {
            using var conn = OpenPgConnection();
            int released = NormalizedStoreWriter.ReleaseAccountSessionLeasesForZones(conn, zoneIds);
            _inner.ReleaseSessionLeases(zoneIds);
            return released;
        }
    }

    public CharacterRecord? FindById(string account, int characterId)
    {
        using var conn = OpenPgConnection();
        var record = NormalizedStoreReader.TryLoadById(conn, account, characterId);
        if (record == null)
            return null;
        Hydrate(conn, record);
        return record;
    }

    public CharacterRecord? FindByName(string account, string name)
    {
        using var conn = OpenPgConnection();
        var record = NormalizedStoreReader.TryLoadByName(conn, account, name);
        if (record == null)
            return null;
        Hydrate(conn, record);
        return record;
    }

    /// <summary>
    /// The roster, with the delete timer enforced first.
    /// <para>
    /// Deleting inside a read is a smell, but it is the original behavior: Mobius
    /// <c>CharSelectionInfo.restoreChar</c> deletes a character whose delete time has passed while it builds the
    /// selection list (ref/mobius-ct0-interlude/.../serverpackets/CharSelectionInfo.java:244 ->
    /// <c>GameClient.deleteCharByObjId</c>), which is what removes the character and its items in one go. It runs
    /// through the same <see cref="TryHardDelete"/> as every other delete, so the SQL rows, the backup snapshot and the
    /// ledger closure queue all land together, and the roster below only ever returns rows that still exist.
    /// </para>
    /// </summary>
    public IReadOnlyList<CharacterRecord> List(string account, DateTimeOffset now)
    {
        bool purged = PurgeExpiredCharactersFromSql(account, now);

        IReadOnlyList<CharacterRecord> rows;
        using (var conn = OpenPgConnection())
            rows = NormalizedStoreReader.ListByAccount(conn, account);

        bool reconciled = ReconcileAccountInnerAgainstSql(account, rows);
        if (purged || reconciled)
        {
            using var conn = OpenPgConnection();
            rows = NormalizedStoreReader.ListByAccount(conn, account);
        }

        return OrderRosterRows(rows);
    }

    public IReadOnlyList<CharacterRecord> List(string account) =>
        List(account, DateTimeOffset.UtcNow);

    /// <summary>
    /// Zone memory can hold a character the <c>characters</c> table never received
    /// (snapshot loaded while SQL already had other rows). Child inserts then fail
    /// <c>character_*_character_id_fkey</c> and the client sees an internal error.
    /// </summary>
    void EnsureCharacterRow(NpgsqlConnection conn, CharacterRecord record)
    {
        using var tx = conn.BeginTransaction();
        NormalizedStoreWriter.EnsureCharacterRecord(conn, tx, record);
        tx.Commit();
    }

    void EnsureCharacterRow(NpgsqlConnection conn, string account, int characterId, NpgsqlTransaction tx)
    {
        var record = _inner.FindById(account, characterId);
        if (record == null)
            return;
        NormalizedStoreWriter.EnsureCharacterRecord(conn, tx, record);
    }

    void Hydrate(NpgsqlConnection conn, CharacterRecord record)
    {
        var meta = NormalizedStoreReader.TryLoadAccountMetadata(conn, record.Account);
        HydrateIntoMemory(record, meta);
    }

    /// <summary>Merges normalized SQL into the in-memory mirror without reading account secrets from PostgreSQL.</summary>
    void HydrateIntoMemory(CharacterRecord record, NormalizedStoreReader.AccountMetadataRow? meta)
    {
        _inner.HydrateCharacter(record, email: meta?.Email);
        if (meta is { } row && !string.IsNullOrWhiteSpace(row.Language))
        {
            bool previous = _inner.EmitSnapshots;
            _inner.EmitSnapshots = false;
            try
            {
                _inner.TrySetLanguage(record.Account, row.Language);
            }
            finally
            {
                _inner.EmitSnapshots = previous;
            }
        }
    }
}
