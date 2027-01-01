using Fineage.Game.Quests;
using Npgsql;

namespace Fineage.Accounts;

static partial class NormalizedStoreReader
{
    static CharacterClassState? LoadClassState(NpgsqlConnection conn, int characterId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload::text FROM character_class_state WHERE character_id = @cid";
        cmd.Parameters.AddWithValue("cid", characterId);
        return cmd.ExecuteScalar() is string json ? CharacterClassState.FromJson(json) : null;
    }

    static List<StoredItem> LoadItems(NpgsqlConnection conn, int characterId, params string[] locs)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT object_id, item_id, count, enchant_level, loc, loc_data, custom_type1, custom_type2, option1, option2
            FROM character_items
            WHERE character_id = @cid AND loc = ANY(@locs)
            ORDER BY object_id
            """;
        cmd.Parameters.AddWithValue("cid", characterId);
        cmd.Parameters.AddWithValue("locs", locs);
        var rows = new List<StoredItem>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            long oid = reader.GetInt64(0);
            int itemId = reader.GetInt32(1);
            int count = reader.GetInt32(2);
            int enchant = reader.GetInt32(3);
            string loc = reader.GetString(4);
            int locData = reader.GetInt32(5);
            int equipped = loc == NormalizedStoreWriter.LocPaperdoll ? locData : -1;
            int customType1 = reader.FieldCount > 6 && !reader.IsDBNull(6) ? reader.GetInt32(6) : 0;
            int customType2 = reader.FieldCount > 7 && !reader.IsDBNull(7) ? reader.GetInt32(7) : 0;
            int option1 = reader.FieldCount > 8 && !reader.IsDBNull(8) ? reader.GetInt32(8) : 0;
            int option2 = reader.FieldCount > 9 && !reader.IsDBNull(9) ? reader.GetInt32(9) : 0;
            rows.Add(new StoredItem(itemId, count, equipped, enchant, checked((int)oid), customType1, customType2, option1, option2));
        }

        return rows;
    }

    static List<QuestSaveRow>? LoadQuests(NpgsqlConnection conn, int characterId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT q.quest_id, q.state, v.var_key, v.var_value
            FROM character_quests q
            LEFT JOIN character_quest_vars v
              ON v.character_id = q.character_id AND v.quest_id = q.quest_id
            WHERE q.character_id = @cid
            ORDER BY q.quest_id, v.var_key
            """;
        cmd.Parameters.AddWithValue("cid", characterId);
        var byId = new Dictionary<int, (int State, List<QuestSaveVar> Vars)>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            int questId = reader.GetInt32(0);
            int state = reader.GetInt32(1);
            if (!byId.TryGetValue(questId, out var row))
            {
                row = (state, new List<QuestSaveVar>());
                byId[questId] = row;
            }

            if (!reader.IsDBNull(2))
            {
                string key = reader.GetString(2);
                string value = reader.IsDBNull(3) ? "" : reader.GetString(3);
                row.Vars.Add(new QuestSaveVar(key, value));
                byId[questId] = row;
            }
        }

        if (byId.Count == 0)
            return null;
        return byId.Select(kv => new QuestSaveRow(kv.Key, kv.Value.State, kv.Value.Vars)).ToList();
    }

    static List<StoredSkill>? LoadLearnedSkills(NpgsqlConnection conn, int characterId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT skill_id, skill_level FROM character_skills WHERE character_id = @cid ORDER BY skill_id";
        cmd.Parameters.AddWithValue("cid", characterId);
        var rows = new List<StoredSkill>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            rows.Add(new StoredSkill(reader.GetInt32(0), reader.GetInt32(1)));
        return rows.Count == 0 ? null : rows;
    }

    static List<StoredEffect>? LoadEffects(NpgsqlConnection conn, int characterId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT skill_id, skill_level, remaining_time, reuse_delay, systime, restore_type
            FROM character_skills_save
            WHERE character_id = @cid
            ORDER BY skill_id
            """;
        cmd.Parameters.AddWithValue("cid", characterId);
        var rows = new List<StoredEffect>();
        try
        {
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                rows.Add(new StoredEffect(
                    reader.GetInt32(0),
                    reader.GetInt32(1),
                    reader.GetInt32(2),
                    reader.FieldCount > 3 && !reader.IsDBNull(3) ? reader.GetInt64(3) : 0,
                    reader.FieldCount > 4 && !reader.IsDBNull(4) ? reader.GetInt64(4) : 0,
                    reader.FieldCount > 5 && !reader.IsDBNull(5) ? reader.GetInt32(5) : 0));
            }
        }
        catch (PostgresException)
        {
            // Pre-migration hosts: table missing until 009 runs.
            return null;
        }

        return rows.Count == 0 ? null : rows;
    }

    static List<StoredShortcut>? LoadShortcuts(NpgsqlConnection conn, int characterId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT slot, page, type, shortcut_id, level
            FROM character_shortcuts
            WHERE character_id = @cid
            ORDER BY page, slot
            """;
        cmd.Parameters.AddWithValue("cid", characterId);
        var rows = new List<StoredShortcut>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new StoredShortcut(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetInt32(2),
                reader.GetInt32(3),
                reader.GetInt32(4)));
        }

        return rows.Count == 0 ? null : rows;
    }

    static List<int>? LoadAutoShots(NpgsqlConnection conn, int characterId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT item_id
            FROM character_auto_shots
            WHERE character_id = @cid
            ORDER BY item_id
            """;
        cmd.Parameters.AddWithValue("cid", characterId);
        var rows = new List<int>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            rows.Add(reader.GetInt32(0));

        return rows.Count == 0 ? null : rows;
    }

    static List<StoredMacro>? LoadMacros(NpgsqlConnection conn, int characterId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT macro_id, icon, name, descr, acronym, commands
            FROM character_macros
            WHERE character_id = @cid
            ORDER BY macro_id
            """;
        cmd.Parameters.AddWithValue("cid", characterId);
        var rows = new List<StoredMacro>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            int id = reader.GetInt32(0);
            int icon = reader.GetInt32(1);
            string name = reader.IsDBNull(2) ? "" : reader.GetString(2);
            string descr = reader.IsDBNull(3) ? "" : reader.GetString(3);
            string acronym = reader.IsDBNull(4) ? "" : reader.GetString(4);
            string commands = reader.IsDBNull(5) ? "" : reader.GetString(5);
            rows.Add(new StoredMacro(id, icon, name, descr, acronym, DecodeMacroCommands(commands)));
        }

        return rows.Count == 0 ? null : rows;
    }

    /// <summary>Mobius commands column: <c>type,d1,d2[,cmd];...</c>.</summary>
    internal static List<StoredMacroCmd> DecodeMacroCommands(string? raw)
    {
        var list = new List<StoredMacroCmd>();
        if (string.IsNullOrEmpty(raw))
            return list;
        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var bits = part.Split(',');
            if (bits.Length < 3)
                continue;
            if (!int.TryParse(bits[0], out int type)
                || !int.TryParse(bits[1], out int d1)
                || !int.TryParse(bits[2], out int d2))
                continue;
            string cmd = bits.Length > 3 ? bits[3] : "";
            list.Add(new StoredMacroCmd(list.Count, type, d1, d2, cmd));
        }

        return list;
    }
}
