using System.Text.Json;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Punishment;
using Fineage.Login;
using Fineage.Testing.Postgres;
using Npgsql;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Login.Tests;

/// <summary>Opaque Login→Zone handoff tickets (SEC-3 #1308).</summary>
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class HandoffConsumeTests
{
    static CharacterRecord Hero(string account = "hero", int id = 1, string name = "HeroOne") =>
        new(
            Id: id,
            Name: name,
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

    static long ConsumedTicketCount(PostgresTestSchema db, string account) =>
        db.ScalarLong(
            "SELECT count(*) FROM zone_tickets WHERE consumed_at IS NOT NULL AND lower(account_id) = lower(@account)",
            ("account", account));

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
        SeedHero(accounts, Hero("other", id: 2, name: "HeroTwo"));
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
        var login = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(login.Register(account, "secretsecret1").Ok);
        var created = login.CreateHuman(account, "H" + db.Suffix, HumanClasses.Fighter);
        Assert.True(created.Ok, created.Message);
        var ticket = login.Select(account, created.Value!.Id);
        Assert.True(ticket.Ok, ticket.Message);

        var handoff = new ZoneTicketStore(store, ZoneIdentity.Resolve());
        var results = new ZoneTicketConsumeStatus[100];
        await Parallel.ForAsync(0, 100, async (i, ct) =>
        {
            _ = ct;
            await Task.CompletedTask;
            results[i] = handoff.TryConsume(ticket.Value!.Token, account, DateTimeOffset.UtcNow, out _);
        });

        Assert.Equal(1, results.Count(s => s == ZoneTicketConsumeStatus.Ok));
        Assert.Equal(99, results.Count(s => s == ZoneTicketConsumeStatus.Invalid));

        Assert.Equal(1, ConsumedTicketCount(db, account));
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
            var login = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
            Assert.True(login.Register(account, "secretsecret1").Ok);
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
        var login = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(login.Register(account, "secretsecret1").Ok);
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

    [Fact]
    public void Memory_store_ban_after_issue_leaves_ticket_unconsumed()
    {
        var accounts = MemoryAccountStore.InMemory();
        var hero = SeedHero(accounts, Hero());
        var handoff = new ZoneTicketStore(accounts, ZoneIdentity.Resolve());
        var now = DateTimeOffset.UnixEpoch.AddHours(1);
        string token = handoff.Issue(hero, now).Token;

        var snapshot = new PunishmentSnapshot
        {
            Rows =
            [
                new PunishmentRow
                {
                    Key = "hero",
                    Affect = PunishmentAffect.Account,
                    Type = PunishmentType.Ban,
                    Reason = "Policy"
                }
            ]
        };
        accounts.CommitEconomy([], [], [
            new WorldStateDocument(
                PunishmentStateJson.System,
                PunishmentStateJson.SchemaVersion,
                2,
                JsonSerializer.Serialize(snapshot, PunishmentStateJson.Options))]);

        Assert.Equal(ZoneTicketConsumeStatus.AccountBanned, handoff.TryConsume(token, "hero", now, out _));
        accounts.CommitEconomy([], [], [
            new WorldStateDocument(
                PunishmentStateJson.System,
                PunishmentStateJson.SchemaVersion,
                3,
                JsonSerializer.Serialize(new PunishmentSnapshot { Rows = [] }, PunishmentStateJson.Options))]);
        Assert.Equal(ZoneTicketConsumeStatus.Ok, handoff.TryConsume(token, "hero", now, out _));
    }

    [Fact]
    public void Memory_store_pending_delete_after_issue_does_not_consume()
    {
        var accounts = MemoryAccountStore.InMemory();
        var hero = SeedHero(accounts, Hero());
        var handoff = new ZoneTicketStore(accounts, ZoneIdentity.Resolve());
        var now = DateTimeOffset.UnixEpoch.AddHours(1);
        string token = handoff.Issue(hero, now).Token;
        Assert.True(accounts.TrySetDeleteAt("hero", hero.Id, now.AddDays(7)));

        Assert.Equal(ZoneTicketConsumeStatus.Invalid, handoff.TryConsume(token, "hero", now, out _));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Postgres_ban_after_issue_leaves_ticket_unconsumed_then_succeeds_after_unban()
    {
        using var db = PostgresTestSchema.Create();
        string account = "htb" + db.Suffix;
        using var store = db.OpenStore();
        var login = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(login.Register(account, "secretsecret1").Ok);
        var created = login.CreateHuman(account, "B" + db.Suffix, HumanClasses.Fighter);
        Assert.True(created.Ok, created.Message);
        var ticket = login.Select(account, created.Value!.Id);
        Assert.True(ticket.Ok, ticket.Message);

        var snapshot = new PunishmentSnapshot
        {
            Rows =
            [
                new PunishmentRow
                {
                    Key = account,
                    Affect = PunishmentAffect.Account,
                    Type = PunishmentType.Ban,
                    Reason = "Suspended"
                }
            ]
        };
        store.CommitEconomy([], [], [
            new WorldStateDocument(
                PunishmentStateJson.System,
                PunishmentStateJson.SchemaVersion,
                2,
                JsonSerializer.Serialize(snapshot, PunishmentStateJson.Options))]);

        var handoff = new ZoneTicketStore(store, ZoneIdentity.Resolve());
        Assert.Equal(ZoneTicketConsumeStatus.AccountBanned, handoff.TryConsume(ticket.Value!.Token, account, DateTimeOffset.UtcNow, out _));
        Assert.Equal(0, ConsumedTicketCount(db, account));

        store.CommitEconomy([], [], [
            new WorldStateDocument(
                PunishmentStateJson.System,
                PunishmentStateJson.SchemaVersion,
                3,
                JsonSerializer.Serialize(new PunishmentSnapshot { Rows = [] }, PunishmentStateJson.Options))]);

        Assert.Equal(ZoneTicketConsumeStatus.Ok, handoff.TryConsume(ticket.Value.Token, account, DateTimeOffset.UtcNow, out _));
        Assert.Equal(1, ConsumedTicketCount(db, account));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Postgres_missing_punishment_state_throws_and_leaves_ticket_unconsumed()
    {
        using var db = PostgresTestSchema.Create();
        string account = "htp" + db.Suffix;
        using var store = db.OpenStore();
        var login = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(login.Register(account, "secretsecret1").Ok);
        var created = login.CreateHuman(account, "P" + db.Suffix, HumanClasses.Fighter);
        Assert.True(created.Ok, created.Message);
        var ticket = login.Select(account, created.Value!.Id);
        Assert.True(ticket.Ok, ticket.Message);

        db.Execute(
            "DELETE FROM world_state WHERE system = @system",
            ("system", PunishmentStateJson.System));

        var handoff = new ZoneTicketStore(store, ZoneIdentity.Resolve());
        var ex = Assert.Throws<PostgresException>(() =>
            handoff.TryConsume(ticket.Value!.Token, account, DateTimeOffset.UtcNow, out _));
        Assert.Contains(PunishmentStateJson.System, ex.Message, StringComparison.Ordinal);
        Assert.Equal(0, ConsumedTicketCount(db, account));
    }

    [Fact]
    public void Memory_wire_blank_account_with_random_token_is_invalid_and_leaves_issued_ticket()
    {
        var accounts = MemoryAccountStore.InMemory();
        var hero = SeedHero(accounts, Hero());
        var handoff = new ZoneTicketStore(accounts, ZoneIdentity.Resolve());
        var now = DateTimeOffset.UnixEpoch.AddHours(1);
        string issued = handoff.Issue(hero, now).Token;
        string random = ZoneTickets.IssueToken();
        Assert.Equal(
            ZoneTicketConsumeStatus.Invalid,
            handoff.TryConsume(random, "  ", now, out _));
        Assert.Equal(ZoneTicketConsumeStatus.Ok, handoff.TryConsume(issued, "hero", now, out _));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Postgres_wire_blank_account_with_random_token_is_invalid_and_leaves_issued_ticket()
    {
        using var db = PostgresTestSchema.Create();
        string account = "htw" + db.Suffix;
        using var store = db.OpenStore();
        var login = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(login.Register(account, "secretsecret1").Ok);
        var created = login.CreateHuman(account, "W" + db.Suffix, HumanClasses.Fighter);
        Assert.True(created.Ok, created.Message);
        var ticket = login.Select(account, created.Value!.Id);
        Assert.True(ticket.Ok, ticket.Message);

        var handoff = new ZoneTicketStore(store, ZoneIdentity.Resolve());
        string random = ZoneTickets.IssueToken();
        Assert.Equal(
            ZoneTicketConsumeStatus.Invalid,
            handoff.TryConsume(random, "  ", DateTimeOffset.UtcNow, out _));
        Assert.Equal(0, ConsumedTicketCount(db, account));
        Assert.Equal(
            ZoneTicketConsumeStatus.Ok,
            handoff.TryConsume(ticket.Value!.Token, account, DateTimeOffset.UtcNow, out _));
        Assert.Equal(1, ConsumedTicketCount(db, account));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Postgres_writer_parallel_consumes_on_separate_connections_yield_one_success()
    {
        using var db = PostgresTestSchema.Create();
        string account = "htpl" + db.Suffix;
        string zoneId = ZoneIdentity.Resolve();
        byte[] hash;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account, "W" + db.Suffix, HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale,
                out var created));
            string token = ZoneTickets.IssueToken();
            hash = ZoneTickets.HashToken(token);
            using var conn = db.OpenConnection();
            using var tx = conn.BeginTransaction();
            NormalizedStoreWriter.IssueZoneTicket(conn, tx, hash, account, created!.Id, zoneId);
            tx.Commit();
        }

        var results = new ZoneTicketConsumeStatus[100];
        await Parallel.ForAsync(0, 100, async (i, ct) =>
        {
            _ = ct;
            await Task.CompletedTask;
            using var conn = db.OpenConnection();
            results[i] = NormalizedStoreWriter.TryConsumeZoneTicket(conn, hash, account, zoneId, out _);
        });

        Assert.Equal(1, results.Count(s => s == ZoneTicketConsumeStatus.Ok));
        Assert.Equal(99, results.Count(s => s == ZoneTicketConsumeStatus.Invalid));
        Assert.Equal(1, ConsumedTicketCount(db, account));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Postgres_issue_persists_sha256_hash_only_not_plaintext_token()
    {
        using var db = PostgresTestSchema.Create();
        string account = "hts" + db.Suffix;
        using var store = db.OpenStore();
        var login = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(login.Register(account, "secretsecret1").Ok);
        var created = login.CreateHuman(account, "S" + db.Suffix, HumanClasses.Fighter);
        Assert.True(created.Ok, created.Message);
        var ticket = login.Select(account, created.Value!.Id);
        Assert.True(ticket.Ok, ticket.Message);
        string token = ticket.Value!.Token;
        byte[] hash = ZoneTickets.HashToken(token);

        Assert.Equal(
            0,
            db.ScalarLong(
                "SELECT count(*) FROM zone_tickets WHERE encode(token_hash, 'hex') = @hex",
                ("hex", token)));
        Assert.Equal(
            1,
            db.ScalarLong(
                "SELECT count(*) FROM zone_tickets WHERE token_hash = @hash",
                ("hash", hash)));
    }

    [Fact]
    public void Issue_zone_ticket_rejects_blank_zone_id_like_ZoneTicketStore()
    {
        var accounts = MemoryAccountStore.InMemory();
        var hero = SeedHero(accounts, Hero());
        string token = ZoneTickets.IssueToken();
        var ex = Assert.Throws<ArgumentException>(() =>
            accounts.IssueZoneTicket(hero, token, DateTimeOffset.UnixEpoch, "  "));
        Assert.Contains("zone id", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Postgres_pending_delete_character_after_issue_does_not_consume_ticket()
    {
        using var db = PostgresTestSchema.Create();
        string account = "htd" + db.Suffix;
        using var store = db.OpenStore();
        var login = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(login.Register(account, "secretsecret1").Ok);
        var created = login.CreateHuman(account, "D" + db.Suffix, HumanClasses.Fighter);
        Assert.True(created.Ok, created.Message);
        var ticket = login.Select(account, created.Value!.Id);
        Assert.True(ticket.Ok, ticket.Message);
        Assert.True(store.TrySetDeleteAt(account, created.Value.Id, DateTimeOffset.UtcNow.AddDays(7)));

        var handoff = new ZoneTicketStore(store, ZoneIdentity.Resolve());
        Assert.Equal(ZoneTicketConsumeStatus.Invalid, handoff.TryConsume(ticket.Value!.Token, account, DateTimeOffset.UtcNow, out _));
        Assert.Equal(0, ConsumedTicketCount(db, account));
    }
}