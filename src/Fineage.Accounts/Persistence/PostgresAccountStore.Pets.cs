using System.Collections.Concurrent;
using System.Text.Json;
using Npgsql;

namespace Fineage.Accounts;

/// <summary>
/// Pets: the <c>pets</c> table is the source of truth (Mobius <c>pets</c>, keyed by the collar's object id). Writes
/// go through the in-memory store silently (no snapshot rewrite, see <c>RunSilent</c>) and then to SQL; reads hit SQL
/// so a collar traded between characters on any process finds the same pet.
/// </summary>
public sealed partial class PostgresAccountStore
{
    public StoredPet? FindPet(int controlObjectId)
    {
        if (controlObjectId <= 0)
            return null;
        using var conn = OpenReadConnection();
        return NormalizedStoreWriter.LoadPet(conn, controlObjectId);
    }

    public IReadOnlyList<StoredPet> ListAllPets()
    {
        using var conn = OpenReadConnection();
        return NormalizedStoreWriter.LoadAllPets(conn);
    }

    public bool SavePet(StoredPet pet) =>
        RunSilent(
            () => _inner.SavePet(pet),
            conn =>
            {
                if (NormalizedStoreWriter.UpdatePetVitals(conn, null, pet))
                    return true;
                NormalizedStoreWriter.LogMissingPetVitalsOnce(pet.ControlObjectId);
                return true;
            });

    public bool DeletePet(int controlObjectId) =>
        RunSilent(() =>
        {
            _inner.DeletePet(controlObjectId);
            return controlObjectId > 0;
        }, conn =>
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM pets WHERE control_object_id = @id";
            cmd.Parameters.AddWithValue("id", controlObjectId);
            cmd.ExecuteNonQuery();
            return true;
        });

    public bool PetNameExists(string name, int npcId, int exceptControlObjectId)
    {
        if (string.IsNullOrEmpty(name) || npcId <= 0)
            return false;
        using var conn = OpenReadConnection();
        return NormalizedStoreWriter.PetNameExists(conn, name, npcId, exceptControlObjectId);
    }
}

static partial class NormalizedStoreWriter
{
    static readonly JsonSerializerOptions PetJson = new(JsonSerializerDefaults.Web);
    static readonly ConcurrentDictionary<int, byte> MissingPetVitalsLogged = new();

