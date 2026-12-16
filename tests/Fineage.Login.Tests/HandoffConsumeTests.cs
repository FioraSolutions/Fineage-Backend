using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>Opaque Login→Zone handoff tickets (SEC-3 #1308).</summary>
public sealed class HandoffConsumeTests
{
    static CharacterRecord Hero(string account = "hero", int id = 1) =>
        new(
            Id: id,
            Name: "HeroOne",
            Account: account,
            ClassId: HumanClasses.Fighter,
            Race: HumanClasses.RaceHuman,
            Sex: HumanClasses.SexMale,
            Level: 1,
            CreatedAt: DateTimeOffset.UnixEpoch,
            LastAccess: DateTimeOffset.UnixEpoch);

    static CharacterRecord SeedHero(MemoryAccountStore store, CharacterRecord hero)
    {
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(hero.Account, "hash", "salt", 10_000, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
            hero.Account,
            hero.Name,
            hero.ClassId,
            hero.Race,
            hero.Sex,
            out var created,
            createdAt: hero.CreatedAt,
            now: hero.LastAccess));
        return created!;
    }

    [Fact]
    public void Memory_store_accepts_a_fresh_ticket_once()
    {
        var accounts = MemoryAccountStore.InMemory();
        var hero = SeedHero(accounts, Hero());
        var handoff = new ZoneTicketStore(accounts, ZoneIdentity.Resolve());
        var now = DateTimeOffset.UnixEpoch.AddHours(1);
        string token = handoff.Issue(hero, now).Token;

        Assert.Equal(
            ZoneTicketConsumeStatus.Ok,
            handoff.TryConsume(token, "hero", now.AddSeconds(1), out var consumed));
        Assert.NotNull(consumed);
        Assert.Equal(1, consumed!.CharacterId);
    }

    [Fact]
    public void Memory_store_second_consume_of_same_ticket_is_invalid()
    {
        var accounts = MemoryAccountStore.InMemory();
        var hero = SeedHero(accounts, Hero());
        var handoff = new ZoneTicketStore(accounts, ZoneIdentity.Resolve());
        var now = DateTimeOffset.UnixEpoch.AddHours(1);
        string token = handoff.Issue(hero, now).Token;

        Assert.Equal(ZoneTicketConsumeStatus.Ok, handoff.TryConsume(token, "hero", now, out _));
        Assert.Equal(ZoneTicketConsumeStatus.Invalid, handoff.TryConsume(token, "hero", now, out _));
    }

    [Fact]
    public void Memory_store_expired_ticket_is_not_consumed()
    {
        var accounts = MemoryAccountStore.InMemory();
        var hero = SeedHero(accounts, Hero());
        var handoff = new ZoneTicketStore(accounts, ZoneIdentity.Resolve());
        var issued = DateTimeOffset.UnixEpoch.AddHours(1);
        string token = handoff.Issue(hero, issued).Token;

        Assert.Equal(
            ZoneTicketConsumeStatus.Expired,
            handoff.TryConsume(token, "hero", issued.Add(ZoneTickets.TicketTtl).AddSeconds(1), out _));
        Assert.Equal(
            ZoneTicketConsumeStatus.Ok,
            handoff.TryConsume(token, "hero", issued.AddSeconds(10), out _));
    }

    [Fact]
    public void Memory_store_wrong_account_does_not_consume()
    {
        var accounts = MemoryAccountStore.InMemory();
        var hero = SeedHero(accounts, Hero());
        SeedHero(accounts, Hero("other", id: 2));
        var handoff = new ZoneTicketStore(accounts, ZoneIdentity.Resolve());
        var now = DateTimeOffset.UnixEpoch.AddHours(1);
        string token = handoff.Issue(hero, now).Token;

        Assert.Equal(ZoneTicketConsumeStatus.Invalid, handoff.TryConsume(token, "other", now, out _));
        Assert.Equal(ZoneTicketConsumeStatus.Ok, handoff.TryConsume(token, "hero", now, out _));
    }

    [Fact]
    public void Memory_store_invalid_token_is_rejected()
    {
        var accounts = MemoryAccountStore.InMemory();
        var handoff = new ZoneTicketStore(accounts, ZoneIdentity.Resolve());
        Assert.Equal(
            ZoneTicketConsumeStatus.Invalid,
            handoff.TryConsume("not-a-token", "hero", DateTimeOffset.UnixEpoch, out _));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Postgres_one_hundred_parallel_consumes_yield_exactly_one_success()
    {
        using var db = PostgresTestSchema.Create();
        string account = "ht" + db.Suffix;
        using var store = db.OpenStore();
        var login = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()));
        Assert.True(login.Register(account, "secret1").Ok);
        var created = login.CreateHuman(account, "H" + db.Suffix, HumanClasses.Fighter);
        Assert.True(created.Ok, created.Message);
        var ticket = login.Select(account, created.Value!.Id);
        Assert.True(ticket.Ok, ticket.Message);

        var handoff = new ZoneTicketStore(store, ZoneIdentity.Resolve());
        var results = new ZoneTicketConsumeStatus[100];
        int next = 0;
        await Parallel.ForAsync(0, 100, async (_, ct) =>
        {
            _ = ct;
            int i = Interlocked.Increment(ref next) - 1;
            await Task.CompletedTask;
            results[i] = handoff.TryConsume(ticket.Value!.Token, account, DateTimeOffset.UtcNow, out _);
        });

        Assert.Equal(1, results.Count(s => s == ZoneTicketConsumeStatus.Ok));
        Assert.Equal(99, results.Count(s => s == ZoneTicketConsumeStatus.Invalid));

        long consumed = db.ScalarLong(
            "SELECT count(*) FROM zone_tickets WHERE consumed_at IS NOT NULL");
        Assert.Equal(1, consumed);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Postgres_reopened_store_still_refuses_replay_after_zone_restart()
    {
        using var db = PostgresTestSchema.Create();
        string account = "htr" + db.Suffix;
        string token;
        using (var store = db.OpenStore())
        {
            var login = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()));
            Assert.True(login.Register(account, "secret1").Ok);
            var created = login.CreateHuman(account, "R" + db.Suffix, HumanClasses.Fighter);
            Assert.True(created.Ok, created.Message);
            var ticket = login.Select(account, created.Value!.Id);
            Assert.True(ticket.Ok, ticket.Message);
            token = ticket.Value!.Token;
            var handoff = new ZoneTicketStore(store, ZoneIdentity.Resolve());
            Assert.Equal(ZoneTicketConsumeStatus.Ok, handoff.TryConsume(token, account, DateTimeOffset.UtcNow, out _));
        }

        using var reopened = db.OpenStore();
        var replay = new ZoneTicketStore(reopened, ZoneIdentity.Resolve());
        Assert.Equal(ZoneTicketConsumeStatus.Invalid, replay.TryConsume(token, account, DateTimeOffset.UtcNow, out _));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Postgres_wrong_zone_then_correct_zone_still_works()
    {
        using var db = PostgresTestSchema.Create();
        string account = "htz" + db.Suffix;
        using var store = db.OpenStore();
        var login = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()));
        Assert.True(login.Register(account, "secret1").Ok);
        var created = login.CreateHuman(account, "Z" + db.Suffix, HumanClasses.Fighter);
        Assert.True(created.Ok, created.Message);
        var ticket = login.Select(account, created.Value!.Id);
        Assert.True(ticket.Ok, ticket.Message);
        var wrongZone = new ZoneTicketStore(store, "zone-other");
        Assert.Equal(
            ZoneTicketConsumeStatus.Invalid,
            wrongZone.TryConsume(ticket.Value!.Token, account, DateTimeOffset.UtcNow, out _));
        var rightZone = new ZoneTicketStore(store, ZoneIdentity.Resolve());
        Assert.Equal(
            ZoneTicketConsumeStatus.Ok,
            rightZone.TryConsume(ticket.Value.Token, account, DateTimeOffset.UtcNow, out var consumed));
        Assert.Equal(created.Value.Id, consumed!.CharacterId);
    }
}