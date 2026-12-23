using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Login;
using Fineage.Protocol;
using Fineage.Zone.Interest;
using Fineage.Zone.Siege;
using Fineage.Zone.World;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Zone.Tests;

/// <summary>Mobius <c>CastleManager.removeCirclet</c>: circlets and the lord crown leave every member's bag, including offline.</summary>
[Trait("Category", "Integration")]
public sealed class NetSiegeOfflineCircletTests
{
    const int Gludio = 1;

    [Fact]
    public void Remove_circlets_strips_offline_member_inventory_on_the_ledger()
    {
        int circlet = SiegeProtocol.CircletItemIds[Gludio];
        var store = MemoryAccountStore.InMemory();
        var auth = new LoginService(store, ZoneHandoffTestKit.HandoffStore(store, ZoneHandoffTestKit.AllocateZoneId()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(auth.Register("leader", "secretsecret1").Ok);
        Assert.True(auth.Register("offline", "secretsecret2").Ok);
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter("leader", "Leader", HumanClasses.Fighter, 0, 0, out var leader, level: 40));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter("offline", "Away", HumanClasses.Fighter, 0, 0, out var away, level: 20));
        var clan = store.InsertClan(
            new ClanRecord(0, "Defenders", 4, leader!.Id, Gludio, 0, 0,
            [
                new ClanMemberRecord(leader.Id, "leader", "Leader", HumanClasses.Fighter, 40, 0),
                new ClanMemberRecord(away!.Id, "offline", "Away", HumanClasses.Fighter, 20, 0)
            ]),
            new CharacterClanState("leader", leader.Id, 0, 0, 0));
        Assert.NotNull(clan);
        Assert.True(store.TryReplaceItems("offline", away.Id, default, [new StoredItem(circlet, 1, -1, 0, 42_001), new StoredItem(PledgeProtocol.AdenaItemId, 100, -1)]));
        Assert.True(store.TryReplaceItems("leader", leader.Id, default, [new StoredItem(SiegeProtocol.LordsCrownItemId, 1, -1, 0, 42_002)]));

        var ledger = new MemoryLedgerJournal();
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            aoi: new RangeAoi(1_000),
            game: TestCatalogs.Game,
            accounts: store,
            clock: () => DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000),
            siege: SiegeSettings.Mobius,
            ledgerJournal: ledger
, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        Assert.True(world.ReloadClansFromStore());
        world.RemoveCirclets(clan!.Id, Gludio);

        var offlineBag = store.FindById("offline", away.Id);
        Assert.NotNull(offlineBag);
        Assert.DoesNotContain(offlineBag!.Items, row => row.ItemId == circlet);
        Assert.Contains(offlineBag.Items, row => row.ItemId == PledgeProtocol.AdenaItemId);

        var leaderBag = store.FindById("leader", leader.Id);
        Assert.NotNull(leaderBag);
        Assert.DoesNotContain(leaderBag!.Items, row => row.ItemId == SiegeProtocol.LordsCrownItemId);

        var offlineLedger = LedgerAccount.Inventory(away.Id);
        var destroy = Assert.Single(ledger.Entries
            .Select(e => e.Transaction)
, t => t.Kind == LedgerTxKind.Destroy && t.CausedBy == away.Id);
        Assert.Equal(Gludio, destroy.Reference);
        Assert.Contains(destroy.Postings, p => p.Account == offlineLedger && p.ItemId == circlet && p.Amount < 0);
    }
}