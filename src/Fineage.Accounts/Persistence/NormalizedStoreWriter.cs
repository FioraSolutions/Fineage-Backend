using System.Globalization;
using System.Text.Json;
using Fineage.Game;
using Fineage.Game.Quests;
using Npgsql;

namespace Fineage.Accounts;

/// <summary>Upserts Mobius-shaped character / item / quest rows from a versioned snapshot or live records.</summary>
static partial class NormalizedStoreWriter
{
    public const string LocInventory = "inventory";
    public const string LocPaperdoll = "paperdoll";
    public const string LocWarehouse = "warehouse";
    public const string LocFreight = "freight";

    public static void UpsertFromSnapshot(NpgsqlConnection conn, NpgsqlTransaction tx, string snapshotJson)
    {
        using var doc = JsonDocument.Parse(snapshotJson);
        var root = doc.RootElement;

        SyncMeta(conn, tx, root);

        // Full reproject of item/quest rows — clears global object_id PKs so memory and SQL stay aligned.
        foreach (string wipe in new[]
                 {
                     "DELETE FROM character_skills_save",
                     "DELETE FROM character_skills",
                     "DELETE FROM character_macros",
                     "DELETE FROM character_shortcuts",
                     "DELETE FROM character_quest_vars",
                     "DELETE FROM character_quests",
                     "DELETE FROM character_items"
                 })
        {
            using var wipeCmd = conn.CreateCommand();
            wipeCmd.Transaction = tx;
            wipeCmd.CommandText = wipe;
            wipeCmd.ExecuteNonQuery();
        }

        var accountNames = new HashSet<string>(StringComparer.Ordinal);
        var keepCharacterIds = new HashSet<int>();
        if (root.TryGetProperty("accounts", out var accounts))
        {
            foreach (var account in accounts.EnumerateArray())
            {
                string name = account.GetProperty("name").GetString() ?? "";
                if (string.IsNullOrEmpty(name))
                    continue;
                accountNames.Add(name);
                UpsertAccount(conn, tx, account);
                if (!account.TryGetProperty("characters", out var characters))
                    continue;
                foreach (var ch in characters.EnumerateArray())
                {
                    keepCharacterIds.Add(ch.GetProperty("id").GetInt32());
                    UpsertCharacterFromJson(conn, tx, name, ch);
                }
            }
        }

        DeleteMissingCharacters(conn, tx, keepCharacterIds);
        DeleteMissingAccounts(conn, tx, accountNames);

        if (root.TryGetProperty("clans", out var clans))
        {
            using (var wipe = conn.CreateCommand())
            {
                wipe.Transaction = tx;
                wipe.CommandText = "DELETE FROM clans";
                wipe.ExecuteNonQuery();
            }

            foreach (var clan in clans.EnumerateArray())
            {
                using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText =
                    """
                    INSERT INTO clans (id, name, payload)
                    VALUES (@id, @name, @payload::jsonb)
                    """;
                ins.Parameters.AddWithValue("id", clan.GetProperty("id").GetInt32());
                ins.Parameters.AddWithValue("name", clan.GetProperty("name").GetString() ?? "");
                ins.Parameters.AddWithValue("payload", clan.GetRawText());
                ins.ExecuteNonQuery();
            }
        }

        if (root.TryGetProperty("crests", out var crests) && crests.ValueKind == JsonValueKind.Array)
        {
            Exec(conn, tx, "DELETE FROM clan_crests");
            foreach (var crest in crests.EnumerateArray())
            {
                using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText = "INSERT INTO clan_crests (id, kind, data) VALUES (@id, @kind, @data)";
                ins.Parameters.AddWithValue("id", crest.GetProperty("id").GetInt32());
                ins.Parameters.AddWithValue("kind", (short)crest.GetProperty("kind").GetInt32());
                ins.Parameters.AddWithValue("data", crest.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.String
                    ? data.GetBytesFromBase64()
                    : Array.Empty<byte>());
                ins.ExecuteNonQuery();
            }
        }

        if (root.TryGetProperty("clanHalls", out var halls) && halls.ValueKind == JsonValueKind.Array)
        {
            Exec(conn, tx, "DELETE FROM clan_halls");
            foreach (var hall in halls.EnumerateArray())
            {
                using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText =
                    "INSERT INTO clan_halls (id, owner_clan_id, paid_until_unix_ms, auction_end_unix_ms, payload) " +
                    "VALUES (@id, @owner, @paid, @end, @payload::jsonb)";
                ins.Parameters.AddWithValue("id", hall.GetProperty("id").GetInt32());
                ins.Parameters.AddWithValue("owner", hall.TryGetProperty("ownerClanId", out var o) ? o.GetInt32() : 0);
                ins.Parameters.AddWithValue("paid", hall.TryGetProperty("paidUntilUnixMs", out var p) ? p.GetInt64() : 0L);
                ins.Parameters.AddWithValue("end", hall.TryGetProperty("auctionEndUnixMs", out var e) ? e.GetInt64() : 0L);
                ins.Parameters.AddWithValue("payload", hall.GetRawText());
                ins.ExecuteNonQuery();
            }
        }
        if (root.TryGetProperty("castles", out var castles) && castles.ValueKind == JsonValueKind.Array)
        {
            Exec(conn, tx, "DELETE FROM castles");
            foreach (var castle in castles.EnumerateArray())
            {
                using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText =
                    "INSERT INTO castles (id, owner_clan_id, tax_percent, treasury, siege_unix_ms, payload) " +
                    "VALUES (@id, @owner, @tax, @treasury, @siege, @payload::jsonb)";
                ins.Parameters.AddWithValue("id", castle.GetProperty("id").GetInt32());
                ins.Parameters.AddWithValue("owner", castle.TryGetProperty("ownerClanId", out var o) ? o.GetInt32() : 0);
                ins.Parameters.AddWithValue("tax", castle.TryGetProperty("taxPercent", out var t) ? t.GetInt32() : 0);
                ins.Parameters.AddWithValue("treasury", castle.TryGetProperty("treasury", out var m) ? m.GetInt64() : 0L);
                ins.Parameters.AddWithValue("siege", castle.TryGetProperty("siegeUnixMs", out var d) ? d.GetInt64() : 0L);
                ins.Parameters.AddWithValue("payload", castle.GetRawText());
                ins.ExecuteNonQuery();
            }
        }

        SyncManor(conn, tx, root);
        SyncPets(conn, tx, root);

        if (root.TryGetProperty("siegeClans", out var siegeClans) && siegeClans.ValueKind == JsonValueKind.Array)
        {
            Exec(conn, tx, "DELETE FROM siege_clans");
            foreach (var row in siegeClans.EnumerateArray())
            {
                using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText = "INSERT INTO siege_clans (castle_id, clan_id, side) VALUES (@castle, @clan, @side) " +
                                  "ON CONFLICT (castle_id, clan_id) DO NOTHING";
                ins.Parameters.AddWithValue("castle", row.GetProperty("castleId").GetInt32());
                ins.Parameters.AddWithValue("clan", row.GetProperty("clanId").GetInt32());
                ins.Parameters.AddWithValue("side", (short)row.GetProperty("side").GetInt32());
                ins.ExecuteNonQuery();
            }
        }
    }

