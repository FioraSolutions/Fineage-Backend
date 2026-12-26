using Fineage.Game;
using Npgsql;

namespace Fineage.Accounts;

/// <summary>Reads durable id allocation counters from normalized PG tables.</summary>
static class NormalizedStoreMeta
{
    public readonly record struct AllocationCounters(int NextCharacterId, int NextClanId, long NextItemObjectId);

    /// <summary>
    /// Set once, when this database imported the legacy <c>store_snapshot</c> into the normalized tables. Boot decides
    /// from this flag alone: an empty <c>characters</c> table is a valid state ("this account has no characters"), not
    /// a signal to fall back to the snapshot. Inferring initialization from the row count made a delete resurrect the
    /// last deleted character on the next start.
    /// </summary>
    public const string SnapshotImportedKey = "snapshot_imported";

    /// <summary>
    /// Set once after the one-time clan-world upgrade import (legacy <c>store_snapshot</c> → SQL). Normal boots must
    /// never infer import need from table emptiness after this is set.
    /// </summary>
    public const string ClanWorldImportedKey = "clan_world_imported";

    public static bool HasImportedSnapshot(NpgsqlConnection conn)
    {
        ArgumentNullException.ThrowIfNull(conn);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT EXISTS (SELECT 1 FROM store_meta WHERE key = @key)";
        cmd.Parameters.AddWithValue("key", SnapshotImportedKey);
        return cmd.ExecuteScalar() is true;
    }

    /// <summary>Marks the one-time snapshot import as done. Must run in the same transaction as the import itself.</summary>
    public static void MarkSnapshotImported(NpgsqlConnection conn, NpgsqlTransaction tx) =>
        SetMeta(conn, tx, SnapshotImportedKey, 1);

    public static bool HasClanWorldImported(NpgsqlConnection conn)
    {
        ArgumentNullException.ThrowIfNull(conn);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT EXISTS (SELECT 1 FROM store_meta WHERE key = @key)";
        cmd.Parameters.AddWithValue("key", ClanWorldImportedKey);
        return cmd.ExecuteScalar() is true;
    }

    public static void MarkClanWorldImported(NpgsqlConnection conn, NpgsqlTransaction tx) =>
        SetMeta(conn, tx, ClanWorldImportedKey, 1);

    /// <summary>Allocates the next clan id under row lock; returned value is the first id of the block (count 1).</summary>
    public static int ReserveClanId(NpgsqlConnection conn, NpgsqlTransaction tx, int floor)
    {
        floor = Math.Max(floor, 1);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            INSERT INTO store_meta (key, value_bigint) VALUES ('next_clan_id', @floor + 1)
            ON CONFLICT (key) DO UPDATE SET value_bigint = GREATEST(store_meta.value_bigint, @floor) + 1
            RETURNING value_bigint::int - 1
            """;
        cmd.Parameters.AddWithValue("floor", (long)floor);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public static AllocationCounters ReadAllocationCounters(NpgsqlConnection conn)
    {
        long nextItem = Math.Max(
            ReadMeta(conn, "next_item_object_id", PlayerInventory.FirstObjectId),
            Math.Max(ReadMaxItemObjectId(conn) + 1, PlayerInventory.FirstObjectId));
        int nextCharacter = Math.Max(
            (int)ReadMeta(conn, "next_character_id", 1),
            ReadMaxCharacterId(conn) + 1);
        int nextClan = Math.Max(
            (int)ReadMeta(conn, "next_clan_id", 1),
            ReadMaxClanId(conn) + 1);
        return new AllocationCounters(nextCharacter, nextClan, nextItem);
    }

    public static void WriteAllocationCounters(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        AllocationCounters counters)
    {
        SetMeta(conn, tx, "next_character_id", counters.NextCharacterId);
        SetMeta(conn, tx, "next_clan_id", counters.NextClanId);
        SetMeta(conn, tx, "next_item_object_id", counters.NextItemObjectId);
        BumpSequence(conn, tx, "item_object_id_seq", counters.NextItemObjectId - 1);
        BumpSequence(conn, tx, "character_id_seq", counters.NextCharacterId - 1);
        BumpSequence(conn, tx, "clan_id_seq", counters.NextClanId - 1);
    }

    /// <summary>
    /// Returns the first id of a contiguous block of <paramref name="count"/> item ids. The UPSERT takes the row lock,
    /// so concurrent callers in different processes get disjoint blocks. <paramref name="floor"/> is the caller's own
    /// known next id (never hand out below it).
    /// </summary>
    public static long ReserveItemObjectIds(NpgsqlConnection conn, NpgsqlTransaction tx, long floor, int count)
    {
        floor = Math.Max(floor, PlayerInventory.FirstObjectId);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            INSERT INTO store_meta (key, value_bigint) VALUES ('next_item_object_id', @floor + @n)
            ON CONFLICT (key) DO UPDATE SET value_bigint = GREATEST(store_meta.value_bigint, @floor) + @n
            RETURNING value_bigint - @n
            """;
        cmd.Parameters.AddWithValue("floor", floor);
        cmd.Parameters.AddWithValue("n", (long)count);
        long first = Convert.ToInt64(cmd.ExecuteScalar());
        BumpSequence(conn, tx, "item_object_id_seq", first + count - 1);
        return first;
    }

    static long ReadMeta(NpgsqlConnection conn, string key, long fallback)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value_bigint FROM store_meta WHERE key = @key";
        cmd.Parameters.AddWithValue("key", key);
        object? raw = cmd.ExecuteScalar();
        if (raw is long value)
            return value;
        if (raw is int iv)
            return iv;
        return fallback;
    }

    static long ReadMaxItemObjectId(NpgsqlConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(MAX(object_id), 0) FROM character_items";
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    static int ReadMaxCharacterId(NpgsqlConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(MAX(id), 0) FROM characters";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    static int ReadMaxClanId(NpgsqlConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(MAX(id), 0) FROM clans";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    static void SetMeta(NpgsqlConnection conn, NpgsqlTransaction tx, string key, long value)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            INSERT INTO store_meta (key, value_bigint) VALUES (@key, @value)
            ON CONFLICT (key) DO UPDATE SET value_bigint = GREATEST(store_meta.value_bigint, EXCLUDED.value_bigint)
            """;
        cmd.Parameters.AddWithValue("key", key);
        cmd.Parameters.AddWithValue("value", value);
        cmd.ExecuteNonQuery();
    }

    static void BumpSequence(NpgsqlConnection conn, NpgsqlTransaction tx, string sequence, long lastValue)
    {
        if (lastValue < 0)
            return;
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT setval(@seq::regclass, GREATEST(1, @last), true)";
        cmd.Parameters.AddWithValue("seq", sequence);
        cmd.Parameters.AddWithValue("last", lastValue);
        cmd.ExecuteNonQuery();
    }
}