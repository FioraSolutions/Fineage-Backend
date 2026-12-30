using System.Text.Json;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login;
using Fineage.Net.Host;
using Fineage.Testing.Postgres;
using Npgsql;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>FIN-495 / #1448: Login reads clan state from normalized SQL, not stale <c>store_snapshot</c> memory.</summary>
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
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
    public void Zone_cannot_boot_until_login_sets_clan_world_imported()
    {
        using var db = PostgresTestSchema.Create();
        using (var login = db.OpenStore())
        {
            _ = login;
        }

        MarkSnapshotImportedOnly(db);
        db.Execute("DELETE FROM clans");
        db.Execute("DELETE FROM castles");
        db.Execute("DELETE FROM store_meta WHERE key = 'clan_world_imported'");

        var ex = Assert.Throws<InvalidOperationException>(() => db.OpenStoreAsZoneRole());
        Assert.Contains("clan_world_imported", ex.Message, StringComparison.Ordinal);

        using (var loginImport = db.OpenStore())
            _ = loginImport;

        using (var zone = db.OpenStoreAsZoneRole())
            Assert.Equal(InterludeCastleCatalog.CastleIds.Length, zone.ListCastles().Count);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Legacy_clan_and_owned_castle_import_when_zone_starts_after_login()
    {
        using var db = PostgresTestSchema.Create();
        string clanName = "Legacy" + db.Suffix;
        using (var login = db.OpenStore())
        {
            _ = login;
        }

        SeedLegacyClanAndCastleSnapshotOnly(db, clanName, clanId: 7, castleId: 1);

        using (var loginImport = db.OpenStore())
        {
            Assert.NotNull(loginImport.FindClan(7));
            Assert.Equal(clanName, loginImport.FindClan(7)!.Name);
        }

        using (var zone = db.OpenStoreAsZoneRole())
        {
            var castle = Assert.Single(zone.ListCastles(), c => c.Id == 1);
            Assert.Equal(7, castle.OwnerClanId);
        }

        string payload = db.ScalarText("SELECT payload::text FROM store_snapshot WHERE id = 1") ?? "";
        Assert.Contains(clanName, payload, StringComparison.Ordinal);
        using (var doc = JsonDocument.Parse(payload))
        {
            int owner = doc.RootElement.GetProperty("castles").EnumerateArray()
                .First(c => c.GetProperty("id").GetInt32() == 1)
                .GetProperty("ownerClanId").GetInt32();
            Assert.Equal(7, owner);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Legacy_clan_and_castle_import_with_login_and_zone_boot_together()
    {
        using var db = PostgresTestSchema.Create();
        string clanName = "Both" + db.Suffix;
        using (var login = db.OpenStore())
        {
            _ = login;
        }

        SeedLegacyClanAndCastleSnapshotOnly(db, clanName, clanId: 8, castleId: 2);

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception? zoneError = null;
        var loginTask = Task.Run(() =>
        {
            start.Task.Wait();
            using var store = db.OpenStore();
            return store.FindClan(8)?.Name;
        });
        var zoneTask = Task.Run(() =>
        {
            start.Task.Wait();
            try
            {
                using var zone = db.OpenStoreAsZoneRole();
                return zone.ListCastles().FirstOrDefault(c => c.Id == 2).OwnerClanId;
            }
            catch (InvalidOperationException ex)
            {
                zoneError = ex;
                return 0;
            }
        });

        start.SetResult();
        Task.WaitAll(loginTask, zoneTask);

        Assert.Equal(clanName, loginTask.Result);
        if (zoneError != null)
        {
            using var zoneAfter = db.OpenStoreAsZoneRole();
            Assert.Equal(8, zoneAfter.ListCastles().First(c => c.Id == 2).OwnerClanId);
        }
        else
        {
            Assert.Equal(8, zoneTask.Result);
        }

        Assert.Equal(1, db.ScalarLong("SELECT count(*) FROM clans WHERE id = 8"));
        Assert.Equal(8L, db.ScalarLong("SELECT owner_clan_id FROM castles WHERE id = 2"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Fresh_database_backfill_seeds_nine_static_castles_for_zone()
    {
        using var db = PostgresTestSchema.Create();
        using (var login = db.OpenStore())
        {
            _ = login;
        }

        Assert.Equal(InterludeCastleCatalog.CastleIds.Length, db.ScalarLong("SELECT count(*) FROM castles"));

        using (var zone = db.OpenStoreAsZoneRole())
        {
            Assert.Equal(InterludeCastleCatalog.CastleIds.Length, zone.ListCastles().Count);
            foreach (int id in InterludeCastleCatalog.CastleIds)
                Assert.Contains(zone.ListCastles(), c => c.Id == id);
        }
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
            var leaderDelete = service.Delete(account, characterId: leaderId);
            Assert.False(leaderDelete.Ok);
            Assert.Contains("leader", leaderDelete.Message, StringComparison.OrdinalIgnoreCase);

            int leaderSlot = service.List(account).Value!.ToList().FindIndex(c => c.Id == leaderId);
            Assert.True(leaderSlot >= 0);
            var wireStyleDelete = service.Delete(account, slot: leaderSlot, characterId: leaderId);
            Assert.False(wireStyleDelete.Ok);
            Assert.Contains("leader", wireStyleDelete.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Same_open_login_instance_sees_zone_clan_mutations_without_reopen()
    {
        using var db = PostgresTestSchema.Create();
        string account = "stay" + db.Suffix;
        string clanName = "Stay" + db.Suffix;
        int leaderId;
        using (var login = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                account, "S", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var leader, level: 40));
            leaderId = leader!.Id;

            using (var zone = db.OpenStoreAsZoneRole())
            {
                var clan = zone.InsertClan(
                    new ClanRecord(0, clanName, 4, leaderId, 0, 0, 0,
                        [new ClanMemberRecord(leaderId, account, "S", HumanClasses.Fighter, 40, 0)]),
                    new CharacterClanState(account, leaderId, 0, 0, 0));
                Assert.NotNull(clan);
                var live = login.FindClan(clan!.Id);
                Assert.NotNull(live);
                Assert.Equal(clanName, live!.Name);
            }
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void ClanDeleteBlock_tracks_leadership_transfer_and_clan_dissolve()
    {
        using var db = PostgresTestSchema.Create();
        string account = "blk" + db.Suffix;
        string memberAccount = "blk2" + db.Suffix;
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

            using (var zone = db.OpenStoreAsZoneRole())
            {
                var clan = zone.InsertClan(
                    new ClanRecord(0, "Blk" + db.Suffix, 4, leaderId, 0, 0, 0,
                        [
                            new ClanMemberRecord(leaderId, account, "L", HumanClasses.Fighter, 40, 0),
                            new ClanMemberRecord(memberId, memberAccount, "M", HumanClasses.Fighter, 20, 0)
                        ]),
                    new CharacterClanState(account, leaderId, 0, 0, 0));
                clanId = clan!.Id;

                var transferred = clan with { LeaderId = memberId };
                Assert.True(zone.UpdateClan(transferred, [
                    new CharacterClanState(account, leaderId, clanId, 0, 0),
                    new CharacterClanState(memberAccount, memberId, clanId, 0, 0)
                ]));
            }

            Assert.Equal(
                memberId.ToString(),
                db.ScalarText(
                    "SELECT payload->>'leaderId' FROM clans WHERE id = @id",
                    ("id", clanId)));

            var service = new LoginService(
                login,
                new ZoneTicketStore(login, ZoneIdentity.Resolve()),
                WorldStatePunishments.Gate(login),
                LoginServiceDependencies.Create(TimeProvider.System));

            var newLeaderDelete = service.Delete(memberAccount, characterId: memberId);
            Assert.False(newLeaderDelete.Ok);
            Assert.Equal("A clan leader cannot be deleted.", newLeaderDelete.Message);

            var formerLeaderDelete = service.Delete(account, characterId: leaderId);
            Assert.False(formerLeaderDelete.Ok);
            Assert.Equal("A clan member cannot be deleted.", formerLeaderDelete.Message);

            using (var zone = db.OpenStoreAsZoneRole())
            {
                Assert.True(zone.DeleteClan(clanId, [
                    new CharacterClanState(account, leaderId, 0, 0, 0),
                    new CharacterClanState(memberAccount, memberId, 0, 0, 0)
                ]));
            }

            var afterDissolve = service.Delete(account, characterId: leaderId);
            Assert.True(afterDissolve.Ok);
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
    public void TryHardDelete_waits_while_clan_row_is_locked_for_update()
    {
        using var db = PostgresTestSchema.Create();
        string account = "lock" + db.Suffix;
        int leaderId;
        int clanId;
        using (var login = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                account, "L", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var leader, level: 40));
            leaderId = leader!.Id;
        }

        using (var zone = db.OpenStoreAsZoneRole())
        {
            var clan = zone.InsertClan(
                new ClanRecord(0, "Lock" + db.Suffix, 4, leaderId, 0, 0, 0,
                    [new ClanMemberRecord(leaderId, account, "L", HumanClasses.Fighter, 40, 0)]),
                new CharacterClanState(account, leaderId, 0, 0, 0));
            clanId = clan!.Id;
        }

        using var hold = db.OpenConnection();
        using var holdTx = hold.BeginTransaction();
        using (var cmd = hold.CreateCommand())
        {
            cmd.Transaction = holdTx;
            cmd.CommandText = "SELECT id FROM clans WHERE id = @id FOR UPDATE";
            cmd.Parameters.AddWithValue("id", clanId);
            Assert.NotNull(cmd.ExecuteScalar());
        }

        using var loginStore = db.OpenStore();
        var deleteTask = Task.Run(() => loginStore.TryHardDelete(account, leaderId));
        Assert.False(deleteTask.Wait(TimeSpan.FromMilliseconds(400)));
        holdTx.Commit();
        Assert.False(deleteTask.GetAwaiter().GetResult());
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
    public void Empty_clan_sql_keeps_nine_row_static_castle_catalog()
    {
        using var db = PostgresTestSchema.Create();
        using (var login = db.OpenStore())
        {
            _ = login;
        }

        db.Execute("DELETE FROM clans");
        db.Execute("DELETE FROM siege_clans");
        db.Execute("UPDATE castles SET owner_clan_id = 0, treasury = 0, tax_percent = 0");

        Assert.Equal(0, db.ScalarLong("SELECT count(*) FROM clans"));
        Assert.Equal(InterludeCastleCatalog.CastleIds.Length, db.ScalarLong("SELECT count(*) FROM castles"));
        Assert.Equal(0L, db.ScalarLong("SELECT owner_clan_id FROM castles WHERE id = 1"));

        using (var zone = db.OpenStoreAsZoneRole())
            Assert.Equal(InterludeCastleCatalog.CastleIds.Length, zone.ListCastles().Count);
    }

    static void SeedLegacyClanAndCastleSnapshotOnly(PostgresTestSchema db, string clanName, int clanId, int castleId)
    {
        MarkSnapshotImportedOnly(db);
        db.Execute("DELETE FROM clans");
        db.Execute("DELETE FROM castles");
        db.Execute("DELETE FROM siege_clans");
        db.Execute("DELETE FROM store_meta WHERE key = 'clan_world_imported'");

        string clanJson = $$"""
            {"id":{{clanId}},"name":"{{clanName}}","level":4,"leaderId":1,"crestId":0,
            "dissolvingExpiryUnixMs":0,"charPenaltyExpiryUnixMs":0,"castleId":{{castleId}},
            "members":[{"characterId":1,"account":"a","name":"n","classId":0,"level":1,"pledgeType":0}]}
            """;
        string castleJson = $$"""
            {"id":{{castleId}},"ownerClanId":{{clanId}},"taxPercent":0,"siegeUnixMs":0,
            "registrationClosed":false,"scheduleAccepted":false,"inProgress":false,"endsUnixMs":0,"treasury":0}
            """;
        db.Execute(
            """
            UPDATE store_snapshot SET payload =
                jsonb_set(
                    jsonb_set(payload, '{clans}', @clans::jsonb, true),
                    '{castles}', @castles::jsonb, true)
            WHERE id = 1
            """,
            ("clans", $"[{clanJson}]"),
            ("castles", $"[{castleJson}]"));
    }
}

/// <summary>Refusal paths leave SQL and memory unchanged (#1458 review).</summary>
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class LoginClanWriteRefusalTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public void InsertClan_refusal_leaves_sql_and_memory_unchanged()
    {
        using var db = PostgresTestSchema.Create();
        string account = "ins" + db.Suffix;
        int charId;
        using (var login = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(account, "h", "s", 1, null));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                account, "C", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var ch, level: 10));
            charId = ch!.Id;
        }

        long clansBefore = db.ScalarLong("SELECT count(*) FROM clans");
        using (var zone = db.OpenStoreAsZoneRole())
        {
            Assert.Null(zone.InsertClan(new ClanRecord(0, "", 0, 0, 0, 0, 0, []), new CharacterClanState(account, charId, 0, 0, 0)));
            Assert.Empty(zone.ListClans());
        }

        Assert.Equal(clansBefore, db.ScalarLong("SELECT count(*) FROM clans"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void UpdateClan_missing_clan_leaves_sql_unchanged()
    {
        using var db = PostgresTestSchema.Create();
        using (var login = db.OpenStore())
        {
            _ = login;
        }

        long clansBefore = db.ScalarLong("SELECT count(*) FROM clans");
        using (var zone = db.OpenStoreAsZoneRole())
        {
            Assert.False(zone.UpdateClan(
                new ClanRecord(999, "n", 0, 0, 0, 0, 0, []),
                []));
        }

        Assert.Equal(clansBefore, db.ScalarLong("SELECT count(*) FROM clans"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void DeleteClan_missing_clan_leaves_sql_unchanged()
    {
        using var db = PostgresTestSchema.Create();
        using (var login = db.OpenStore())
        {
            _ = login;
        }

        long clansBefore = db.ScalarLong("SELECT count(*) FROM clans");
        using (var zone = db.OpenStoreAsZoneRole())
            Assert.False(zone.DeleteClan(999, []));

        Assert.Equal(clansBefore, db.ScalarLong("SELECT count(*) FROM clans"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void TrySetCharacterClanState_missing_character_leaves_sql_unchanged()
    {
        using var db = PostgresTestSchema.Create();
        using (var login = db.OpenStore())
        {
            _ = login;
        }

        using (var zone = db.OpenStoreAsZoneRole())
            Assert.False(zone.TrySetCharacterClanState(new CharacterClanState("none", 12345, 0, 0, 0)));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void InsertClan_sql_mirror_failure_reverts_memory_without_sql_row()
    {
        using var db = PostgresTestSchema.Create();
        string account = "fail" + db.Suffix;
        string clanName = "Fail" + db.Suffix;
        int leaderId;
        using (var login = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                account, "F", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var leader, level: 40));
            leaderId = leader!.Id;
        }

        try
        {
            PostgresPersistenceTestHooks.TestFailClanUpsert.Value = true;
            using (var zone = db.OpenStoreAsZoneRole())
            {
                Assert.Throws<InvalidOperationException>(() => zone.InsertClan(
                    new ClanRecord(0, clanName, 4, leaderId, 0, 0, 0,
                        [new ClanMemberRecord(leaderId, account, "F", HumanClasses.Fighter, 40, 0)]),
                    new CharacterClanState(account, leaderId, 0, 0, 0)));
                Assert.Null(zone.FindClanByName(clanName));
            }

            Assert.Equal(0, db.ScalarLong("SELECT count(*) FROM clans WHERE lower(name) = lower(@n)", ("n", clanName)));
        }
        finally
        {
            PostgresPersistenceTestHooks.TestFailClanUpsert.Value = false;
        }
    }
}