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
        using (db.OpenStore())
        {
        }

        db.Execute("DELETE FROM store_meta WHERE key = 'snapshot_imported'");

        var ex = Assert.Throws<InvalidOperationException>(() => db.OpenStoreAsZoneRole());
        Assert.Contains("Start Fineage.Login first", ex.Message, StringComparison.Ordinal);
    }
}