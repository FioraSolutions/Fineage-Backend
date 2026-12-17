using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Punishment;
using Fineage.Login;
using Fineage.Testing;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>SEC-4 (#1309): account session lease with fencing generation.</summary>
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
}