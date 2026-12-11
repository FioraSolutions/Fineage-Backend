using Npgsql;

namespace Fineage.Accounts;

/// <summary>
/// Recipes and the friend / block lists (#1224). These are the three lists that used to live only in
/// <c>store_snapshot</c>, so a character rehydrated from SQL lost them and the next snapshot write dropped them for good.
/// </summary>
static partial class NormalizedStoreWriter
{
    /// <summary>
    /// Replaces a character's recipe book. <c>null</c> means the caller never saved one and leaves the table alone, so a
    /// partial record cannot erase a book it never carried; an empty list is a real "no recipes" and clears the rows.
    /// </summary>
    public static void ReplaceKnownRecipes(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        int characterId,
        IReadOnlyList<int>? recipeIds)
    {
        if (recipeIds == null)
            return;

        using (var del = conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM character_recipes WHERE character_id = @id";
            del.Parameters.AddWithValue("id", characterId);
            del.ExecuteNonQuery();
        }

        foreach (int recipeId in recipeIds)
        {
            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText =
                """
                INSERT INTO character_recipes (character_id, recipe_id) VALUES (@cid, @rid)
                ON CONFLICT (character_id, recipe_id) DO NOTHING
                """;
            ins.Parameters.AddWithValue("cid", characterId);
            ins.Parameters.AddWithValue("rid", recipeId);
            ins.ExecuteNonQuery();
        }
    }

    /// <summary>Replaces the friend list. <c>null</c> leaves the table alone; empty clears it.</summary>
    public static void ReplaceFriends(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        int characterId,
        IReadOnlyList<StoredSocial>? friends) =>
        ReplaceSocial(conn, tx, characterId, friends, "character_friends", "friend_id", "friend_name");

    /// <summary>Replaces the block list and <c>characters.block_all</c>.</summary>
    public static void ReplaceBlocked(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        int characterId,
        IReadOnlyList<StoredSocial>? blocked,
        bool? blockAll)
    {
        ReplaceSocial(conn, tx, characterId, blocked, "character_blocked", "blocked_id", "blocked_name");

        // null = this process never knew the flag, so do not overwrite what another one wrote.
        if (blockAll is not { } flag)
            return;

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE characters SET block_all = @flag, updated_at = now() WHERE id = @id";
        cmd.Parameters.AddWithValue("flag", flag);
        cmd.Parameters.AddWithValue("id", characterId);
        cmd.ExecuteNonQuery();
    }


    /// <summary>
    /// Reads <c>knownRecipes</c> from a snapshot document. Absent/null stays <c>null</c>: an old snapshot never carried
    /// the field at all, and that must not be written as "no recipes".
    /// </summary>
    static List<int>? ReadRecipes(System.Text.Json.JsonElement character)
    {
        if (!character.TryGetProperty("knownRecipes", out var arr) || arr.ValueKind != System.Text.Json.JsonValueKind.Array)
            return null;
        var ids = new List<int>();
        var seen = new HashSet<int>();
        foreach (var entry in arr.EnumerateArray())
        {
            if (entry.ValueKind != System.Text.Json.JsonValueKind.Number)
                return null;
            int id = entry.GetInt32();
            if (seen.Add(id))
                ids.Add(id);
        }
        return ids;
    }

    /// <summary>
    /// Reads a friend / block list from a snapshot document. Absent/null stays <c>null</c> for the same reason as
    /// <see cref="ReadRecipes"/>; a present list is the player's real state and may legitimately be empty.
    /// </summary>
    static List<StoredSocial>? ReadSocial(
        System.Text.Json.JsonElement character,
        string property,
        string idProperty,
        string nameProperty)
    {
        if (!character.TryGetProperty(property, out var arr) || arr.ValueKind != System.Text.Json.JsonValueKind.Array)
            return null;
        var rows = new List<StoredSocial>();
        var seen = new HashSet<int>();
        foreach (var entry in arr.EnumerateArray())
        {
            if (entry.ValueKind != System.Text.Json.JsonValueKind.Object
                || !entry.TryGetProperty(idProperty, out var idNode)
                || idNode.ValueKind != System.Text.Json.JsonValueKind.Number
                || !entry.TryGetProperty(nameProperty, out var nameNode)
                || nameNode.ValueKind != System.Text.Json.JsonValueKind.String)
                return null;
            int id = idNode.GetInt32();
            string name = nameNode.GetString() ?? "";
            if (name.Length == 0 || !seen.Add(id))
                return null;
            rows.Add(new StoredSocial(id, name));
        }
        return rows;
    }

    static void ReplaceSocial(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        int characterId,
        IReadOnlyList<StoredSocial>? rows,
        string table,
        string idColumn,
        string nameColumn)
    {
        if (rows == null)
            return;

        using (var del = conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = $"DELETE FROM {table} WHERE character_id = @id";
            del.Parameters.AddWithValue("id", characterId);
            del.ExecuteNonQuery();
        }

        foreach (var row in rows)
        {
            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText =
                $"""
                INSERT INTO {table} (character_id, {idColumn}, {nameColumn}) VALUES (@cid, @oid, @name)
                ON CONFLICT (character_id, {idColumn}) DO UPDATE SET {nameColumn} = excluded.{nameColumn}
                """;
            ins.Parameters.AddWithValue("cid", characterId);
            ins.Parameters.AddWithValue("oid", row.ObjectId);
            ins.Parameters.AddWithValue("name", row.Name);
            ins.ExecuteNonQuery();
        }
    }
}
