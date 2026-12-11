using Npgsql;

namespace Fineage.Accounts;

/// <summary>
/// Recipes, friends and the block list (#1224). Before these tables existed a character read from SQL carried no such
/// fields, and hydration replaced the in-memory row with that partial projection — the lists were gone from memory and
/// the next snapshot write dropped them from the backup too.
/// <para>
/// Every loader returns <c>null</c> when the database has never saved that list for the character, and a list when it
/// has. That distinction is what lets hydration merge instead of overwrite: "no rows" must not be read as "the player
/// deleted every entry".
/// </para>
/// </summary>
static partial class NormalizedStoreReader
{
    static List<int>? LoadKnownRecipes(NpgsqlConnection conn, int characterId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT recipe_id FROM character_recipes WHERE character_id = @cid ORDER BY recipe_id";
        cmd.Parameters.AddWithValue("cid", characterId);
        using var reader = cmd.ExecuteReader();
        var ids = new List<int>();
        while (reader.Read())
            ids.Add(reader.GetInt32(0));
        return ids;
    }

    static List<StoredSocial>? LoadFriends(NpgsqlConnection conn, int characterId) =>
        LoadSocial(conn, characterId, "character_friends", "friend_id", "friend_name");

    static List<StoredSocial>? LoadBlocked(NpgsqlConnection conn, int characterId) =>
        LoadSocial(conn, characterId, "character_blocked", "blocked_id", "blocked_name");

    static List<StoredSocial>? LoadSocial(
        NpgsqlConnection conn,
        int characterId,
        string table,
        string idColumn,
        string nameColumn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $"SELECT {idColumn}, {nameColumn} FROM {table} WHERE character_id = @cid ORDER BY {idColumn}";
        cmd.Parameters.AddWithValue("cid", characterId);
        using var reader = cmd.ExecuteReader();
        var rows = new List<StoredSocial>();
        while (reader.Read())
            rows.Add(new StoredSocial(reader.GetInt32(0), reader.GetString(1)));
        return rows;
    }
}
