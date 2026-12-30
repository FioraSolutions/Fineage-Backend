using Fineage.Accounts;
using Fineage.Testing;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Login;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Zone.Tests;

/// <summary>P1-5e: starter kit and GM grant ledger postings.</summary>
public sealed class GrantLedgerTests
{
    const int Adena = 57;
    const int StarterWeapon = 2369;
    static readonly LedgerAccount StarterKit = LedgerAccount.Of(SystemAccount.StarterKit);
    static readonly LedgerAccount GmGrants = LedgerAccount.Of(SystemAccount.GmGrants);

    [Fact]
    public async Task Legacy_character_starter_kit_posts_from_starter_kit_account()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        Assert.True(bench.Store.TryAddAccount("grant", "hash", "salt", 1, null) == AddAccountStatus.Created);
        var status = bench.Store.TryAddCharacter("grant", "Fresh", HumanClasses.Fighter, 0, 0, out var created);
        Assert.Equal(CreateCharacterStatus.Ok, status);
        Assert.Null(created!.Items);

        int before = bench.Ledger.Entries.Count;
        var login = new LoginService(
            bench.Store,
            new ZoneTicketStore(bench.Store, bench.World.SessionOwner),
            WorldStatePunishments.Gate(bench.Store),
            LoginServiceDependencies.Create(bench.Now));
        var play = login.Select("grant", created.Id);
        Assert.True(play.Ok && play.Value != null, play.Message);
        var session = new ZoneSession();
        ZoneHandoffTestKit.BindSessionFromHandoff(session, bench.Store, bench.World.SessionOwner, play.Value!, bench.Now(), bench.World, play.Value.Race, play.Value.Sex);
        Assert.True(await bench.World.TryEnterAsync(session, CancellationToken.None));
        Assert.True(bench.World.TryGetLivePlayer(session, out var live));
        var actor = new BenchPlayer(bench.World, bench.Store, session, live, play.Value);

        var tx = Assert.Single(bench.Ledger.Entries.Skip(before), e => e.Transaction.Kind == LedgerTxKind.StarterKit).Transaction;
        Assert.Equal(HumanClasses.Fighter, tx.Reference);
        var bag = LedgerAccount.Inventory(actor.ObjectId);
        Assert.Contains(tx.Postings, p => p.Account == StarterKit && p.ItemId == StarterWeapon && p.Amount < 0);
        Assert.Contains(tx.Postings, p => p.Account == bag && p.ItemId == StarterWeapon && p.Amount > 0);
    }

    [Fact]
    public async Task Admin_grant_posts_from_gm_grants_account()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var player = await bench.EnterAsync(items: [new StoredItem(Adena, 1, -1)]);
        int before = bench.Ledger.Entries.Count;
        Assert.Null(await bench.World.TryGrantItemAsync(player.Session, Adena, 25, CancellationToken.None));
        var tx = Assert.Single(bench.Ledger.Entries.Skip(before), e => e.Transaction.Kind == LedgerTxKind.GmGrant).Transaction;
        Assert.Equal(Adena, tx.Reference);
        var bag = LedgerAccount.Inventory(player.ObjectId);
        Assert.Contains(tx.Postings, p => p.Account == GmGrants && p.ItemId == Adena && p.Amount == -25);
        Assert.Contains(tx.Postings, p => p.Account == bag && p.ItemId == Adena && p.Amount == 25);
    }

    [Fact]
    public async Task Created_character_kit_is_granted_on_enter_and_item_move_does_not_adjust()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var login = new LoginService(
            bench.Store,
            new ZoneTicketStore(bench.Store, bench.World.SessionOwner),
            WorldStatePunishments.Gate(bench.Store),
            LoginServiceDependencies.Create(bench.Now));
        Assert.True(login.Register("grant", "secretsecret1").Ok);
        var created = login.CreateHuman("grant", "Fresh", HumanClasses.Fighter);
        Assert.True(created.Ok, created.Message);
        Assert.Contains(created.Value!.Items!, item => item.ItemId == StarterWeapon);
        Assert.DoesNotContain(bench.Ledger.Entries, e => e.Transaction.Kind == LedgerTxKind.StarterKit);

        var notices = new List<LedgerAdjustmentNotice>();
        int thread = Environment.CurrentManagedThreadId;
        void Handler(LedgerAdjustmentNotice notice)
        {
            if (Environment.CurrentManagedThreadId != thread)
                return;
            notices.Add(notice);
        }

        LedgerAdjustments.Adjusted += Handler;
        try
        {
            var play = login.Select("grant", created.Value.Id);
            Assert.True(play.Ok && play.Value != null, play.Message);
            var session = new ZoneSession();
            ZoneHandoffTestKit.BindSessionFromHandoff(session, bench.Store, bench.World.SessionOwner, play.Value!, bench.Now(), bench.World);
            Assert.True(await bench.World.TryEnterAsync(session, CancellationToken.None));
            Assert.True(bench.World.TryGetLivePlayer(session, out var live));

            var grant = Assert.Single(bench.Ledger.Entries, e => e.Transaction.Kind == LedgerTxKind.StarterKit).Transaction;
            Assert.Equal(HumanClasses.Fighter, grant.Reference);
            var bag = LedgerAccount.Inventory(live.ObjectId);
            Assert.Contains(grant.Postings, p => p.Account == StarterKit && p.ItemId == StarterWeapon && p.Amount < 0);
            Assert.Contains(grant.Postings, p => p.Account == bag && p.ItemId == StarterWeapon && p.Amount > 0);

            var dagger = Assert.Single(live.Inventory!.Items, item => item.ItemId == 10);
            int daggerId = dagger.ObjectId;
            Assert.Null(await bench.World.TryDropItemAsync(
                session, daggerId, 1, live.X, live.Y, live.Z, CancellationToken.None));
            Assert.Null(await bench.World.TryPickupAsync(session, daggerId, CancellationToken.None));
            Assert.Contains(live.Inventory.Items, item => item.ItemId == 10);
        }
        finally
        {
            LedgerAdjustments.Adjusted -= Handler;
        }

        Assert.Empty(notices);
    }
}