    /// <summary>Full row (bootstrap / snapshot sync). Normal gameplay uses vitals + economy bag writes separately.</summary>
    public static void UpsertPet(NpgsqlConnection conn, NpgsqlTransaction? tx, StoredPet pet)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "INSERT INTO pets (control_object_id, owner_character_id, npc_id, name, level, exp, cur_hp, cur_mp, fed, items, updated_at) " +
            "VALUES (@id, @owner, @npc, @name, @level, @exp, @hp, @mp, @fed, @items::jsonb, now()) " +
            "ON CONFLICT (control_object_id) DO UPDATE SET owner_character_id = excluded.owner_character_id, " +
            "npc_id = excluded.npc_id, name = excluded.name, level = excluded.level, exp = excluded.exp, " +
            "cur_hp = excluded.cur_hp, cur_mp = excluded.cur_mp, fed = excluded.fed, items = excluded.items, updated_at = now()";
        BindPetRow(cmd, pet);
        cmd.Parameters.AddWithValue("items", JsonSerializer.Serialize(pet.Items ?? [], PetJson));
        cmd.ExecuteNonQuery();
    }

    /// <summary>Vitals and metadata only on an existing row; never inserts or touches <c>items</c> (#1574).</summary>
    public static bool UpdatePetVitals(NpgsqlConnection conn, NpgsqlTransaction? tx, StoredPet pet)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "UPDATE pets SET owner_character_id = @owner, npc_id = @npc, name = @name, level = @level, exp = @exp, " +
            "cur_hp = @hp, cur_mp = @mp, fed = @fed, updated_at = now() WHERE control_object_id = @id";
        BindPetRow(cmd, pet);
        return cmd.ExecuteNonQuery() > 0;
    }

    public static void LogMissingPetVitalsOnce(int controlObjectId)
    {
        if (MissingPetVitalsLogged.TryAdd(controlObjectId, 0))
            Console.Error.WriteLine(
                $"SavePet skipped: pets row missing for control_object_id={controlObjectId} (deleted, not created yet, or stale worker entry)");
    }

    static bool PetRowExists(NpgsqlConnection conn, NpgsqlTransaction tx, int controlObjectId)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT 1 FROM pets WHERE control_object_id = @id";
        cmd.Parameters.AddWithValue("id", controlObjectId);
        using var reader = cmd.ExecuteReader();
        return reader.Read();
    }

    /// <summary>New row: full insert. Existing row: bag + owner only, unless <paramref name="replaceFullRow"/> (#1574).</summary>
    public static bool UpsertPetFromEconomy(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        StoredPet pet,
        bool replaceFullRow)
    {
        CharacterInventory.Validate(pet.Items ?? []);
        if (tx == null)
            throw new ArgumentNullException(nameof(tx));
        MissingPetVitalsLogged.TryRemove(pet.ControlObjectId, out _);
        if (PetRowExists(conn, tx, pet.ControlObjectId))
        {
            if (replaceFullRow)
                UpsertPet(conn, tx, pet with { Items = pet.Items ?? [] });
            else
                ReplacePetBagFromEconomy(conn, tx, pet.ControlObjectId, pet.OwnerCharacterId, pet.Items ?? []);
            BumpPetItemObjectIds(conn, tx, pet.Items ?? []);
            return false;
        }

        if (pet.NpcId <= 0 || pet.Level <= 0)
            throw new InvalidOperationException(
                $"economy pet upsert control={pet.ControlObjectId}: incomplete row npc={pet.NpcId} level={pet.Level}");
        UpsertPet(conn, tx, pet with { Items = pet.Items ?? [] });
        BumpPetItemObjectIds(conn, tx, pet.Items ?? []);
        return true;
    }

    public static void ReplacePetBagFromEconomy(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        int controlObjectId,
        int ownerCharacterId,
        IReadOnlyList<StoredItem> items)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "UPDATE pets SET owner_character_id = @owner, items = @items::jsonb, updated_at = now() WHERE control_object_id = @id";
        cmd.Parameters.AddWithValue("id", controlObjectId);
        cmd.Parameters.AddWithValue("owner", ownerCharacterId);
        cmd.Parameters.AddWithValue("items", JsonSerializer.Serialize(items, PetJson));
        if (cmd.ExecuteNonQuery() == 0)
            throw new InvalidOperationException(
                $"economy pet bag replace control={controlObjectId}: pets row missing");
    }

    static void BumpPetItemObjectIds(NpgsqlConnection conn, NpgsqlTransaction tx, IReadOnlyList<StoredItem> items)
    {
        long max = 0;
        foreach (var item in items)
        {
            if (item.ObjectId > max)
                max = item.ObjectId;
        }

        if (max <= 0)
            return;
        NormalizedStoreMeta.ReserveItemObjectIds(conn, tx, max, 1);
    }

    public static void DeletePetRow(NpgsqlConnection conn, NpgsqlTransaction? tx, int controlObjectId)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM pets WHERE control_object_id = @id";
        cmd.Parameters.AddWithValue("id", controlObjectId);
        cmd.ExecuteNonQuery();
        MissingPetVitalsLogged.TryRemove(controlObjectId, out _);
    }

    static void BindPetRow(NpgsqlCommand cmd, StoredPet pet)
    {
        cmd.Parameters.AddWithValue("id", pet.ControlObjectId);
        cmd.Parameters.AddWithValue("owner", pet.OwnerCharacterId);
        cmd.Parameters.AddWithValue("npc", pet.NpcId);
        cmd.Parameters.AddWithValue("name", pet.Name ?? "");
        cmd.Parameters.AddWithValue("level", pet.Level);
        cmd.Parameters.AddWithValue("exp", pet.Exp);
        cmd.Parameters.AddWithValue("hp", pet.CurHp);
        cmd.Parameters.AddWithValue("mp", pet.CurMp);
        cmd.Parameters.AddWithValue("fed", pet.Fed);
    }

    public static StoredPet? LoadPet(NpgsqlConnection conn, int controlObjectId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT owner_character_id, npc_id, name, level, exp, cur_hp, cur_mp, fed, items::text FROM pets WHERE control_object_id = @id";
        cmd.Parameters.AddWithValue("id", controlObjectId);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
            return null;
        var items = JsonSerializer.Deserialize<List<StoredItem>>(reader.GetString(8), PetJson) ?? [];
        return new StoredPet(controlObjectId, reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2), reader.GetInt32(3),
            reader.GetInt64(4), reader.GetInt32(5), reader.GetInt32(6), reader.GetInt32(7), items);
    }

    public static IReadOnlyList<StoredPet> LoadAllPets(NpgsqlConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT control_object_id, owner_character_id, npc_id, name, level, exp, cur_hp, cur_mp, fed, items::text FROM pets ORDER BY control_object_id";
        using var reader = cmd.ExecuteReader();
        var pets = new List<StoredPet>();
        while (reader.Read())
        {
            int controlObjectId = reader.GetInt32(0);
            var items = JsonSerializer.Deserialize<List<StoredItem>>(reader.GetString(9), PetJson)
                ?? throw new InvalidOperationException($"pets row control_object_id={controlObjectId}: items column is JSON null");
            pets.Add(new StoredPet(controlObjectId, reader.GetInt32(1), reader.GetInt32(2), reader.GetString(3), reader.GetInt32(4),
                reader.GetInt64(5), reader.GetInt32(6), reader.GetInt32(7), reader.GetInt32(8), items));
        }

        return pets;
    }

    /// <summary>Just the stored control object ids, ordered (see <see cref="IAccountStore.ListPetIds"/>).</summary>
    public static IReadOnlyList<int> LoadAllPetIds(NpgsqlConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT control_object_id FROM pets ORDER BY control_object_id";
        using var reader = cmd.ExecuteReader();
        var ids = new List<int>();
        while (reader.Read())
            ids.Add(reader.GetInt32(0));
        return ids;
    }

    public static bool PetNameExists(NpgsqlConnection conn, string name, int npcId, int exceptControlObjectId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT 1 FROM pets WHERE name = @name AND npc_id = @npc AND control_object_id <> @except LIMIT 1";
        cmd.Parameters.AddWithValue("name", name);
        cmd.Parameters.AddWithValue("npc", npcId);
        cmd.Parameters.AddWithValue("except", exceptControlObjectId);
        using var reader = cmd.ExecuteReader();
        return reader.Read();
    }

    /// <summary>Bootstrap / recovery: the snapshot's pets into <c>pets</c> (rows already there are replaced).</summary>
    static void SyncPets(NpgsqlConnection conn, NpgsqlTransaction tx, JsonElement root)
    {
        if (!root.TryGetProperty("pets", out var pets) || pets.ValueKind != JsonValueKind.Array)
            return;
        foreach (var row in pets.EnumerateArray())
        {
            var pet = JsonSerializer.Deserialize<StoredPet>(row.GetRawText(), PetJson);
            if (pet is { ControlObjectId: > 0, NpcId: > 0 })
                UpsertPet(conn, tx, pet with { Items = pet.Items ?? [] });
        }
    }
}
