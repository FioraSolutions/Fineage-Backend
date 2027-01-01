using Fineage.Game.Quests;
using Npgsql;

namespace Fineage.Accounts;

/// <summary>
/// Authoritative character-domain reads from normalized Postgres tables
/// (Mobius-shaped <c>characters</c> / <c>character_items</c> / quests).
/// </summary>
static partial class NormalizedStoreReader
{
    public readonly record struct AccountMetadataRow(string Name, string? Email, string Language);

    public readonly record struct AccountCredentialRow(
        string Name,
        string PasswordHash,
        string PasswordSalt,
        int Iterations,
        string? Email);

    /// <summary>
    /// Non-secret account columns allowed for <c>fineage_zone</c>
    /// (see migration <c>030_postgres_roles_zone_consume.sql</c>).
    /// </summary>
    public static AccountMetadataRow? TryLoadAccountMetadata(NpgsqlConnection conn, string account)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT name, email, language
            FROM accounts
            WHERE lower(name) = lower(@name)
            LIMIT 1
            """;
        cmd.Parameters.AddWithValue("name", account.Trim());
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
            return null;
        return new AccountMetadataRow(
            reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.IsDBNull(2) ? Fineage.Game.L10n.PlayerLocale.Default : reader.GetString(2));
    }

    /// <summary>Full credential row for <c>fineage_login</c> only; Zone hydration must use <see cref="TryLoadAccountMetadata"/>.</summary>
    public static AccountCredentialRow? TryLoadAccountByEmail(NpgsqlConnection conn, string email)
    {
        string canonical = email.Trim().ToLowerInvariant();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT name, password_hash, password_salt, iterations, email
            FROM accounts
            WHERE lower(email) = @email
            LIMIT 1
            """;
        cmd.Parameters.AddWithValue("email", canonical);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
            return null;
        return new AccountCredentialRow(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetInt32(3),
            reader.IsDBNull(4) ? null : reader.GetString(4));
    }

    public static AccountCredentialRow? TryLoadAccount(NpgsqlConnection conn, string account)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT name, password_hash, password_salt, iterations, email
            FROM accounts
            WHERE lower(name) = lower(@name)
            LIMIT 1
            """;
        cmd.Parameters.AddWithValue("name", account.Trim());
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
            return null;
        return new AccountCredentialRow(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetInt32(3),
            reader.IsDBNull(4) ? null : reader.GetString(4));
    }

    public static IReadOnlyList<string> ListAllAccountNames(NpgsqlConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT name FROM accounts";
        using var reader = cmd.ExecuteReader();
        var names = new List<string>();
        while (reader.Read())
            names.Add(reader.GetString(0));
        return names;
    }

    public static CharacterRecord? TryLoadById(NpgsqlConnection conn, string account, int characterId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = CharacterSelectSql + " WHERE c.id = @id AND lower(c.account) = lower(@account) LIMIT 1";
        cmd.Parameters.AddWithValue("id", characterId);
        cmd.Parameters.AddWithValue("account", account.Trim());
        return ReadOneCharacter(conn, cmd);
    }

    public static CharacterRecord? TryLoadByIdForUpdate(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string account,
        int characterId)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = CharacterSelectSql + " WHERE c.id = @id AND lower(c.account) = lower(@account) LIMIT 1 FOR UPDATE OF c";
        cmd.Parameters.AddWithValue("id", characterId);
        cmd.Parameters.AddWithValue("account", account.Trim());
        return ReadOneCharacter(conn, cmd);
    }

    /// <summary>One character by id alone: ids are unique across accounts.</summary>
    public static CharacterRecord? TryLoadById(NpgsqlConnection conn, int characterId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = CharacterSelectSql + " WHERE c.id = @id LIMIT 1";
        cmd.Parameters.AddWithValue("id", characterId);
        return ReadOneCharacter(conn, cmd);
    }

    /// <summary>Every saved character's id and account, ordered by id: the enumeration the store lists from.</summary>
    public static IReadOnlyList<CharacterRef> ListAllCharacterStubs(NpgsqlConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, account FROM characters ORDER BY id";
        var rows = new List<CharacterRef>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            rows.Add(new CharacterRef(reader.GetInt32(0), reader.GetString(1)));
        return rows;
    }

    public readonly record struct CharacterRef(int Id, string Account);

    public static CharacterRecord? TryLoadByName(NpgsqlConnection conn, string account, string name)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = CharacterSelectSql + " WHERE lower(c.account) = lower(@account) AND lower(c.name) = lower(@name) LIMIT 1";
        cmd.Parameters.AddWithValue("account", account.Trim());
        cmd.Parameters.AddWithValue("name", name.Trim());
        return ReadOneCharacter(conn, cmd);
    }

    /// <summary>
    /// A character's live-session lease (<c>characters.session_owner</c> / <c>session_heartbeat_ms</c>), when it has one.
    /// See <see cref="IAccountStore.IsCharacterInSession"/>.
    /// </summary>
    /// <summary>
    /// Whether a character's lease is still fresh, judged on the database clock that stamps it.
    /// See <see cref="IAccountStore.IsCharacterInSession"/>.
    /// </summary>
    public static bool IsCharacterInSession(NpgsqlConnection conn, int characterId) =>
        NormalizedStoreWriter.IsCharacterInSession(conn, tx: null, characterId);

    /// <summary>Characters on an account whose delete timer has passed and are eligible for hard delete (no clan).</summary>
    public static IReadOnlyList<int> ListExpiredHardDeletionIds(
        NpgsqlConnection conn,
        string account,
        DateTimeOffset now)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT id
            FROM characters
            WHERE lower(account) = lower(@account)
              AND clan_id = 0
              AND delete_at IS NOT NULL
              AND delete_at <= @now
            ORDER BY id
            """;
        cmd.Parameters.AddWithValue("account", account.Trim());
        cmd.Parameters.AddWithValue("now", now);
        var ids = new List<int>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            ids.Add(reader.GetInt32(0));
        return ids;
    }

    public static IReadOnlyList<CharacterRecord> ListByAccount(NpgsqlConnection conn, string account)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = CharacterSelectSql + " WHERE lower(c.account) = lower(@account) ORDER BY c.id";
        cmd.Parameters.AddWithValue("account", account.Trim());
        var rows = new List<CharacterRecord>();
        using var reader = cmd.ExecuteReader();
        var stubs = new List<CharacterStub>();
        while (reader.Read())
            stubs.Add(ReadStub(reader));
        reader.Close();

        foreach (var stub in stubs)
            rows.Add(Materialize(conn, stub));
        return rows;
    }

    const string CharacterSelectSql =
        """
        SELECT c.id, c.account, c.name, c.class_id, c.race, c.sex, c.level,
               c.hair_style, c.hair_color, c.face, c.has_position, c.x, c.y, c.z,
               c.exp, c.sp, c.title, c.newbie, c.max_hp, c.hp, c.max_mp, c.mp,
               c.clan_id, c.clan_join_expiry_unix_ms, c.clan_create_expiry_unix_ms,
               c.death_penalty_level, c.karma, c.pk_kills, c.pvp_kills,
               c.henna_dye1, c.henna_dye2, c.henna_dye3,
               c.created_at, c.last_access, c.delete_at,
               c.max_cp, c.cp, c.block_all, c.newbie_reward_mask
        FROM characters c
        """;

    sealed record CharacterStub(
        int Id,
        string Account,
        string Name,
        int ClassId,
        int Race,
        int Sex,
        int Level,
        int HairStyle,
        int HairColor,
        int Face,
        bool HasPosition,
        int X,
        int Y,
        int Z,
        long Exp,
        int Sp,
        string Title,
        bool Newbie,
        int MaxHp,
        int Hp,
        int MaxMp,
        int Mp,
        int ClanId,
        long ClanJoinExpiryUnixMs,
        long ClanCreateExpiryUnixMs,
        int DeathPenaltyLevel,
        int Karma,
        int PkKills,
        int PvpKills,
        int HennaDye1,
        int HennaDye2,
        int HennaDye3,
        DateTimeOffset CreatedAt,
        DateTimeOffset LastAccess,
        DateTimeOffset? DeleteAt,
        int MaxCp,
        int Cp,
        bool BlockAll,
        bool BlockAllKnown,
        int NewbieRewardMask);

    static CharacterRecord? ReadOneCharacter(NpgsqlConnection conn, NpgsqlCommand cmd)
    {
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
            return null;
        var stub = ReadStub(reader);
        reader.Close();
        return Materialize(conn, stub);
    }

    static CharacterStub ReadStub(NpgsqlDataReader reader) =>
        new(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetInt32(3),
            reader.GetInt32(4),
            reader.GetInt32(5),
            reader.GetInt32(6),
            reader.GetInt32(7),
            reader.GetInt32(8),
            reader.GetInt32(9),
            reader.GetBoolean(10),
            reader.GetInt32(11),
            reader.GetInt32(12),
            reader.GetInt32(13),
            reader.GetInt64(14),
            reader.GetInt32(15),
            reader.IsDBNull(16) ? "" : reader.GetString(16),
            reader.GetBoolean(17),
            reader.GetInt32(18),
            reader.GetInt32(19),
            reader.GetInt32(20),
            reader.GetInt32(21),
            reader.GetInt32(22),
            reader.GetInt64(23),
            reader.GetInt64(24),
            reader.GetInt32(25),
            reader.GetInt32(26),
            reader.GetInt32(27),
            reader.GetInt32(28),
            reader.GetInt32(29),
            reader.GetInt32(30),
            reader.GetInt32(31),
            new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(32), DateTimeKind.Utc)),
            reader.IsDBNull(33)
                ? default
                : new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(33), DateTimeKind.Utc)),
            reader.IsDBNull(34)
                ? null
                : new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(34), DateTimeKind.Utc)),
            reader.FieldCount > 35 && !reader.IsDBNull(35) ? reader.GetInt32(35) : 0,
            reader.FieldCount > 36 && !reader.IsDBNull(36) ? reader.GetInt32(36) : 0,
            reader.FieldCount > 37 && !reader.IsDBNull(37) && reader.GetBoolean(37),
            reader.FieldCount > 37 && !reader.IsDBNull(37),
            reader.FieldCount > 38 && !reader.IsDBNull(38) ? reader.GetInt32(38) : 0);

    static CharacterRecord Materialize(NpgsqlConnection conn, CharacterStub stub)
    {
        var items = LoadItems(conn, stub.Id, NormalizedStoreWriter.LocInventory, NormalizedStoreWriter.LocPaperdoll);
        var warehouse = LoadItems(conn, stub.Id, NormalizedStoreWriter.LocWarehouse);
        var freight = LoadItems(conn, stub.Id, NormalizedStoreWriter.LocFreight);
        var quests = LoadQuests(conn, stub.Id);
        var shortcuts = LoadShortcuts(conn, stub.Id);
        var autoShots = LoadAutoShots(conn, stub.Id);
        var macros = LoadMacros(conn, stub.Id);
        var learned = LoadLearnedSkills(conn, stub.Id);
        var effects = LoadEffects(conn, stub.Id);
        var classState = LoadClassState(conn, stub.Id);
        var recipes = LoadKnownRecipes(conn, stub.Id);
        var friends = LoadFriends(conn, stub.Id);
        var blocked = LoadBlocked(conn, stub.Id);
        return new CharacterRecord(
            stub.Id,
            stub.Name,
            stub.Account,
            stub.ClassId,
            stub.Race,
            stub.Sex,
            stub.Level,
            items,
            stub.HairStyle,
            stub.HairColor,
            stub.Face,
            stub.HasPosition,
            stub.X,
            stub.Y,
            stub.Z,
            stub.CreatedAt,
            stub.LastAccess,
            stub.DeleteAt,
            stub.MaxHp,
            stub.Hp,
            stub.MaxMp,
            stub.Mp,
            stub.Sp,
            Adena: 0,
            stub.Title,
            stub.ClanId,
            stub.ClanJoinExpiryUnixMs,
            stub.ClanCreateExpiryUnixMs,
            stub.Exp,
            quests,
            warehouse,
            freight,
            stub.Newbie,
            stub.NewbieRewardMask,
            shortcuts,
            autoShots,
            macros,
            learned,
            stub.DeathPenaltyLevel,
            stub.Karma,
            stub.PkKills,
            stub.PvpKills,
            KnownRecipes: recipes,
            Friends: friends,
            Blocked: blocked,
            BlockAll: stub.BlockAll,
            BlockAllKnown: stub.BlockAllKnown,
            HennaDye1: stub.HennaDye1,
            HennaDye2: stub.HennaDye2,
            HennaDye3: stub.HennaDye3,
            Effects: effects,
            ClassState: classState,
            MaxCp: stub.MaxCp,
            Cp: stub.Cp);
    }
}
