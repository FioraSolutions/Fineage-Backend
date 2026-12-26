using System.Text.Json;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login;
using Fineage.Net.Host;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>FIN-495 / #1448: Login reads clan state from normalized SQL, not stale <c>store_snapshot</c> memory.</summary>
public sealed class LoginClanSqlSync1448Tests
{
    static void MarkSnapshotImportedOnly(PostgresTestSchema db)
    {
        db.Execute("DELETE FROM store_meta WHERE key IN ('clan_world_imported', 'snapshot_imported')");
        db.Execute(
            "INSERT INTO store_meta (key, value_bigint) VALUES ('snapshot_imported', 1) ON CONFLICT DO NOTHING");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Upgrade_import_sql_clans_win_when_newer_than_snapshot_and_sets_marker()
    {
        using var db = PostgresTestSchema.Create();
        string clanName = "SqlWins" + db.Suffix;
        using (var login = db.OpenStore())
        {
            _ = login;
        }

        MarkSnapshotImportedOnly(db);
        db.Execute("DELETE FROM store_meta WHERE key = 'clan_world_imported'");

        const string stalePayload = """{"id":1,"name":"Stale","level":1,"leaderId":1,"crestId":0,"members":[]}""";
        string livePayload =
            $$"""{"id":1,"name":"{{clanName}}","level":5,"leaderId":1,"crestId":0,"members":[]}""";

        db.Execute(
            """
            INSERT INTO clans (id, name, payload) VALUES (1, @name, @payload::jsonb)
            ON CONFLICT (id) DO UPDATE SET name = excluded.name, payload = excluded.payload
            """,
            ("name", clanName),
            ("payload", livePayload));

        db.Execute(
            """
            UPDATE store_snapshot SET payload = jsonb_set(payload, '{clans}', @clans::jsonb, true)
            WHERE id = 1
            """,
            ("clans", $"[{stalePayload}]"));

        using (var loginAgain = db.OpenStore())
        {
            var clan = loginAgain.FindClan(1);
            Assert.NotNull(clan);
            Assert.Equal(clanName, clan!.Name);
            Assert.Equal(5, clan.Level);
        }

        Assert.True(db.ScalarLong("SELECT count(*) FROM store_meta WHERE key = 'clan_world_imported'") > 0);
        Assert.Equal(clanName, db.ScalarText("SELECT name FROM clans WHERE id = 1"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Upgrade_import_pulls_clans_from_snapshot_when_sql_empty()
    {
        using var db = PostgresTestSchema.Create();
        string clanName = "SnapClan" + db.Suffix;
        using (var login = db.OpenStore())
        {
            _ = login;
        }

        MarkSnapshotImportedOnly(db);
        db.Execute("DELETE FROM clans");
        db.Execute("DELETE FROM store_meta WHERE key = 'clan_world_imported'");

        string clanJson =
            $$"""{"id":2,"name":"{{clanName}}","level":3,"leaderId":9,"crestId":0,"dissolvingExpiryUnixMs":0,"charPenaltyExpiryUnixMs":0,"castleId":0,"members":[]}""";
        db.Execute(
            """
            UPDATE store_snapshot SET payload = jsonb_set(payload, '{clans}', @clans::jsonb, true)
            WHERE id = 1
            """,
            ("clans", $"[{clanJson}]"));

        using (var loginAgain = db.OpenStore())
        {
            var clan = loginAgain.FindClan(2);
            Assert.NotNull(clan);
            Assert.Equal(clanName, clan!.Name);
        }

        Assert.Equal(1, db.ScalarLong("SELECT count(*) FROM clans"));
        Assert.True(db.ScalarLong("SELECT count(*) FROM store_meta WHERE key = 'clan_world_imported'") > 0);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void When_clan_world_marker_set_empty_sql_does_not_reimport_from_snapshot()
    {
        using var db = PostgresTestSchema.Create();
        using (var login = db.OpenStore())
        {
            _ = login;
        }

        db.Execute("DELETE FROM clans");
        Assert.True(db.ScalarLong("SELECT count(*) FROM store_meta WHERE key = 'clan_world_imported'") > 0);

        string clanJson = """{"id":99,"name":"Ghost","level":1,"leaderId":1,"crestId":0,"members":[]}""";
        db.Execute(
            """
            UPDATE store_snapshot SET payload = jsonb_set(payload, '{clans}', @clans::jsonb, true)
            WHERE id = 1
            """,
            ("clans", $"[{clanJson}]"));

        using (var loginAgain = db.OpenStore())
            Assert.Null(loginAgain.FindClan(99));

        Assert.Equal(0, db.ScalarLong("SELECT count(*) FROM clans"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Concurrent_login_and_zone_boot_run_exactly_one_upgrade_import()
    {
        using var db = PostgresTestSchema.Create();
        using (var login = db.OpenStore())
        {
            _ = login;
        }

        MarkSnapshotImportedOnly(db);
        db.Execute("DELETE FROM clans");
        db.Execute("DELETE FROM store_meta WHERE key = 'clan_world_imported'");

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int completed = 0;
        var tasks = new[]
        {
            Task.Run(() =>
            {
                start.Task.Wait();
                using var store = db.OpenStore();
                Interlocked.Increment(ref completed);
            }),
            Task.Run(() =>
            {
                start.Task.Wait();
                using var store = db.OpenStoreAsZoneRole();
                Interlocked.Increment(ref completed);
            }),
        };

        start.SetResult();
        Task.WaitAll(tasks);
        Assert.Equal(2, completed);
        Assert.Equal(1, db.ScalarLong("SELECT count(*) FROM store_meta WHERE key = 'clan_world_imported'"));
        Assert.Equal(InterludeCastleCatalog.CastleIds.Length, db.ScalarLong("SELECT count(*) FROM castles"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Zone_clan_writes_visible_to_login_find_clan_and_delete_block()
    {
        using var db = PostgresTestSchema.Create();
        string account = "lead" + db.Suffix;
        string memberAccount = "mem" + db.Suffix;
        string clanName = "Live" + db.Suffix;
        int leaderId;
        int memberId;
        int clanId;

        using (var login = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(memberAccount, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                account, "L", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var leader, level: 40));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                memberAccount, "M", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var member, level: 20));
            leaderId = leader!.Id;
            memberId = member!.Id;
        }

        using (var zone = db.OpenStoreAsZoneRole())
        {
            var clan = zone.InsertClan(
                new ClanRecord(
                    0,
                    clanName,
                    4,
                    leaderId,
                    0,
                    0,
                    0,
                    [
                        new ClanMemberRecord(leaderId, account, "L", HumanClasses.Fighter, 40, 0),
                        new ClanMemberRecord(memberId, memberAccount, "M", HumanClasses.Fighter, 20, 0)
                    ]),
                new CharacterClanState(account, leaderId, 0, 0, 0));
            Assert.NotNull(clan);
            clanId = clan!.Id;
        }

        using (var loginRead = db.OpenStore())
        {
            var found = loginRead.FindClan(clanId);
            Assert.NotNull(found);
            Assert.Equal(clanName, found!.Name);

            var service = new LoginService(
                loginRead,
                new ZoneTicketStore(loginRead, ZoneIdentity.Resolve()),
                WorldStatePunishments.Gate(loginRead),
                LoginServiceDependencies.Create(TimeProvider.System));
            var leaderDelete = service.Delete(account, leaderId);
            Assert.False(leaderDelete.Ok);
            Assert.Contains("leader", leaderDelete.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void TryHardDelete_locks_clan_row_and_refuses_leader()
    {
        using var db = PostgresTestSchema.Create();
        string account = "del" + db.Suffix;
        int leaderId;
        using (var login = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                account, "D", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var leader, level: 40));
            leaderId = leader!.Id;
        }

        using (var zone = db.OpenStoreAsZoneRole())
        {
            Assert.NotNull(zone.InsertClan(
                new ClanRecord(0, "Del" + db.Suffix, 4, leaderId, 0, 0, 0,
                    [new ClanMemberRecord(leaderId, account, "D", HumanClasses.Fighter, 40, 0)]),
                new CharacterClanState(account, leaderId, 0, 0, 0)));
        }

        using (var login = db.OpenStore())
            Assert.False(login.TryHardDelete(account, leaderId));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Store_snapshot_backup_reflects_zone_clan_sql_after_login_open()
    {
        using var db = PostgresTestSchema.Create();
        string account = "snap" + db.Suffix;
        string clanName = "SnapZ" + db.Suffix;
        int leaderId;
        int clanId;

        using (var login = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                account, "S", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var leader, level: 40));
            leaderId = leader!.Id;
        }

        using (var zone = db.OpenStoreAsZoneRole())
        {
            var clan = zone.InsertClan(
                new ClanRecord(0, clanName, 4, leaderId, 0, 0, 0,
                    [new ClanMemberRecord(leaderId, account, "S", HumanClasses.Fighter, 40, 0)]),
                new CharacterClanState(account, leaderId, 0, 0, 0));
            clanId = clan!.Id;
        }

        using (db.OpenStore())
        {
        }

        string payload = db.ScalarText("SELECT payload::text FROM store_snapshot WHERE id = 1") ?? "";
        using var doc = JsonDocument.Parse(payload);
        var clans = doc.RootElement.GetProperty("clans");
        Assert.Contains(clans.EnumerateArray(), c => c.GetProperty("id").GetInt32() == clanId
                                                     && c.GetProperty("name").GetString() == clanName);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Clear_dynamic_clan_world_keeps_static_castle_catalog()
    {
        using var db = PostgresTestSchema.Create();
        using (var login = db.OpenStore())
        {
            _ = login;
        }

        using (var conn = db.OpenConnection())
        using (var tx = conn.BeginTransaction())
        {
            NormalizedStoreWriter.ClearDynamicClanWorldState(conn, tx);
            tx.Commit();
        }

        Assert.Equal(0, db.ScalarLong("SELECT count(*) FROM clans"));
        Assert.Equal(InterludeCastleCatalog.CastleIds.Length, db.ScalarLong("SELECT count(*) FROM castles"));
        Assert.Equal(0, db.ScalarLong("SELECT count(*) FROM siege_clans"));
        foreach (int id in InterludeCastleCatalog.CastleIds)
            Assert.Equal(0L, db.ScalarLong("SELECT owner_clan_id FROM castles WHERE id = @id", ("id", id)));
    }
}