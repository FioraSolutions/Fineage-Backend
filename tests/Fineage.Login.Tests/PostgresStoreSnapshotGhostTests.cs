using Fineage.Accounts;
using Fineage.Game;
using Fineage.Testing;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>
/// <c>store_snapshot</c> can hold characters normalized SQL no longer has (#1447). Login must treat SQL as SoT for
/// roster reads while keeping the in-memory mirror aligned for backup JSON and slot limits.
/// </summary>
[Trait("Category", "Integration")]
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class PostgresStoreSnapshotGhostTests
{
    static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-03-01T12:00:00Z");

    /// <summary>Interlude character name: alphanumeric only, at most 16 characters.</summary>
    static string CharName(char prefix, int index, string suffix) =>
        $"{prefix}{index}{suffix}";

    [Fact]
    public void Open_and_List_drop_snapshot_ghosts_and_keep_sql_rows_in_created_order()
    {
        using var db = PostgresTestSchema.Create();
        string account = "ghost6" + db.Suffix;
        string suffix = db.Suffix;
        var names = Enumerable.Range(0, 8).Select(i => CharName('C', i, suffix)).ToArray();
        var createdAts = names.Select((_, i) => T0.AddMinutes(i)).ToArray();
        SeedImportedSnapshot(db, account, names, createdAts, sqlNames: names.Take(6).ToHashSet());

        using var store = db.OpenStore();
        Assert.Equal(6, store.TestMemoryCharacterCount(account));
        var roster = store.List(account, T0);
        Assert.Equal(6, roster.Count);
        Assert.Equal(names.Take(6).Select(n => n), roster.Select(r => r.Name));
        Assert.Equal(createdAts.Take(6).Select(t => t), roster.Select(r => r.CreatedAt));

        int ghostId = SnapshotCharacterId(db, account, names[6]);
        int ghostId2 = SnapshotCharacterId(db, account, names[7]);
        Assert.Null(store.FindById(account, ghostId));
        Assert.Null(store.FindById(account, ghostId2));
        Assert.Null(store.FindByCharacterName(names[6]));
        Assert.Null(store.FindByCharacterName(names[7]));
    }

    [Fact]
    public void List_clears_the_account_when_sql_has_no_rows_but_snapshot_had_a_ghost()
    {
        using var db = PostgresTestSchema.Create();
        string account = "ghost0" + db.Suffix;
        string name = CharName('O', 0, db.Suffix);
        SeedImportedSnapshot(db, account, [name], [T0], sqlNames: []);

        using var store = db.OpenStore();
        Assert.Empty(store.List(account, T0));
        Assert.Equal(0, store.TestMemoryCharacterCount(account));
        Assert.Null(store.FindByCharacterName(name));
    }

    [Fact]
    public void Open_drops_snapshot_account_shell_when_sql_row_was_purged_and_allows_reregister()
    {
        using var db = PostgresTestSchema.Create();
        string account = "purge" + db.Suffix;
        string name = CharName('P', 0, db.Suffix);
        SeedImportedSnapshot(db, account, [name], [T0], sqlNames: [name]);

        using (var store = db.OpenStore())
        {
            Assert.True(store.AccountExists(account));
            Assert.True(store.TestMemoryAccountExists(account));
        }

        db.Execute($"DELETE FROM characters WHERE lower(account) = lower('{account}')");
        db.Execute($"DELETE FROM accounts WHERE lower(name) = lower('{account}')");

        using (var store = db.OpenStore())
        {
            Assert.False(store.AccountExists(account));
            Assert.False(store.TestMemoryAccountExists(account));
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 1, null));
        }
    }

    [Fact]
    public void Evicted_ghost_name_and_slot_are_available_for_a_new_character()
    {
        using var db = PostgresTestSchema.Create();
        string account = "slot" + db.Suffix;
        string suffix = db.Suffix;
        string ghostName = CharName('G', 9, suffix);
        var live = Enumerable.Range(0, 6).Select(i => CharName('L', i, suffix)).ToArray();
        SeedImportedSnapshot(
            db,
            account,
            live.Append(ghostName).ToArray(),
            live.Select((_, i) => T0.AddMinutes(i)).Append(T0.AddHours(1)).ToArray(),
            sqlNames: live.ToHashSet());

        using var store = db.OpenStore();
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
            account,
            ghostName,
            HumanClasses.Fighter,
            HumanClasses.RaceHuman,
            HumanClasses.SexMale,
            out var created));
        Assert.NotNull(created);
        Assert.Equal(ghostName, created!.Name);
        Assert.Equal(7, store.List(account, T0).Count);
    }

    [Fact]
    public void Snapshot_ghost_with_clan_id_is_evicted_on_open()
    {
        using var db = PostgresTestSchema.Create();
        string account = "clanGhost" + db.Suffix;
        string suffix = db.Suffix;
        string live = CharName('A', 0, suffix);
        string ghost = CharName('B', 0, suffix);
        var memory = BuildMemory(account, [live, ghost], [T0, T0.AddMinutes(1)]);
        var ghostRecord = memory.FindByName(account, ghost)! with { ClanId = 42 };
        memory.HydrateCharacter(ghostRecord);
        SeedImportedSnapshotFromMemory(db, account, memory, sqlNames: new HashSet<string> { live });

        using var store = db.OpenStore();
        Assert.Single(store.List(account, T0), c => c.Name == live);
        Assert.Null(store.FindByCharacterName(ghost));
    }

    [Fact]
    public void Expired_character_stays_on_the_roster_when_delete_is_refused_for_live_session()
    {
        using var db = PostgresTestSchema.Create();
        string account = "exp" + db.Suffix;
        string name = CharName('E', 0, db.Suffix);
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 1, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account, name, HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var created));
            Assert.True(store.TrySetDeleteAt(account, created!.Id, T0.AddDays(-1)));
            AccountSessionLeaseTestKit.AcquireLease(store, account, created.Id);
        }

        using (var store = db.OpenStore())
        {
            var roster = store.List(account, T0);
            Assert.Single(roster);
            Assert.Equal(name, roster[0].Name);
        }
    }

    [Fact]
    public void List_purges_expired_character_that_exists_only_in_sql_not_in_inner()
    {
        using var db = PostgresTestSchema.Create();
        string account = "sqlexp" + db.Suffix;
        string name = CharName('X', 0, db.Suffix);
        SeedAccountOnlyImportedSnapshot(db, account);
        int characterId = InsertSqlOnlyCharacter(db, account, name, T0.AddDays(-2), deleteAt: T0.AddDays(-1));

        using var store = db.OpenStore();
        Assert.Equal(0, store.TestMemoryCharacterCount(account));
        var roster = store.List(account, T0);
        Assert.Empty(roster);
        var deleted = Assert.Single(store.ListCharacterDeletedEvents());
        Assert.Equal(characterId, deleted.CharacterId);
    }

    [Fact]
    public void Sql_name_conflict_rolls_back_memory_and_snapshot_on_TryAddCharacter()
    {
        using var db = PostgresTestSchema.Create();
        string account = "conflict" + db.Suffix;
        string suffix = db.Suffix;
        string keep = CharName('K', 0, suffix);
        string takenGlobally = CharName('D', 0, suffix);
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 1, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account, keep, HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out _));
        }

        string snapshotBefore = db.ScalarText("SELECT payload::text FROM store_snapshot WHERE id = 1") ?? "";

        string otherAccount = "other" + db.Suffix;
        using (var conn = db.OpenConnection())
        {
            using var tx = conn.BeginTransaction();
            NormalizedStoreWriter.UpsertAccountRow(conn, tx, otherAccount, null, "hash", "salt", 1);
            var foreign = new CharacterRecord(
                2_001,
                takenGlobally,
                otherAccount,
                HumanClasses.Fighter,
                HumanClasses.RaceHuman,
                HumanClasses.SexMale,
                Level: 1,
                CreatedAt: T0);
            NormalizedStoreWriter.EnsureCharacterRecord(conn, tx, foreign);
            tx.Commit();
        }

        using (var store = db.OpenStore())
        {
            Assert.Equal(CreateCharacterStatus.NameTaken, store.TryAddCharacter(
                account,
                takenGlobally,
                HumanClasses.Mystic,
                HumanClasses.RaceHuman,
                HumanClasses.SexFemale,
                out var created));
            Assert.Null(created);
            Assert.Equal(1, store.TestMemoryCharacterCount(account));
            Assert.Equal(1L, db.ScalarLong(
                "SELECT count(*) FROM characters WHERE lower(account) = lower(@account)",
                ("account", account)));
            Assert.Equal(snapshotBefore, db.ScalarText("SELECT payload::text FROM store_snapshot WHERE id = 1"));
        }
    }

    [Fact]
    public void TryAddCharacter_respects_slot_cap_when_expired_character_cannot_leave_sql_due_to_session()
    {
        using var db = PostgresTestSchema.Create();
        string account = "cap7" + db.Suffix;
        string suffix = db.Suffix;
        int expiredId = 0;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 1, null));
            for (int i = 0; i < HumanClasses.MaxCharactersPerAccount; i++)
            {
                string nm = CharName('M', i, suffix);
                Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                    account, nm, HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var created));
                if (i == 0)
                    expiredId = created!.Id;
            }

            Assert.NotEqual(0, expiredId);

            Assert.True(store.TrySetDeleteAt(account, expiredId, T0.AddDays(-1)));
            AccountSessionLeaseTestKit.AcquireLease(store, account, expiredId);
        }

        using (var store = db.OpenStore())
        {
            Assert.Equal(CreateCharacterStatus.TooMany, store.TryAddCharacter(
                account,
                CharName('N', 9, suffix),
                HumanClasses.Fighter,
                HumanClasses.RaceHuman,
                HumanClasses.SexMale,
                out var created));
            Assert.Null(created);
            Assert.Equal((long)HumanClasses.MaxCharactersPerAccount, db.ScalarLong(
                "SELECT count(*) FROM characters WHERE lower(account) = lower(@account)",
                ("account", account)));
        }
    }

    [Fact]
    public void Backfill_normalized_force_restores_a_character_that_exists_only_in_store_snapshot()
    {
        using var db = PostgresTestSchema.Create();
        string account = "force" + db.Suffix;
        string onlySnapshot = CharName('S', 0, db.Suffix);
        SeedImportedSnapshot(db, account, [onlySnapshot], [T0], sqlNames: []);

        using (var store = db.OpenStore())
        {
            Assert.Empty(store.List(account, T0));
            store.BackfillNormalizedFromSnapshot(forceReimport: true);
        }

        using (var store = db.OpenStore())
        {
            var row = Assert.Single(store.List(account, T0));
            Assert.Equal(onlySnapshot, row.Name);
        }
    }

    [Fact]
    public void After_a_normal_write_store_snapshot_omits_ghosts_but_keeps_live_characters()
    {
        using var db = PostgresTestSchema.Create();
        string account = "snapwr" + db.Suffix;
        string suffix = db.Suffix;
        var live = Enumerable.Range(0, 3).Select(i => CharName('P', i, suffix)).ToArray();
        var ghosts = Enumerable.Range(0, 2).Select(i => CharName('Q', i, suffix)).ToArray();
        SeedImportedSnapshot(
            db,
            account,
            live.Concat(ghosts).ToArray(),
            live.Concat(ghosts).Select((_, i) => T0.AddMinutes(i)).ToArray(),
            sqlNames: live.ToHashSet());

        using (var store = db.OpenStore())
        {
            var first = store.List(account, T0).First(r => r.Name == live[0]);
            Assert.True(store.TrySetLastAccess(account, first.Id, T0.AddMinutes(5)));
        }

        foreach (string ghost in ghosts)
            Assert.False(db.SnapshotMentions(ghost));
        foreach (string name in live)
            Assert.True(db.SnapshotMentions(name));
    }

    [Fact]
    public void Zone_role_List_purges_expired_character_without_touching_store_snapshot()
    {
        using var db = PostgresTestSchema.Create();
        string account = "zonexp" + db.Suffix;
        string name = CharName('Z', 0, db.Suffix);
        int characterId;
        using (var login = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(account, "hash", "salt", 1, null));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                account, name, HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var created));
            characterId = created!.Id;
            Assert.True(login.TrySetDeleteAt(account, characterId, T0.AddDays(-1)));
        }

        using var zone = db.OpenStoreAsZoneRole();
        var roster = zone.List(account, T0);
        Assert.Empty(roster);
        Assert.Null(zone.FindById(account, characterId));
        Assert.Equal(0L, db.ScalarLong(
            "SELECT count(*) FROM characters WHERE id = @id",
            ("id", characterId)));
    }

    [Fact]
    public async Task Concurrent_List_and_TryAddCharacter_never_drops_the_new_character()
    {
        using var db = PostgresTestSchema.Create();
        PostgresAccountStore.ConcurrencyTestHooks.TryAddCharacterAfterMemoryBeforeSqlCommit = null;
        try
        {
            string account = "race" + db.Suffix;
            string newName = CharName('R', 0, db.Suffix);
            using (var store = db.OpenStore())
            {
                Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 1, null));
            }

            using var addReachedMemory = new ManualResetEventSlim(false);
            using var addMayCommitSql = new ManualResetEventSlim(false);
            using var listThreadRunning = new ManualResetEventSlim(false);

            Exception? addError = null;
            Exception? listError = null;
            IReadOnlyList<CharacterRecord> rosterFromConcurrentList = [];

            using (var store = db.OpenStore())
            {
                PostgresAccountStore.ConcurrencyTestHooks.TryAddCharacterAfterMemoryBeforeSqlCommit = () =>
                {
                    addReachedMemory.Set();
                    Assert.True(addMayCommitSql.Wait(TimeSpan.FromSeconds(30)));
                };

                var addTask = Task.Run(() =>
                {
                    try
                    {
                        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                            account,
                            newName,
                            HumanClasses.Fighter,
                            HumanClasses.RaceHuman,
                            HumanClasses.SexMale,
                            out _));
                    }
                    catch (Exception ex)
                    {
                        addError = ex;
                    }
                });

                Assert.True(await WaitHandleAsync(addReachedMemory, TimeSpan.FromSeconds(30)));

                var listTask = Task.Run(() =>
                {
                    try
                    {
                        listThreadRunning.Set();
                        rosterFromConcurrentList = store.List(account, T0);
                    }
                    catch (Exception ex)
                    {
                        listError = ex;
                    }
                });

                Assert.True(await WaitHandleAsync(listThreadRunning, TimeSpan.FromSeconds(30)));
                addMayCommitSql.Set();
                await Task.WhenAll(addTask, listTask);
                if (addError != null)
                    throw addError;
                if (listError != null)
                    throw listError;

                Assert.Contains(rosterFromConcurrentList, c => c.Name == newName);
                Assert.Contains(store.List(account, T0), c => c.Name == newName);
            }
        }
        finally
        {
            PostgresAccountStore.ConcurrencyTestHooks.TryAddCharacterAfterMemoryBeforeSqlCommit = null;
        }
    }

    static void SeedAccountOnlyImportedSnapshot(PostgresTestSchema db, string account)
    {
        using (db.OpenStore())
        {
        }

        var memory = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, memory.TryAddAccount(account, "hash", "salt", 1, null));
        db.Execute(
            """
            DELETE FROM character_items;
            DELETE FROM characters;
            DELETE FROM accounts;
            DELETE FROM store_snapshot;
            DELETE FROM store_meta WHERE key = 'snapshot_imported';
            """);
        db.Execute(
            "INSERT INTO store_snapshot (id, version, payload) VALUES (1, 1, @payload::jsonb)",
            ("payload", memory.ExportSnapshot()));

        using var conn = db.OpenConnection();
        using var tx = conn.BeginTransaction();
        NormalizedStoreWriter.UpsertAccountRow(conn, tx, account, null, "hash", "salt", 1);
        NormalizedStoreMeta.MarkSnapshotImported(conn, tx);
        tx.Commit();
    }

    static int InsertSqlOnlyCharacter(
        PostgresTestSchema db,
        string account,
        string name,
        DateTimeOffset createdAt,
        DateTimeOffset deleteAt)
    {
        using var conn = db.OpenConnection();
        using var tx = conn.BeginTransaction();
        var record = new CharacterRecord(
            1_501,
            name,
            account,
            HumanClasses.Fighter,
            HumanClasses.RaceHuman,
            HumanClasses.SexMale,
            Level: 1,
            CreatedAt: createdAt,
            DeleteAt: deleteAt);
        NormalizedStoreWriter.UpsertCharacterRecord(conn, tx, record);
        tx.Commit();
        return record.Id;
    }

    static void SeedImportedSnapshot(
        PostgresTestSchema db,
        string account,
        IReadOnlyList<string> names,
        IReadOnlyList<DateTimeOffset> createdAts,
        HashSet<string> sqlNames)
    {
        var memory = BuildMemory(account, names, createdAts);
        SeedImportedSnapshotFromMemory(db, account, memory, sqlNames);
    }

    static MemoryAccountStore BuildMemory(string account, IReadOnlyList<string> names, IReadOnlyList<DateTimeOffset> createdAts)
    {
        var memory = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, memory.TryAddAccount(account, "hash", "salt", 1, null));
        for (int i = 0; i < names.Count; i++)
        {
            Assert.All(names[i], c => Assert.True(char.IsLetterOrDigit(c)));
            Assert.True(names[i].Length <= 16);
            Assert.Equal(CreateCharacterStatus.Ok, memory.TryAddCharacter(
                account,
                names[i],
                HumanClasses.Fighter,
                HumanClasses.RaceHuman,
                HumanClasses.SexMale,
                out _,
                createdAt: createdAts[i],
                maxCharacters: 0));
        }

        return memory;
    }

    static void SeedImportedSnapshotFromMemory(
        PostgresTestSchema db,
        string account,
        MemoryAccountStore memory,
        HashSet<string> sqlNames)
    {
        using (db.OpenStore())
        {
        }

        db.Execute(
            """
            DELETE FROM character_items;
            DELETE FROM characters;
            DELETE FROM accounts;
            DELETE FROM store_snapshot;
            DELETE FROM store_meta WHERE key = 'snapshot_imported';
            """);

        string json = memory.ExportSnapshot();
        db.Execute(
            "INSERT INTO store_snapshot (id, version, payload) VALUES (1, 1, @payload::jsonb)",
            ("payload", json));

        using var conn = db.OpenConnection();
        using var tx = conn.BeginTransaction();
        NormalizedStoreWriter.UpsertAccountRow(conn, tx, account, null, "hash", "salt", 1);
        foreach (string name in sqlNames)
        {
            var record = memory.FindByName(account, name)
                ?? throw new InvalidOperationException($"memory missing character {name}");
            NormalizedStoreWriter.UpsertCharacterRecord(conn, tx, record);
        }

        NormalizedStoreMeta.MarkSnapshotImported(conn, tx);
        tx.Commit();
    }

    static Task<bool> WaitHandleAsync(ManualResetEventSlim handle, TimeSpan timeout) =>
        Task.Run(() => handle.Wait(timeout));

    static int SnapshotCharacterId(PostgresTestSchema db, string account, string name)
    {
        var memory = MemoryAccountStore.InMemory();
        memory.ReloadFromSnapshot(db.ScalarText("SELECT payload::text FROM store_snapshot WHERE id = 1") ?? "");
        return memory.FindByName(account, name)!.Id;
    }
}