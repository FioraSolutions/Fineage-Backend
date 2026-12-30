using System.Collections.Concurrent;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Testing;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>
/// Deterministic concurrency barriers for <see cref="PostgresAccountStore"/> persist-gate ordering.
/// </summary>
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
[Trait("Category", "Integration")]
public sealed class PostgresAccountStoreConcurrencyTests
{
    public const int ConcurrencyMaxPoolSize = 25;

    static void ClearHooks()
    {
        PostgresAccountStore.ConcurrencyTestHooks.ReplaceAfterSqlCommitBeforeApply = null;
        PostgresAccountStore.ConcurrencyTestHooks.ReserveAfterSqlCommitBeforeMemorySync = null;
    }

    [Fact]
    public void Item_replace_cannot_prepare_while_reserve_holds_persist_between_sql_and_memory_sync()
    {
        using var db = PostgresTestSchema.Create(maxPoolSize: ConcurrencyMaxPoolSize);
        ClearHooks();
        try
        {
            string account = "concres" + db.Suffix;
            int characterId;
            using (var store = db.OpenStore())
            {
                Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 10_000, null));
                Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                    account, "R" + db.Suffix, HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var created));
                characterId = created!.Id;
            }

            using var reserveInHook = new ManualResetEventSlim(false);
            using var reserveMayFinishMemorySync = new ManualResetEventSlim(false);

            int reservedFirst = -1;
            int assignedObjectId;
            Exception? reserveError = null;
            Exception? replaceError = null;

            using (var store = db.OpenStore())
            {
                PostgresAccountStore.ConcurrencyTestHooks.ReserveAfterSqlCommitBeforeMemorySync = () =>
                {
                    reserveInHook.Set();
                    Assert.True(reserveMayFinishMemorySync.Wait(TimeSpan.FromSeconds(30)),
                        "reserve released the persist gate before memory sync completed");
                };

                var reserveTask = Task.Run(() =>
                {
                    try
                    {
                        reservedFirst = store.ReserveItemObjectIds(4);
                    }
                    catch (Exception ex)
                    {
                        reserveError = ex;
                    }
                });

                Assert.True(reserveInHook.Wait(TimeSpan.FromSeconds(30)),
                    "reserve did not reach the post-SQL / pre-memory-sync hook");

                var replaceTask = Task.Run(() =>
                {
                    try
                    {
                        Assert.True(store.TryReplaceItems(account, characterId, default, [
                            new StoredItem(57, 1, EquippedSlot: -1)
                        ]));
                    }
                    catch (Exception ex)
                    {
                        replaceError = ex;
                    }
                });

                Assert.False(replaceTask.Wait(TimeSpan.FromMilliseconds(500)),
                    "item replace prepared while reserve still held the persist gate before memory sync");

                reserveMayFinishMemorySync.Set();
                Assert.True(Task.WhenAll(reserveTask, replaceTask).Wait(TimeSpan.FromSeconds(60)));
                Assert.Null(reserveError);
                Assert.Null(replaceError);

                assignedObjectId = store.FindById(account, characterId)!.Items!.Single().ObjectId;
                Assert.True(assignedObjectId >= reservedFirst + 4,
                    $"assigned item id {assignedObjectId} overlaps reserved block [{reservedFirst}, {reservedFirst + 3}]");
                long meta = db.ScalarLong("SELECT value_bigint FROM store_meta WHERE key = 'next_item_object_id'");
                Assert.True(meta > assignedObjectId);
                Assert.True(meta >= reservedFirst + 4);
            }
        }
        finally
        {
            ClearHooks();
        }
    }

    [Fact]
    public void Lease_acquire_cannot_run_between_item_replace_sql_commit_and_memory_apply()
    {
        using var db = PostgresTestSchema.Create(maxPoolSize: ConcurrencyMaxPoolSize);
        ClearHooks();
        try
        {
            string account = "concleas" + db.Suffix;
            string zoneId = ZoneIdentity.Resolve();
            int characterId;
            AccountSessionFence fence;
            using (var store = db.OpenStore())
            {
                Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 10_000, null));
                Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                    account, "L" + db.Suffix, HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var created));
                characterId = created!.Id;
                fence = AccountSessionLeaseTestKit.AcquireLease(store, account, characterId);
            }

            using var replaceAtBarrier = new ManualResetEventSlim(false);
            using var acquireAttemptStarted = new ManualResetEventSlim(false);
            using var replaceHookMayReturn = new ManualResetEventSlim(false);

            int starterItemCount;
            using (var store = db.OpenStore())
            {
                starterItemCount = store.TestMemoryInventoryItemCount(account, characterId);

                PostgresAccountStore.ConcurrencyTestHooks.ReplaceAfterSqlCommitBeforeApply = () =>
                {
                    try
                    {
                        long sqlRows = db.ScalarLong(
                            "SELECT count(*) FROM character_items WHERE character_id = @id AND loc = 'inventory'",
                            ("id", characterId));
                        Assert.Equal(1L, sqlRows);
                        Assert.Equal(starterItemCount, store.TestMemoryInventoryItemCount(account, characterId));

                        replaceAtBarrier.Set();
                        Assert.True(acquireAttemptStarted.Wait(TimeSpan.FromSeconds(30)),
                            "main thread did not start lease acquire during the replace barrier");
                        Assert.True(replaceHookMayReturn.Wait(TimeSpan.FromSeconds(30)),
                            "lease acquire finished before replace memory apply");
                    }
                    finally
                    {
                        replaceAtBarrier.Set();
                    }
                };

                Exception? replaceError = null;
                var replaceTask = Task.Run(() =>
                {
                    try
                    {
                        Assert.True(store.TryReplaceItems(account, characterId, fence, [
                            new StoredItem(57, 99, EquippedSlot: -1)
                        ]));
                    }
                    catch (Exception ex)
                    {
                        replaceError = ex;
                    }
                });

                Assert.True(replaceAtBarrier.Wait(TimeSpan.FromSeconds(30)),
                    "item replace did not reach the post-SQL / pre-memory-apply hook");
                if (replaceError != null)
                    throw replaceError;

                var acquireStatuses = new ConcurrentBag<AccountSessionLeaseAcquireStatus>();
                var acquireTask = Task.Run(() =>
                {
                    acquireStatuses.Add(store.TryAcquireAccountSessionLease(
                        account,
                        characterId,
                        zoneId,
                        Guid.NewGuid(),
                        AccountSessionLeaseCaptureMode.HandoffTicket,
                        out _));
                });

                acquireAttemptStarted.Set();
                Assert.False(acquireTask.Wait(TimeSpan.FromMilliseconds(500)),
                    "lease acquire completed while replace still held the persist gate between SQL commit and apply");
                replaceHookMayReturn.Set();

                Assert.True(Task.WhenAll(replaceTask, acquireTask).Wait(TimeSpan.FromSeconds(60)));

                var row = store.FindById(account, characterId);
                Assert.NotNull(row);
                var item = Assert.Single(row!.Items!);
                Assert.Equal(99, item.Count);
                Assert.Equal(1L, db.ScalarLong(
                    "SELECT count(*) FROM character_items WHERE character_id = @id AND item_id = 57",
                    ("id", characterId)));
                Assert.Contains(AccountSessionLeaseAcquireStatus.Acquired, acquireStatuses);
            }
        }
        finally
        {
            ClearHooks();
        }
    }
}