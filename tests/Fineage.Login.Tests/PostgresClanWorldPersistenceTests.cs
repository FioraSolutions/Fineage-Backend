using System.Globalization;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>SEC-12 follow-up: castle / manor / siegable clan hall state must survive zone restarts via normalized SQL.</summary>
public sealed class PostgresClanWorldPersistenceTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public void Zone_save_castle_siege_manor_and_siegable_hall_round_trips_after_restart()
    {
        using var db = PostgresTestSchema.Create();
        string account = "siege" + db.Suffix;
        string leaderName = "Lord" + db.Suffix;

        using (var login = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                account,
                leaderName,
                HumanClasses.Fighter,
                HumanClasses.RaceHuman,
                HumanClasses.SexMale,
                out var created,
                level: 40));
            var leaderId = created!.Id;
            using (var zone = db.OpenStoreAsZoneRole())
            {
                var clan = zone.InsertClan(
                    new ClanRecord(
                        0,
                        "Siege" + db.Suffix,
                        4,
                        leaderId,
                        0,
                        0,
                        0,
                        [new ClanMemberRecord(leaderId, account, leaderName, HumanClasses.Fighter, 40, 0)]),
                    new CharacterClanState(account, leaderId, 0, 0, 0));
                Assert.NotNull(clan);

                var castles = new[]
                {
                    new CastleSave(1, clan!.Id, 15, 1_700_000_000_000, false, true, false, 0, 9_876_543)
                };
                var siegeClans = new[] { new SiegeClanSave(1, clan.Id, 1) };
                var clanCastleIds = new Dictionary<int, int> { [clan.Id] = 1 };
                Assert.True(zone.SaveSiege(castles, siegeClans, clanCastleIds));

                var production = new[] { new ManorProductionSave(1, 5016, 100, 100, 50, false) };
                var procure = new[] { new ManorProcureSave(1, 1864, 200, 200, 10, 1, false) };
                Assert.True(zone.SaveManor(production, procure));

                var halls = new[] { new SiegableClanHallSave(34, clan.Id, 1_800_000_000_000, false, false, 0, [clan.Id], 0) };
                Assert.True(zone.SaveSiegableClanHalls(halls));
            }
        }

        using (var zoneAgain = db.OpenStoreAsZoneRole())
        {
            var castle = Assert.Single(zoneAgain.ListCastles());
            Assert.Equal(1, castle.Id);
            Assert.Equal(15, castle.TaxPercent);
            Assert.Equal(9_876_543, castle.Treasury);

            var siegeRow = Assert.Single(zoneAgain.ListSiegeClans());
            Assert.Equal(1, siegeRow.CastleId);

            Assert.Single(zoneAgain.ListManorProduction());
            Assert.Single(zoneAgain.ListManorProcure());

            var hall = Assert.Single(zoneAgain.ListSiegableClanHalls());
            Assert.Equal(34, hall.Id);
            Assert.Equal(zoneAgain.ListClans()[0].Id, hall.OwnerClanId);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Zone_cannot_open_uninitialized_empty_database()
    {
        using var db = PostgresTestSchema.Create();
        db.EnsureMigrated();
        db.Execute("DELETE FROM store_meta WHERE key = 'snapshot_imported'");

        var ex = Assert.Throws<InvalidOperationException>(() => db.OpenStoreAsZoneRole());
        Assert.Contains("Start Fineage.Login first", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void SaveSiege_sql_replace_rolls_back_when_mid_insert_fails()
    {
        using var db = PostgresTestSchema.Create();
        using (var login = db.OpenStore())
        {
            _ = login;
        }

        var initial = new[]
        {
            new CastleSave(1, 0, 0, 0, false, false, false, 0, 100),
            new CastleSave(2, 0, 0, 0, false, false, false, 0, 200),
            new CastleSave(3, 0, 0, 0, false, false, false, 0, 300),
        };
        var attempted = Enumerable.Range(1, 9)
            .Select(id => new CastleSave(id, 0, 0, 0, false, false, false, 0, id * 1_000))
            .ToArray();

        using (var zone = db.OpenStoreAsZoneRole())
        {
            Assert.True(zone.SaveSiege(initial, [], new Dictionary<int, int>()));
            Assert.Equal(3, db.ScalarLong("SELECT count(*) FROM castles"));
        }

        try
        {
            NormalizedStoreWriter.TestFailCastleInsertAfterCount = 4;
            using var zone = db.OpenStoreAsZoneRole();
            var ex = Assert.Throws<InvalidOperationException>(() =>
                zone.SaveSiege(attempted, [], new Dictionary<int, int>()));
            Assert.Contains("simulated failure", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            NormalizedStoreWriter.TestFailCastleInsertAfterCount = null;
        }

        Assert.Equal(3, db.ScalarLong("SELECT count(*) FROM castles"));
        Assert.Equal(100, db.ScalarLong("SELECT treasury FROM castles WHERE id = 1"));
        Assert.Equal(200, db.ScalarLong("SELECT treasury FROM castles WHERE id = 2"));
        Assert.Equal(300, db.ScalarLong("SELECT treasury FROM castles WHERE id = 3"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Clan_world_resync_replaces_stale_castles_from_store_snapshot()
    {
        using var db = PostgresTestSchema.Create();
        db.EnsureMigrated();
        const int ownerClanId = 42;
        const long treasury = 5_000_000L;
        string snapshotJson =
            $$"""{"castles":[{"id":1,"ownerClanId":{{ownerClanId}},"taxPercent":15,"treasury":{{treasury.ToString(CultureInfo.InvariantCulture)}},"siegeUnixMs":0}]}""";

        db.Execute(
            """
            INSERT INTO store_snapshot (id, payload) VALUES (1, @payload::jsonb)
            ON CONFLICT (id) DO UPDATE SET payload = excluded.payload
            """,
            ("payload", snapshotJson));
        db.Execute(
            """
            INSERT INTO castles (id, owner_clan_id, tax_percent, treasury, siege_unix_ms, payload)
            VALUES (1, 0, 0, 0, 0, '{}'::jsonb)
            ON CONFLICT (id) DO UPDATE SET owner_clan_id = 0, tax_percent = 0, treasury = 0
            """);

        using (var conn = db.OpenConnection())
            NormalizedStoreWriter.ResyncClanWorldFromSnapshot(conn, snapshotJson);

        Assert.Equal(ownerClanId, db.ScalarLong("SELECT owner_clan_id FROM castles WHERE id = 1"));
        Assert.Equal(treasury, db.ScalarLong("SELECT treasury FROM castles WHERE id = 1"));
        Assert.Equal(15, db.ScalarLong("SELECT tax_percent FROM castles WHERE id = 1"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Backfill_normalized_refuses_when_snapshot_already_imported()
    {
        using var db = PostgresTestSchema.Create();
        using var login = db.OpenStore();

        var ex = Assert.Throws<InvalidOperationException>(() => login.BackfillNormalizedFromSnapshot());
        Assert.Contains("--force", ex.Message, StringComparison.Ordinal);

        login.BackfillNormalizedFromSnapshot(forceReimport: true);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void InsertClan_reverts_memory_when_sql_mirror_fails()
    {
        using var db = PostgresTestSchema.Create();
        string account = "clanfail" + db.Suffix;
        string leaderName = "Chief" + db.Suffix;
        string clanName = "Broken" + db.Suffix;

        using (var login = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                account,
                leaderName,
                HumanClasses.Fighter,
                HumanClasses.RaceHuman,
                HumanClasses.SexMale,
                out var created,
                level: 40));
            var leaderId = created!.Id;

            try
            {
                PostgresAccountStore.TestFailClanUpsert = true;
                using var zone = db.OpenStoreAsZoneRole();
                Assert.Throws<InvalidOperationException>(() => zone.InsertClan(
                    new ClanRecord(
                        0,
                        clanName,
                        4,
                        leaderId,
                        0,
                        0,
                        0,
                        [new ClanMemberRecord(leaderId, account, leaderName, HumanClasses.Fighter, 40, 0)]),
                    new CharacterClanState(account, leaderId, 0, 0, 0)));
            }
            finally
            {
                PostgresAccountStore.TestFailClanUpsert = false;
            }
        }

        using (var zoneAgain = db.OpenStoreAsZoneRole())
            Assert.DoesNotContain(zoneAgain.ListClans(), clan => clan.Name == clanName);
    }
}