    /// <summary>Mobius <c>castle_manor_production</c> / <c>castle_manor_procure</c> mirrors of the snapshot manor rows.</summary>
    static void SyncManor(NpgsqlConnection conn, NpgsqlTransaction tx, JsonElement root)
    {
        if (root.TryGetProperty("manorProduction", out var production) && production.ValueKind == JsonValueKind.Array)
        {
            Exec(conn, tx, "DELETE FROM castle_manor_production");
            foreach (var row in production.EnumerateArray())
            {
                using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText =
                    "INSERT INTO castle_manor_production (castle_id, seed_id, amount, start_amount, price, next_period) " +
                    "VALUES (@castle, @seed, @amount, @start, @price, @next) ON CONFLICT DO NOTHING";
                ins.Parameters.AddWithValue("castle", row.GetProperty("castleId").GetInt32());
                ins.Parameters.AddWithValue("seed", row.GetProperty("seedId").GetInt32());
                ins.Parameters.AddWithValue("amount", row.GetProperty("amount").GetInt64());
                ins.Parameters.AddWithValue("start", row.GetProperty("startAmount").GetInt64());
                ins.Parameters.AddWithValue("price", row.GetProperty("price").GetInt64());
                ins.Parameters.AddWithValue("next", row.GetProperty("nextPeriod").GetBoolean());
                ins.ExecuteNonQuery();
            }
        }

        if (root.TryGetProperty("manorProcure", out var procure) && procure.ValueKind == JsonValueKind.Array)
        {
            Exec(conn, tx, "DELETE FROM castle_manor_procure");
            foreach (var row in procure.EnumerateArray())
            {
                using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText =
                    "INSERT INTO castle_manor_procure (castle_id, crop_id, amount, start_amount, price, reward_type, next_period) " +
                    "VALUES (@castle, @crop, @amount, @start, @price, @reward, @next) ON CONFLICT DO NOTHING";
                ins.Parameters.AddWithValue("castle", row.GetProperty("castleId").GetInt32());
                ins.Parameters.AddWithValue("crop", row.GetProperty("cropId").GetInt32());
                ins.Parameters.AddWithValue("amount", row.GetProperty("amount").GetInt64());
                ins.Parameters.AddWithValue("start", row.GetProperty("startAmount").GetInt64());
                ins.Parameters.AddWithValue("price", row.GetProperty("price").GetInt64());
                ins.Parameters.AddWithValue("reward", (short)row.GetProperty("rewardType").GetInt32());
                ins.Parameters.AddWithValue("next", row.GetProperty("nextPeriod").GetBoolean());
                ins.ExecuteNonQuery();
            }
        }

        if (root.TryGetProperty("weddingCouples", out var couples) && couples.ValueKind == JsonValueKind.Array)
        {
            var rows = new List<WeddingCoupleRecord>();
            foreach (var row in couples.EnumerateArray())
            {
                rows.Add(new WeddingCoupleRecord(
                    row.GetProperty("id").GetInt32(),
                    row.GetProperty("player1Id").GetInt32(),
                    row.GetProperty("player2Id").GetInt32(),
                    row.GetProperty("married").GetBoolean(),
                    row.GetProperty("affianceDateUnixMs").GetInt64(),
                    row.GetProperty("weddingDateUnixMs").GetInt64()));
            }

            int nextId = root.TryGetProperty("nextWeddingCoupleId", out var n) && n.TryGetInt32(out int nid) ? nid : 1;
            SaveWeddingCouples(conn, tx, rows, nextId);
        }
    }

