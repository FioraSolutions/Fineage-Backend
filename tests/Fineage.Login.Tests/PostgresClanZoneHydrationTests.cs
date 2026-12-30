using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login;
using Fineage.Net.Host;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>
/// Zone-role <see cref="PostgresAccountStore"/> must hydrate offline characters from SQL before clan graph writes (#1568).
/// </summary>
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class PostgresClanZoneHydrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public void Fresh_zone_dissolves_clan_with_offline_leader_and_members()
    {
        using var db = PostgresTestSchema.Create();
        string leaderAccount = "offL" + db.Suffix;
        string memberAccount = "offM" + db.Suffix;
        int leaderId;
        int memberId;
        int clanId;

        using (var login = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(leaderAccount, "h", "s", 10_000, null));
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(memberAccount, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                leaderAccount, "OL", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var leader, level: 40));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                memberAccount, "OM", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var member, level: 20));
            leaderId = leader!.Id;
            memberId = member!.Id;
        }

        using (var zone = db.OpenStoreAsZoneRole())
        {
            var clan = zone.InsertClan(
                new ClanRecord(
                    0,
                    "Off" + db.Suffix,
                    4,
                    leaderId,
                    0,
                    0,
                    0,
                    [
                        new ClanMemberRecord(leaderId, leaderAccount, "OL", HumanClasses.Fighter, 40, 0),
                        new ClanMemberRecord(memberId, memberAccount, "OM", HumanClasses.Fighter, 20, 0)
                    ]),
                new CharacterClanState(leaderAccount, leaderId, 0, 0, 0));
            Assert.NotNull(clan);
            clanId = clan!.Id;
        }

        using (var zoneDissolve = db.OpenStoreAsZoneRole())
        {
            Assert.True(zoneDissolve.DeleteClan(clanId, [
                new CharacterClanState(leaderAccount, leaderId, 0, 0, 0),
                new CharacterClanState(memberAccount, memberId, 0, 0, 0)
            ]));
        }

        using (var zoneAfter = db.OpenStoreAsZoneRole())
            Assert.Null(zoneAfter.FindClan(clanId));

        using (var loginAfter = db.OpenStore())
        {
            Assert.Equal(0, loginAfter.FindById(leaderAccount, leaderId)!.ClanId);
            Assert.Equal(0, loginAfter.FindById(memberAccount, memberId)!.ClanId);
            Assert.Equal(0, db.ScalarLong("SELECT count(*) FROM clans WHERE id = @id", ("id", clanId)));
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Fresh_zone_leadership_transfer_visible_to_login_delete_blocks()
    {
        using var db = PostgresTestSchema.Create();
        string leaderAccount = "xferL" + db.Suffix;
        string memberAccount = "xferM" + db.Suffix;
        int leaderId;
        int memberId;
        int clanId;

        using (var login = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(leaderAccount, "h", "s", 10_000, null));
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(memberAccount, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                leaderAccount, "XL", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var leader, level: 40));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                memberAccount, "XM", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var member, level: 20));
            leaderId = leader!.Id;
            memberId = member!.Id;
        }

        using (var zoneCreate = db.OpenStoreAsZoneRole())
        {
            var clan = zoneCreate.InsertClan(
                new ClanRecord(
                    0,
                    "Xfer" + db.Suffix,
                    4,
                    leaderId,
                    0,
                    0,
                    0,
                    [
                        new ClanMemberRecord(leaderId, leaderAccount, "XL", HumanClasses.Fighter, 40, 0),
                        new ClanMemberRecord(memberId, memberAccount, "XM", HumanClasses.Fighter, 20, 0)
                    ]),
                new CharacterClanState(leaderAccount, leaderId, 0, 0, 0));
            clanId = clan!.Id;
        }

        using (var zoneTransfer = db.OpenStoreAsZoneRole())
        {
            var clan = zoneTransfer.FindClan(clanId);
            Assert.NotNull(clan);
            var transferred = clan! with { LeaderId = memberId };
            Assert.True(zoneTransfer.UpdateClan(transferred, [
                new CharacterClanState(leaderAccount, leaderId, clanId, 0, 0),
                new CharacterClanState(memberAccount, memberId, clanId, 0, 0)
            ]));
        }

        using (var loginRead = db.OpenStore())
        {
            var service = new LoginService(
                loginRead,
                new ZoneTicketStore(loginRead, ZoneIdentity.Resolve()),
                WorldStatePunishments.Gate(loginRead),
                LoginServiceDependencies.Create(TimeProvider.System));

            var newLeaderDelete = service.Delete(memberAccount, characterId: memberId);
            Assert.False(newLeaderDelete.Ok);
            Assert.Equal("A clan leader cannot be deleted.", newLeaderDelete.Message);

            var formerLeaderDelete = service.Delete(leaderAccount, characterId: leaderId);
            Assert.False(formerLeaderDelete.Ok);
            Assert.Equal("A clan member cannot be deleted.", formerLeaderDelete.Message);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void DeleteClan_missing_character_throws_and_leaves_sql_unchanged()
    {
        using var db = PostgresTestSchema.Create();
        string account = "miss" + db.Suffix;
        int charId;
        int clanId;

        using (var login = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                account, "M", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var ch, level: 40));
            charId = ch!.Id;
        }

        using (var zoneCreate = db.OpenStoreAsZoneRole())
        {
            var clan = zoneCreate.InsertClan(
                new ClanRecord(
                    0,
                    "Miss" + db.Suffix,
                    4,
                    charId,
                    0,
                    0,
                    0,
                    [new ClanMemberRecord(charId, account, "M", HumanClasses.Fighter, 40, 0)]),
                new CharacterClanState(account, charId, 0, 0, 0));
            clanId = clan!.Id;
        }

        int clanIdBefore = clanId;
        long clanCountBefore = db.ScalarLong("SELECT count(*) FROM clans");

        using (var zone = db.OpenStoreAsZoneRole())
        {
            var ex = Assert.Throws<InvalidOperationException>(() => zone.DeleteClan(clanId, [
                new CharacterClanState(account, charId, 0, 0, 0),
                new CharacterClanState("ghost", 9_999_999, 0, 0, 0)
            ]));
            Assert.Contains("missing from normalized SQL", ex.Message, StringComparison.Ordinal);
        }

        Assert.Equal(clanCountBefore, db.ScalarLong("SELECT count(*) FROM clans"));
        Assert.Equal(clanIdBefore, (int)db.ScalarLong("SELECT clan_id FROM characters WHERE id = @id", ("id", charId)));

        using (var zoneCheck = db.OpenStoreAsZoneRole())
            Assert.NotNull(zoneCheck.FindClan(clanId));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Zone_enter_path_reads_fresh_login_inventory_after_clan_update()
    {
        using var db = PostgresTestSchema.Create();
        string account = "stale" + db.Suffix;
        int charId;
        int clanId;
        const int objectId = 910_111;

        using (var login = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                account,
                "S",
                HumanClasses.Fighter,
                HumanClasses.RaceHuman,
                HumanClasses.SexMale,
                out var ch,
                level: 40,
                items: [new StoredItem(57, 100, EquippedSlot: -1, ObjectId: objectId)]));
            charId = ch!.Id;
        }

        using (var zoneCreate = db.OpenStoreAsZoneRole())
        {
            var clan = zoneCreate.InsertClan(
                new ClanRecord(
                    0,
                    "Stale" + db.Suffix,
                    4,
                    charId,
                    0,
                    0,
                    0,
                    [new ClanMemberRecord(charId, account, "S", HumanClasses.Fighter, 40, 0)]),
                new CharacterClanState(account, charId, 0, 0, 0));
            clanId = clan!.Id;
        }

        using (var loginMutate = db.OpenStore())
        {
            Assert.True(loginMutate.TryReplaceItems(account, charId, default, [
                new StoredItem(57, 500, EquippedSlot: -1, ObjectId: objectId)
            ]));
        }

        using (var zoneLoad = db.OpenStoreAsZoneRole())
        {
            var loaded = zoneLoad.FindById(account, charId);
            Assert.NotNull(loaded);
            var adena = Assert.Single(loaded!.Items!.Where(i => i.ItemId == 57));
            Assert.Equal(500, adena.Count);

            var clan = zoneLoad.FindClan(clanId)!;
            Assert.True(zoneLoad.UpdateClan(clan with { Name = "StaleRenamed" + db.Suffix }, [
                new CharacterClanState(account, charId, clanId, 0, 0)
            ]));

            loaded = zoneLoad.FindById(account, charId);
            adena = Assert.Single(loaded!.Items!.Where(i => i.ItemId == 57));
            Assert.Equal(500, adena.Count);
        }
    }
}