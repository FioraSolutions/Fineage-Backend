using Fineage.Login;
using Fineage.Protocol;
using Xunit;
using Fineage.Accounts;

using Fineage.Net.Host;

namespace Fineage.Login.Tests;

public class ClanStoreTests
{
    [Fact]
    public void Clans_round_trip_through_the_persisted_snapshot_and_block_deletion()
    {
        var store = MemoryAccountStore.InMemory();
        var service = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(service.Register("leader", "secretsecret1").Ok);
        Assert.True(service.Register("member", "secretsecret1").Ok);
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
            "leader", "Leader", HumanClasses.Fighter, 0, 0, out var leader, level: 10));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
            "member", "Member", HumanClasses.Mystic, 0, 0, out var member, level: 12));

        var saved = store.InsertClan(new ClanRecord(
            0,
            "Fine",
            0,
            leader!.Id,
            ClanProtocol.CrestId,
            0,
            0,
            [
                new ClanMemberRecord(leader.Id, "leader", "Leader", HumanClasses.Fighter, 10, 0),
                new ClanMemberRecord(member!.Id, "member", "Member", HumanClasses.Mystic, 12, 0)
            ]), new CharacterClanState("leader", leader.Id, 0, 0, 0));
        Assert.NotNull(saved);
        Assert.Equal(1, saved!.Id);
        Assert.Equal("Fine", saved.Name);

        // Same payload Postgres keeps in store_snapshot: reloading it must restore the clan graph.
        var reloaded = MemoryAccountStore.FromSnapshot(store.ExportSnapshot());
        var clan = Assert.Single(reloaded.ListClans());
        Assert.Equal(saved.Id, clan.Id);
        Assert.Equal(2, clan.Members.Count);
        Assert.Equal("Fine", clan.Name);
        Assert.Equal(leader.Id, clan.LeaderId);
        Assert.Equal(clan.Id, reloaded.FindById("leader", leader.Id)!.ClanId);
        Assert.Equal(clan.Id, reloaded.FindById("member", member.Id)!.ClanId);
        Assert.Equal(clan.Id, reloaded.FindClanByName("fine")!.Id);

        var leaderDelete = service.Delete("leader", characterId: leader.Id);
        Assert.False(leaderDelete.Ok);
        Assert.Equal(LobbyProtocol.DeleteFailed, leaderDelete.Code);
        Assert.Contains("leader", leaderDelete.Message, StringComparison.OrdinalIgnoreCase);

        var memberDelete = new LoginService(reloaded, new ZoneTicketStore(reloaded, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(reloaded), LoginServiceDependencies.Create(TimeProvider.System))
            .Delete("member", characterId: member.Id);
        Assert.False(memberDelete.Ok);
        Assert.Contains("member", memberDelete.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(reloaded.TryHardDelete("member", member.Id));
    }

    [Fact]
    public void Clan_skills_round_trip_through_the_persisted_snapshot()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("leader", "h", "s", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
            "leader", "Leader", 0, 0, 0, out var leader, level: 10));
        var saved = store.InsertClan(new ClanRecord(
            0, "Fine", 0, leader!.Id, ClanProtocol.CrestId, 0, 0,
            [new ClanMemberRecord(leader.Id, "leader", "Leader", 0, 10, 0)],
            Skills: new Dictionary<int, int> { [376] = 3, [377] = 1 }),
            new CharacterClanState("leader", leader.Id, 0, 0, 0));
        Assert.NotNull(saved);
        Assert.NotNull(saved!.Skills);
        Assert.Equal(3, saved.Skills![376]);

        var reloaded = MemoryAccountStore.FromSnapshot(store.ExportSnapshot());
        var clan = Assert.Single(reloaded.ListClans());
        Assert.NotNull(clan.Skills);
        Assert.Equal(3, clan.Skills![376]);
        Assert.Equal(1, clan.Skills[377]);
    }

    [Fact]
    public void Legacy_snapshot_without_clans_still_loads()
    {
        var store = MemoryAccountStore.FromSnapshot("""
            {
              "version": 1,
              "nextCharacterId": 2,
              "accounts": [
                {
                  "name": "alice",
                  "passwordHash": "x",
                  "passwordSalt": "y",
                  "iterations": 1,
                  "characters": [
                    { "id": 1, "name": "Aria", "classId": 0, "level": 1 }
                  ]
                }
              ]
            }
            """);
        Assert.Empty(store.ListClans());
        var aria = store.FindById("alice", 1);
        Assert.NotNull(aria);
        Assert.Equal(0, aria!.ClanId);
        Assert.Equal(0, aria.ClanJoinExpiryUnixMs);
        Assert.Equal(0, aria.ClanCreateExpiryUnixMs);
    }

    [Fact]
    public void Penalties_survive_a_clan_update()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("leader", "h", "s", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
            "leader", "Leader", 0, 0, 0, out var leader, level: 10));
        long join = 50;
        long create = 80;
        var clan = store.InsertClan(new ClanRecord(
            0, "Fine", 0, leader!.Id, 0, 0, 0,
            [new ClanMemberRecord(leader.Id, "leader", "Leader", 0, 10, 0)]),
            new CharacterClanState("leader", leader.Id, 0, join, create));
        Assert.NotNull(clan);
        Assert.True(store.UpdateClan(clan! with { DissolvingExpiryUnixMs = 99 }, []));
        Assert.Equal(99, store.FindClan(clan.Id)!.DissolvingExpiryUnixMs);
        Assert.Equal(join, store.FindById("leader", leader.Id)!.ClanJoinExpiryUnixMs);
        Assert.Equal(create, store.FindById("leader", leader.Id)!.ClanCreateExpiryUnixMs);
    }
}