    static void Exec(NpgsqlConnection conn, NpgsqlTransaction tx, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Insert the character row when item/shortcut writes would otherwise fail the
    /// <c>character_items_character_id_fkey</c> check. Does not overwrite a live row.
    /// </summary>
    public static void EnsureCharacterRecord(NpgsqlConnection conn, NpgsqlTransaction tx, CharacterRecord character)
    {
        UpsertCharacterColumns(
            conn,
            tx,
            character.Id,
            character.Account,
            character.Name,
            character.ClassId,
            character.Race,
            character.Sex,
            character.Level,
            character.HairStyle,
            character.HairColor,
            character.Face,
            character.HasPosition,
            character.X,
            character.Y,
            character.Z,
            character.Exp,
            character.Sp,
            character.Title ?? "",
            character.Newbie,
            character.MaxHp,
            character.Hp,
            character.MaxMp,
            character.Mp,
            character.ClanId,
            character.ClanJoinExpiryUnixMs,
            character.ClanCreateExpiryUnixMs,
            character.DeathPenaltyLevel,
            character.Karma,
            character.PkKills,
            character.PvpKills,
            character.CreatedAt,
            character.LastAccess,
            character.DeleteAt,
            character.HennaDye1,
            character.HennaDye2,
            character.HennaDye3,
            character.MaxCp,
            character.Cp,
            insertOnly: true);
    }

    public static void UpsertCharacterRecord(NpgsqlConnection conn, NpgsqlTransaction tx, CharacterRecord character)
    {
        UpsertCharacterColumns(
            conn,
            tx,
            character.Id,
            character.Account,
            character.Name,
            character.ClassId,
            character.Race,
            character.Sex,
            character.Level,
            character.HairStyle,
            character.HairColor,
            character.Face,
            character.HasPosition,
            character.X,
            character.Y,
            character.Z,
            character.Exp,
            character.Sp,
            character.Title ?? "",
            character.Newbie,
            character.MaxHp,
            character.Hp,
            character.MaxMp,
            character.Mp,
            character.ClanId,
            character.ClanJoinExpiryUnixMs,
            character.ClanCreateExpiryUnixMs,
            character.DeathPenaltyLevel,
            character.Karma,
            character.PkKills,
            character.PvpKills,
            character.CreatedAt,
            character.LastAccess,
            character.DeleteAt,
            character.HennaDye1,
            character.HennaDye2,
            character.HennaDye3);

        ReplaceItems(conn, tx, character.Id, character.Items, character.Warehouse, character.Freight);
        ReplaceQuests(conn, tx, character.Id, character.Quests);
        ReplaceShortcuts(conn, tx, character.Id, character.Shortcuts);
        ReplaceMacros(conn, tx, character.Id, character.Macros);
        ReplaceLearnedSkills(conn, tx, character.Id, character.LearnedSkills);
        ReplaceEffects(conn, tx, character.Id, character.Effects);
        ReplaceKnownRecipes(conn, tx, character.Id, character.KnownRecipes);
        ReplaceFriends(conn, tx, character.Id, character.Friends);
        ReplaceBlocked(
            conn,
            tx,
            character.Id,
            character.Blocked,
            character.BlockAllKnown ? character.BlockAll : null);
    }

    public static bool UpdatePresence(
        NpgsqlConnection conn,
        int characterId,
        AccountSessionFence fence,
        int x,
        int y,
        int z,
        DateTimeOffset? lastAccess)
    {
        if (!fence.IsValid)
            return false;
        using var cmd = conn.CreateCommand();
        string fenceSql = CharacterFenceSql;
        if (lastAccess is { } access)
        {
            cmd.CommandText =
                $"""
                UPDATE characters
                SET has_position = true, x = @x, y = @y, z = @z,
                    last_access = CASE
                        WHEN last_access IS NULL OR @access > last_access THEN @access
                        ELSE last_access
                    END,
                    updated_at = now()
                WHERE id = @id{fenceSql}
                """;
            cmd.Parameters.AddWithValue("access", access.UtcDateTime);
        }
        else
        {
            cmd.CommandText =
                $"""
                UPDATE characters
                SET has_position = true, x = @x, y = @y, z = @z, updated_at = now()
                WHERE id = @id{fenceSql}
                """;
        }

        cmd.Parameters.AddWithValue("id", characterId);
        cmd.Parameters.AddWithValue("x", x);
        cmd.Parameters.AddWithValue("y", y);
        cmd.Parameters.AddWithValue("z", z);
        AddFenceParameters(cmd, fence);
        return cmd.ExecuteNonQuery() == 1;
    }

    public static bool UpdateVitals(NpgsqlConnection conn, int characterId, AccountSessionFence fence, int hp, int mp, int cp)
    {
        using var cmd = conn.CreateCommand();
        string fenceSql = OptionalCharacterFenceSql(fence);
        cmd.CommandText =
            $"""
            UPDATE characters SET hp = @hp, mp = @mp, cp = @cp, updated_at = now()
            WHERE id = @id{fenceSql}
            """;
        cmd.Parameters.AddWithValue("id", characterId);
        cmd.Parameters.AddWithValue("hp", hp);
        cmd.Parameters.AddWithValue("mp", mp);
        cmd.Parameters.AddWithValue("cp", cp);
        if (fence.IsValid)
            AddFenceParameters(cmd, fence);
        return cmd.ExecuteNonQuery() == 1;
    }

    public static bool UpdateClass(NpgsqlConnection conn, int characterId, AccountSessionFence fence, int classId)
    {
        using var cmd = conn.CreateCommand();
        string fenceSql = OptionalCharacterFenceSql(fence);
        cmd.CommandText = $"UPDATE characters SET class_id = @classId, updated_at = now() WHERE id = @id{fenceSql}";
        cmd.Parameters.AddWithValue("id", characterId);
        cmd.Parameters.AddWithValue("classId", classId);
        if (fence.IsValid)
            AddFenceParameters(cmd, fence);
        return cmd.ExecuteNonQuery() == 1;
    }

    /// <summary>Mobius <c>characters.death_penalty_level</c> (<c>Player.java:337</c>).</summary>
    public static bool UpdateDeathPenalty(NpgsqlConnection conn, int characterId, AccountSessionFence fence, int level)
    {
        using var cmd = conn.CreateCommand();
        string fenceSql = OptionalCharacterFenceSql(fence);
        cmd.CommandText = $"UPDATE characters SET death_penalty_level = @level, updated_at = now() WHERE id = @id{fenceSql}";
        cmd.Parameters.AddWithValue("id", characterId);
        cmd.Parameters.AddWithValue("level", level);
        if (fence.IsValid)
            AddFenceParameters(cmd, fence);
        return cmd.ExecuteNonQuery() == 1;
    }

    /// <summary>Mobius henna dye slots (three tattoos).</summary>
    /// <summary>Block G1 <c>character_class_state</c>: subclass slots, active index, base class, noblesse.</summary>
    public static bool UpsertClassState(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        int characterId,
        AccountSessionFence fence,
        CharacterClassState state)
    {
        if (!TryBeginCharacterWrite(conn, tx, characterId, fence))
            return false;
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            INSERT INTO character_class_state (character_id, base_class_id, class_index, noble, payload)
            VALUES (@id, @base, @index, @noble, @payload::jsonb)
            ON CONFLICT (character_id) DO UPDATE SET
                base_class_id = EXCLUDED.base_class_id,
                class_index = EXCLUDED.class_index,
                noble = EXCLUDED.noble,
                payload = EXCLUDED.payload
            """;
        cmd.Parameters.AddWithValue("id", characterId);
        cmd.Parameters.AddWithValue("base", state.BaseClassId);
        cmd.Parameters.AddWithValue("index", state.ClassIndex);
        cmd.Parameters.AddWithValue("noble", state.Noble);
        cmd.Parameters.AddWithValue("payload", state.ToJson());
        cmd.ExecuteNonQuery();
        return true;
    }

    public static bool UpdateHenna(NpgsqlConnection conn, int characterId, AccountSessionFence fence, int dye1, int dye2, int dye3)
    {
        using var cmd = conn.CreateCommand();
        string fenceSql = OptionalCharacterFenceSql(fence);
        cmd.CommandText =
            $"""
            UPDATE characters
            SET henna_dye1 = @d1, henna_dye2 = @d2, henna_dye3 = @d3, updated_at = now()
            WHERE id = @id{fenceSql}
            """;
        cmd.Parameters.AddWithValue("id", characterId);
        cmd.Parameters.AddWithValue("d1", Math.Max(0, dye1));
        cmd.Parameters.AddWithValue("d2", Math.Max(0, dye2));
        cmd.Parameters.AddWithValue("d3", Math.Max(0, dye3));
        if (fence.IsValid)
            AddFenceParameters(cmd, fence);
        return cmd.ExecuteNonQuery() == 1;
    }

    /// <summary>Mobius <c>characters.karma|pkkills|pvpkills</c>.</summary>
    public static bool UpdateKarmaPk(NpgsqlConnection conn, int characterId, AccountSessionFence fence, int karma, int pkKills, int pvpKills)
    {
        using var cmd = conn.CreateCommand();
        string fenceSql = OptionalCharacterFenceSql(fence);
        cmd.CommandText =
            $"""
            UPDATE characters
            SET karma = @karma, pk_kills = @pk, pvp_kills = @pvp, updated_at = now()
            WHERE id = @id{fenceSql}
            """;
        cmd.Parameters.AddWithValue("id", characterId);
        cmd.Parameters.AddWithValue("karma", Math.Max(0, karma));
        cmd.Parameters.AddWithValue("pk", Math.Max(0, pkKills));
        cmd.Parameters.AddWithValue("pvp", Math.Max(0, pvpKills));
        if (fence.IsValid)
            AddFenceParameters(cmd, fence);
        return cmd.ExecuteNonQuery() == 1;
    }

    public static bool UpdateProgress(
        NpgsqlConnection conn,
        int characterId,
        AccountSessionFence fence,
        int level,
        long exp,
        int sp,
        int maxHp,
        int hp,
        int maxMp,
        int mp,
        int maxCp,
        int cp)
    {
        using var cmd = conn.CreateCommand();
        string fenceSql = OptionalCharacterFenceSql(fence);
        cmd.CommandText =
            $"""
            UPDATE characters
            SET level = @level, exp = @exp, sp = @sp,
                max_hp = @maxHp, hp = @hp, max_mp = @maxMp, mp = @mp,
                max_cp = @maxCp, cp = @cp,
                updated_at = now()
            WHERE id = @id{fenceSql}
            """;
        cmd.Parameters.AddWithValue("id", characterId);
        cmd.Parameters.AddWithValue("level", level);
        cmd.Parameters.AddWithValue("exp", exp);
        cmd.Parameters.AddWithValue("sp", sp);
        cmd.Parameters.AddWithValue("maxHp", maxHp);
        cmd.Parameters.AddWithValue("hp", hp);
        cmd.Parameters.AddWithValue("maxMp", maxMp);
        cmd.Parameters.AddWithValue("mp", mp);
        cmd.Parameters.AddWithValue("maxCp", maxCp);
        cmd.Parameters.AddWithValue("cp", cp);
        if (fence.IsValid)
            AddFenceParameters(cmd, fence);
        return cmd.ExecuteNonQuery() == 1;
    }

    public static bool UpdateCharacterTitle(NpgsqlConnection conn, int characterId, AccountSessionFence fence, string title)
    {
        using var cmd = conn.CreateCommand();
        string fenceSql = OptionalCharacterFenceSql(fence);
        cmd.CommandText = $"UPDATE characters SET title = @title, updated_at = now() WHERE id = @id{fenceSql}";
        cmd.Parameters.AddWithValue("id", characterId);
        cmd.Parameters.AddWithValue("title", title);
        if (fence.IsValid)
            AddFenceParameters(cmd, fence);
        return cmd.ExecuteNonQuery() == 1;
    }
}
