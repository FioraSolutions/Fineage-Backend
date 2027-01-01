using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Punishment;
using Fineage.Login;
using Fineage.Testing;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>SEC-4 (#1309): account session lease with fencing generation.</summary>
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class AccountSessionLeaseTests
{
    static (MemoryAccountStore Store, CharacterRecord Hero) Seed(string account = "hero", string zone = "zone-1")
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 10_000, null));
        Assert.Equal(
            CreateCharacterStatus.Ok,
            store.TryAddCharacter(account, "HeroOne", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var created));
        return (store, created!);
    }

    [Fact]
    public async Task One_hundred_parallel_exclusive_acquires_leave_exactly_one_owner()
    {
        var (store, hero) = Seed();
        const string zone = "zone-1";
        var acquired = new bool[100];
        await Parallel.ForAsync(0, 100, async (i, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            var status = store.TryAcquireAccountSessionLease(
                hero.Account,
                hero.Id,
                zone,
                Guid.NewGuid(),
                AccountSessionLeaseCaptureMode.Exclusive,
                out _);
            acquired[i] = status == AccountSessionLeaseAcquireStatus.Acquired;
            await Task.CompletedTask;
        });

        Assert.Equal(1, acquired.Count(v => v));
        Assert.Equal(
            AccountSessionLeaseAcquireStatus.HeldByOtherSession,
            store.TryAcquireAccountSessionLease(
                hero.Account,
                hero.Id,
                zone,
                Guid.NewGuid(),
                AccountSessionLeaseCaptureMode.Exclusive,
                out _));
    }

    [Fact]
    public void Second_handoff_takeover_invalidates_the_first_sessions_presence_write()
    {
        var (store, hero) = Seed();
        string zone = ZoneIdentity.Resolve();
        var handoff = new ZoneTicketStore(store, zone);
        var now = DateTimeOffset.UnixEpoch.AddHours(1);
        string token1 = handoff.Issue(hero, now).Token;
        Assert.Equal(ZoneTicketConsumeStatus.Ok, handoff.TryConsume(token1, hero.Account, now, out var first));
        AccountSessionFence stale = first!.SessionFence;

        string token2 = handoff.Issue(hero, now.AddSeconds(5)).Token;
        Assert.Equal(ZoneTicketConsumeStatus.Ok, handoff.TryConsume(token2, hero.Account, now.AddSeconds(5), out var second));
        Assert.True(second!.SessionFence.Generation > stale.Generation);

        Assert.False(store.TrySavePresence(hero.Account, hero.Id, stale, 9, 9, 9, null));
        Assert.True(store.TrySavePresence(hero.Account, hero.Id, second.SessionFence, 9, 9, 9, null));
    }

    [Fact]
    public void Second_handoff_takeover_blocks_stale_inventory_progress_and_adena_writes()
    {
        var (store, hero) = Seed();
        string zone = ZoneIdentity.Resolve();
        var handoff = new ZoneTicketStore(store, zone);
        var now = DateTimeOffset.UnixEpoch.AddHours(1);
        Assert.Equal(ZoneTicketConsumeStatus.Ok, handoff.TryConsume(handoff.Issue(hero, now).Token, hero.Account, now, out var first));
        AccountSessionFence stale = first!.SessionFence;

        Assert.Equal(ZoneTicketConsumeStatus.Ok, handoff.TryConsume(handoff.Issue(hero, now.AddSeconds(5)).Token, hero.Account, now.AddSeconds(5), out var second));
        Assert.True(second!.SessionFence.Generation > stale.Generation);

        var cheatedItems = new[] { new StoredItem(57, 9_999_999, -1) };
        Assert.False(store.TryReplaceItems(hero.Account, hero.Id, stale, cheatedItems));
        Assert.False(store.TrySaveProgress(hero.Account, hero.Id, stale, 99, 888_888, 777, 1, 1, 1, 1, 1, 1));
        Assert.True(store.TryReplaceItems(hero.Account, hero.Id, second.SessionFence, cheatedItems));
        Assert.True(store.TrySaveProgress(hero.Account, hero.Id, second.SessionFence, 99, 888_888, 777, 1, 1, 1, 1, 1, 1));

        var saved = store.FindById(hero.Account, hero.Id)!;
        Assert.Equal(99, saved.Level);
        Assert.Equal(888_888, saved.Exp);
        Assert.Equal(9_999_999, saved.Items!.Single(i => i.ItemId == 57).Count);
    }

    [Fact]
    public void Fresh_lease_on_another_zone_denies_ticket_consume()
    {
        var (store, hero) = Seed();
        AccountSessionLeaseTestKit.AcquireLease(store, hero.Account, hero.Id, "zone-a");
        var handoff = new ZoneTicketStore(store, "zone-b");
        var now = DateTimeOffset.UnixEpoch.AddHours(1);
        string token = handoff.Issue(hero, now).Token;
        Assert.Equal(
            ZoneTicketConsumeStatus.SessionLeaseDenied,
            handoff.TryConsume(token, hero.Account, now, out _));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Postgres_parallel_exclusive_acquires_leave_one_owner()
    {
        using var db = PostgresTestSchema.Create();
        using var store = db.OpenStore();
        const string account = "lease-hero";
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 10_000, null));
        Assert.Equal(
            CreateCharacterStatus.Ok,
            store.TryAddCharacter(account, "LeaseHero", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var created));
        int id = created!.Id;

        int wins = 0;
        await Parallel.ForAsync(0, 100, async (_, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            if (store.TryAcquireAccountSessionLease(
                    account,
                    id,
                    "zone-1",
                    Guid.NewGuid(),
                    AccountSessionLeaseCaptureMode.Exclusive,
                    out AccountSessionFence _)
                == AccountSessionLeaseAcquireStatus.Acquired)
                Interlocked.Increment(ref wins);
            await Task.CompletedTask;
        });

        Assert.Equal(1, wins);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Postgres_restart_mirrors_existing_lease_generation_so_writes_succeed()
    {
        using var db = PostgresTestSchema.Create();
        const string account = "restart-hero";
        int id;
        using (var firstStore = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, firstStore.TryAddAccount(account, "hash", "salt", 10_000, null));
            Assert.Equal(
                CreateCharacterStatus.Ok,
                firstStore.TryAddCharacter(account, "RestartHero", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var created));
            id = created!.Id;
            Assert.Equal(
                AccountSessionLeaseAcquireStatus.Acquired,
                firstStore.TryAcquireAccountSessionLease(
                    account,
                    id,
                    "zone-local",
                    Guid.NewGuid(),
                    AccountSessionLeaseCaptureMode.HandoffTicket,
                    out AccountSessionFence firstFence));
            Assert.Equal(1, firstFence.Generation);
        }

        // Simulate a Zone restart: a brand-new PostgresAccountStore has an empty in-memory lease table,
        // while Postgres advances generation to 2. Mirroring must sync the exact generation so writes pass.
        using (var restartedStore = db.OpenStore())
        {
            Assert.Equal(
                AccountSessionLeaseAcquireStatus.Acquired,
                restartedStore.TryAcquireAccountSessionLease(
                    account,
                    id,
                    "zone-local",
                    Guid.NewGuid(),
                    AccountSessionLeaseCaptureMode.HandoffTicket,
                    out AccountSessionFence restartedFence));
            Assert.Equal(2, restartedFence.Generation);

            var now = new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
            Assert.True(restartedStore.TrySavePresence(account, id, restartedFence, -50100, -113500, -180, now));
            Assert.True(restartedStore.TrySaveVitals(account, id, restartedFence, 77, 55, 33));
            Assert.True(restartedStore.TryRefreshAccountSessionLease(account, restartedFence));

            var saved = restartedStore.FindById(account, id);
            Assert.NotNull(saved);
            Assert.Equal(-50100, saved!.X);
            Assert.Equal(-113500, saved.Y);
            Assert.Equal(-180, saved.Z);
            Assert.Equal(77, saved.Hp);
            Assert.True(restartedStore.TryReleaseAccountSessionLease(account, id, restartedFence));
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Postgres_enter_confirm_syncs_lagging_memory_mirror()
    {
        using var db = PostgresTestSchema.Create();
        const string account = "mirror-enter";
        int characterId;
        AccountSessionFence fence;
        string zone = ZoneIdentity.Resolve();
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 10_000, null));
            Assert.Equal(
                CreateCharacterStatus.Ok,
                store.TryAddCharacter(account, "MirrorEnter", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var created));
            characterId = created!.Id;
            fence = AccountSessionLeaseTestKit.AcquireLease(store, account, characterId, zone);
        }

        using (var lagging = db.OpenStore())
        {
            Assert.Equal(
                AccountSessionLeaseAcquireStatus.Acquired,
                lagging.TryAcquireAccountSessionLease(
                    account,
                    characterId,
                    zone,
                    Guid.NewGuid(),
                    AccountSessionLeaseCaptureMode.HandoffTicket,
                    out AccountSessionFence newer));
            Assert.True(newer.Generation > fence.Generation);

            var result = lagging.TryConfirmAccountSessionLeaseAtEnter(account, characterId, newer);
            Assert.Equal(AccountSessionLeaseEnterStatus.Confirmed, result.Status);
            Assert.True(lagging.TryGetActiveSessionFence(account, characterId, out AccountSessionFence mirror));
            Assert.Equal(newer, mirror);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Postgres_refresh_online_returning_reports_stolen_lease()
    {
        using var db = PostgresTestSchema.Create();
        const string account = "mirror-refresh";
        int characterId;
        AccountSessionFence oldFence;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 10_000, null));
            Assert.Equal(
                CreateCharacterStatus.Ok,
                store.TryAddCharacter(account, "MirrorRefresh", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var created));
            characterId = created!.Id;
            oldFence = AccountSessionLeaseTestKit.AcquireLease(store, account, characterId);
            _ = AccountSessionLeaseTestKit.AcquireLease(store, account, characterId);
        }

        using (var zone = db.OpenStore())
        {
            IReadOnlyList<AccountSessionLeaseOnlineSession> refused = zone.RefreshAccountSessionLeasesOnline(
            [
                new AccountSessionLeaseOnlineSession(account, characterId, oldFence),
            ]);
            Assert.Single(refused);
            Assert.Equal(oldFence, refused[0].Fence);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Postgres_zone_ticket_consume_mirrors_lease_and_allows_presence_writes_and_release()
    {
        using var db = PostgresTestSchema.Create();
        const string account = "handoff-hero";
        CharacterRecord created;
        using (var loginStore = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, loginStore.TryAddAccount(account, "hash", "salt", 10_000, null));
            Assert.Equal(
                CreateCharacterStatus.Ok,
                loginStore.TryAddCharacter(account, "HandoffHero", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var ch));
            created = ch!;
        }

        // Zone opened before or separately from Login: consume ticket, save presence/vitals, release lease.
        using (var zoneStore = db.OpenStore())
        {
            var now = DateTimeOffset.UtcNow;
            var loginHandoff = new ZoneTicketStore(zoneStore, "zone-local");
            string token = loginHandoff.Issue(created, now).Token;
            Assert.Equal(
                ZoneTicketConsumeStatus.Ok,
                loginHandoff.TryConsume(token, account, now, out var consumed));
            Assert.NotNull(consumed);
            Assert.True(consumed!.SessionFence.IsValid);
            Assert.True(zoneStore.TryGetActiveSessionFence(account, created.Id, out var active));
            Assert.Equal(consumed.SessionFence, active);

            Assert.True(zoneStore.TrySavePresence(account, created.Id, consumed.SessionFence, -49000, -112000, -200, now));
            Assert.True(zoneStore.TrySaveVitals(account, created.Id, consumed.SessionFence, 88, 66, 44));
            Assert.True(zoneStore.TryReleaseAccountSessionLease(account, created.Id, consumed.SessionFence));
            Assert.False(zoneStore.TryGetActiveSessionFence(account, created.Id, out _));

            var saved = zoneStore.FindById(account, created.Id);
            Assert.NotNull(saved);
            Assert.Equal(-49000, saved!.X);
            Assert.Equal(-112000, saved.Y);
            Assert.Equal(-200, saved.Z);
            Assert.Equal(88, saved.Hp);
        }
    }
}
