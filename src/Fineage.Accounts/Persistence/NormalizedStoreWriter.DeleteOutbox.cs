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

    /// <summary>Takes the lease when the character has none, or when its lease is already stale.</summary>
    public static bool TryClaimCharacterSession(
        NpgsqlConnection conn,
        string account,
        int characterId,
        string owner)
    {
        ArgumentNullException.ThrowIfNull(conn);
        using var cmd = conn.CreateCommand();
        // One clock for stamp and expiry: the database's, so a caller's clock cannot make a live lease look stale.
        cmd.CommandText =
            """
            UPDATE characters
            SET session_owner = @owner, session_heartbeat_ms = database_now.now
            FROM (SELECT floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint AS now) AS database_now
            WHERE id = @id AND lower(account) = lower(@account)
              AND (session_owner IS NULL OR session_owner = @owner
                   OR session_heartbeat_ms < database_now.now - @lease)
            """;
        cmd.Parameters.AddWithValue("owner", owner);
        cmd.Parameters.AddWithValue("id", characterId);
        cmd.Parameters.AddWithValue("account", account.Trim());
        cmd.Parameters.AddWithValue("lease", CharacterSessionLease.LengthMs);
        return cmd.ExecuteNonQuery() == 1;
    }

    public static bool TryRefreshCharacterSession(
        NpgsqlConnection conn,
        string account,
        int characterId,
        string owner)
    {
        ArgumentNullException.ThrowIfNull(conn);
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            UPDATE characters
            SET session_heartbeat_ms = floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint
            WHERE id = @id AND lower(account) = lower(@account) AND session_owner = @owner
            """;
        cmd.Parameters.AddWithValue("id", characterId);
        cmd.Parameters.AddWithValue("account", account.Trim());
        cmd.Parameters.AddWithValue("owner", owner);
        return cmd.ExecuteNonQuery() == 1;
    }

    public static bool TryReleaseCharacterSession(
        NpgsqlConnection conn,
        string account,
        int characterId,
        string owner)
    {
        ArgumentNullException.ThrowIfNull(conn);
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            UPDATE characters
            SET session_owner = NULL, session_heartbeat_ms = 0
            WHERE id = @id AND lower(account) = lower(@account) AND session_owner = @owner
            """;
        cmd.Parameters.AddWithValue("id", characterId);
        cmd.Parameters.AddWithValue("account", account.Trim());
        cmd.Parameters.AddWithValue("owner", owner);
        return cmd.ExecuteNonQuery() == 1;
    }

    /// <summary>
    /// Whether a fresh session lease holds the character. The delete calls this inside its own transaction, so the
    /// refusal and the delete cannot interleave with a zone claiming the same character. The age is computed on the
    /// database clock, the same clock that stamps the lease.
    /// </summary>
    public static bool IsCharacterInSession(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        int characterId)
    {
        ArgumentNullException.ThrowIfNull(conn);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            SELECT session_heartbeat_ms,
                   floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint - session_heartbeat_ms < @lease
            FROM characters
            WHERE id = @id AND session_owner IS NOT NULL
            FOR UPDATE
            """;
        cmd.Parameters.AddWithValue("id", characterId);
        cmd.Parameters.AddWithValue("lease", CharacterSessionLease.LengthMs);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
            return false;
        return reader.GetBoolean(1);
    }

    /// <summary>
    /// Drops every lease held by <paramref name="owners"/>. A zone calls this once at start for its own id: after a
    /// restart it holds nobody in the world, so every lease in its name is stale.
    /// </summary>
    public static int ReleaseSessionLeases(NpgsqlConnection conn, IReadOnlyList<string> owners)
    {
        ArgumentNullException.ThrowIfNull(conn);
        ArgumentNullException.ThrowIfNull(owners);
        if (owners.Count == 0)
            return 0;
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            UPDATE characters
            SET session_owner = NULL, session_heartbeat_ms = 0
            WHERE session_owner = ANY(@owners)
            """;
        cmd.Parameters.AddWithValue("owners", owners.ToArray());
        return cmd.ExecuteNonQuery();
    }
}
