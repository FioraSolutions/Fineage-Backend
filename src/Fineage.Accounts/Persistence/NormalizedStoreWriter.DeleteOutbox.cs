using Fineage.Game.Economy;
using Npgsql;

namespace Fineage.Accounts;

/// <summary>
/// <c>character_deleted</c>, the delete outbox (#1181), its idempotency keys in <c>character_deleted_closures</c>, and the
/// live-session lease on <c>characters</c>.
/// <para>
/// The outbox exists because the auditable ledger has exactly one writer, the zone, and a login process that deletes a
/// character is not that writer. The delete appends the event in its own transaction — so the record cannot be lost —
/// and the zone posts the closing move and marks the event handled in the same transaction it writes the move in.
/// A crash between those two leaves the event queued, and replaying it produces the same ledger rows, so a retry is
/// idempotent by construction rather than by a repair pass.
/// </para>
/// </summary>
static partial class NormalizedStoreWriter
{
    /// <summary>Appends a delete event. Called inside the delete transaction, never on its own.</summary>
    public static long EnqueueCharacterDeleted(NpgsqlConnection conn, NpgsqlTransaction tx, int characterId)
    {
        ArgumentNullException.ThrowIfNull(conn);
        ArgumentNullException.ThrowIfNull(tx);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO character_deleted (character_id) VALUES (@id) RETURNING event_id";
        cmd.Parameters.AddWithValue("id", characterId);
        return (long)(cmd.ExecuteScalar()
                      ?? throw new InvalidOperationException($"character_deleted insert for {characterId} returned no event id"));
    }

    /// <summary>Pending delete events, oldest first.</summary>
    public static IReadOnlyList<CharacterDeletedEvent> LoadCharacterDeletedEvents(NpgsqlConnection conn)
    {
        ArgumentNullException.ThrowIfNull(conn);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT event_id, character_id FROM character_deleted ORDER BY event_id";
        using var reader = cmd.ExecuteReader();
        var events = new List<CharacterDeletedEvent>();
        while (reader.Read())
            events.Add(new CharacterDeletedEvent(reader.GetInt64(0), reader.GetInt32(1)));
        return events;
    }

    /// <summary>
    /// Writes the closing ledger rows the caller hands over (they come from the journal's own hand-off, so this never
    /// writes the ledger beside it) and deletes the handled events in one transaction. Both or neither: a failure leaves
    /// the events queued and no row written, and the replay writes exactly the same entries.
    /// </summary>
    /// <returns>How many events were marked handled.</returns>
    public static int CommitCharacterDeletedClosures(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        IReadOnlyList<LedgerEntry> entries,
        IReadOnlyList<CharacterDeletedEvent> events)
    {
        ArgumentNullException.ThrowIfNull(conn);
        ArgumentNullException.ThrowIfNull(tx);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(events);
        if (entries.Count > 0)
            PostgresLedgerJournal.Write(conn, tx, entries);

        foreach (var deleted in events)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM character_deleted WHERE event_id = @id";
            cmd.Parameters.AddWithValue("id", deleted.EventId);
            if (cmd.ExecuteNonQuery() == 0)
                throw new InvalidOperationException(
                    $"character_deleted event {deleted.EventId} (character {deleted.CharacterId}) was already closed");
        }

        return events.Count;
    }

}
