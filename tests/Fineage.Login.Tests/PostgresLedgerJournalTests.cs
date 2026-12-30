using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Testing.Postgres;
using Npgsql;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>
/// The durable ledger journal against real PostgreSQL. Each test owns a throwaway schema
/// (<see cref="PostgresTestSchema"/>), so a run never touches the chain a server replays at boot.
/// </summary>
[Trait("Category", "Integration")]
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class PostgresLedgerJournalTests
{
    static readonly LedgerAccount Shop = LedgerAccount.Of(SystemAccount.NpcShop);
    static readonly LedgerAccount Bag = LedgerAccount.Inventory(77);

    [Fact]
    public void Flushed_entries_replay_into_the_same_ledger_after_a_restart()
    {
        using var db = PostgresTestSchema.Create();

        string head;
        using (var store = db.OpenStore())
        {
            var journal = store.OpenLedgerJournal();
            var ledger = new EconomyLedger(journal, 100);
            Assert.True(ledger.Submit(Tx(10, 0, new(Shop, 57, -500), new(Bag, 57, 500))).Ok);
            Assert.True(ledger.Submit(Tx(10, 1, new(Shop, 2369, -1), new(Bag, 2369, 1, [9001]))).Ok);
            Assert.Equal(2, journal.Pending);
            Assert.Empty(store.OpenLedgerJournal().ReadAll());

            ledger.Flush();
            Assert.Equal(0, journal.Pending);
            Assert.True(ledger.Submit(Tx(11, 0, new(Bag, 57, -40), new(Shop, 57, 40))).Ok);
            ledger.Flush();
            head = ledger.Head;
        }

        using (var reopened = db.OpenStore())
        {
            var stored = reopened.OpenLedgerJournal().ReadAll();
            Assert.Equal([1L, 2L, 3L], stored.Select(entry => entry.Position));
            Assert.Equal([9001], stored[1].Transaction.Postings[1].InstanceIds);

            var ledger = new EconomyLedger(reopened.OpenLedgerJournal(), 100);
            Assert.Equal(head, ledger.Head);
            Assert.Equal(460, ledger.HoldingsOf(Bag).CountOf(57));
            Assert.Equal(Bag, ledger.OwnerOf(9001));
            Assert.Equal(LedgerOutcome.Duplicate, ledger.Submit(stored[2].Transaction).Outcome);
        }

        var appendOnly = Assert.Throws<PostgresException>(() => db.Execute(
            "UPDATE economy_ledger SET postings = jsonb_set(postings, '{1,amount}', '400') WHERE position = 1"));
        Assert.Contains("append-only", appendOnly.MessageText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>#955: a batch commits the buffered prefix its bags depend on; later rows wait for their own batch.</summary>
    [Fact]
    public void CommitThrough_writes_the_buffered_prefix_and_keeps_later_rows()
    {
        using var db = PostgresTestSchema.Create();

        using var store = db.OpenStore();
        var journal = store.OpenLedgerJournal();
        var ledger = new EconomyLedger(journal, 100);
        Assert.True(ledger.Submit(Tx(10, 0, new(Shop, 57, -500), new(Bag, 57, 500))).Ok);
        long mark = ledger.Position;
        Assert.True(ledger.Submit(Tx(10, 1, new(Bag, 57, -40), new(Shop, 57, 40))).Ok);

        Assert.Throws<InvalidOperationException>(() =>
            journal.CommitThrough(mark, _ => throw new InvalidOperationException("crash inside the transaction")));
        Assert.Equal(2, journal.Pending);

        List<long> written = [];
        journal.CommitThrough(mark, entries =>
        {
            written.AddRange(entries.Select(entry => entry.Position));
            using var conn = db.OpenConnection();
            using var tx = conn.BeginTransaction();
            PostgresLedgerJournal.Write(conn, tx, entries);
            tx.Commit();
        });
        Assert.Equal([mark], written);
        Assert.Equal(1, journal.Pending);
        Assert.Equal([mark], store.OpenLedgerJournal().ReadAll().Select(entry => entry.Position));
        ledger.Flush();
        Assert.Equal([mark, mark + 1], store.OpenLedgerJournal().ReadAll().Select(entry => entry.Position));
    }

    /// <summary>Commit lands in Postgres, then the connection throws: retries must not hit unique violations on position.</summary>
    [Fact]
    public void CommitThrough_survives_commit_then_throw_and_retries_idempotently()
    {
        using var db = PostgresTestSchema.Create();

        using var store = db.OpenStore();
        var journal = store.OpenLedgerJournal();
        var ledger = new EconomyLedger(journal, 100);
        Assert.True(ledger.Submit(Tx(10, 0, new(Shop, 57, -500), new(Bag, 57, 500))).Ok);
        long mark = ledger.Position;

        Assert.Throws<InvalidOperationException>(() =>
            journal.CommitThrough(mark, entries =>
            {
                using var conn = db.OpenConnection();
                using var tx = conn.BeginTransaction();
                PostgresLedgerJournal.Write(conn, tx, entries);
                tx.Commit();
                throw new InvalidOperationException("connection dropped after commit");
            }));
        Assert.Equal(1, journal.Pending);

        journal.CommitThrough(mark, entries =>
        {
            using var conn = db.OpenConnection();
            using var tx = conn.BeginTransaction();
            PostgresLedgerJournal.Write(conn, tx, entries);
            tx.Commit();
        });
        Assert.Equal(0, journal.Pending);
        var stored = store.OpenLedgerJournal().ReadAll();
        Assert.Single(stored);
        Assert.Equal(mark, stored[0].Position);
    }

    [Fact]
    public void Write_rejects_hash_mismatch_at_existing_position()
    {
        using var db = PostgresTestSchema.Create();

        using var store = db.OpenStore();
        var journal = store.OpenLedgerJournal();
        var ledger = new EconomyLedger(journal, 100);
        Assert.True(ledger.Submit(Tx(10, 0, new(Shop, 57, -500), new(Bag, 57, 500))).Ok);
        ledger.Flush();
        var committed = store.OpenLedgerJournal().ReadAll()[0];
        var conflicting = committed with { Hash = "not-the-same-hash" };

        var ex = Assert.Throws<InvalidOperationException>(() =>
        {
            using var conn = db.OpenConnection();
            using var tx = conn.BeginTransaction();
            PostgresLedgerJournal.Write(conn, tx, [conflicting]);
            tx.Commit();
        });
        Assert.Contains("hash mismatch", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    static LedgerTransaction Tx(long tick, int sequence, params LedgerPosting[] postings) =>
        new(new LedgerTxId(tick, sequence), LedgerTxKind.ShopBuy, 77, 30001, tick * 200, postings);
}
