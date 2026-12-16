using System.Text.Json;
using Fineage.Game.Punishment;

namespace Fineage.Accounts;

/// <summary>The punishment state as the zone saved it in <c>world_state</c> (#996), for login's ban gate.</summary>
public static class WorldStatePunishments
{
    /// <summary>Null when the zone has never saved punishments. A row this build cannot read throws, naming it.</summary>
    public static PunishmentSnapshot? Load(IAccountStore accounts)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        var document = accounts.LoadWorldState(PunishmentStateJson.System);
        if (document == null)
            return null;
        string where = $"database world_state system='{PunishmentStateJson.System}' revision={document.Revision}";
        return ParsePunishmentDocument(document.SchemaVersion, document.Json, where);
    }

    public static PunishmentSnapshot RequireLoad(IAccountStore accounts)
    {
        PunishmentSnapshot? snapshot = Load(accounts);
        if (snapshot != null)
            return snapshot;
        throw new InvalidOperationException(
            $"punishment state is missing: no world_state row for system='{PunishmentStateJson.System}'");
    }

    public static void SeedEmptyIfMissing(IAccountStore accounts)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        if (accounts is PostgresAccountStore postgres)
        {
            postgres.SeedEmptyPunishmentIfMissing();
            return;
        }

        if (Load(accounts) != null)
            return;
        accounts.CommitEconomy([], [], [EmptyDocument(revision: 1)]);
    }

    public static WorldStateDocument EmptyDocument(long revision) =>
        new(
            PunishmentStateJson.System,
            PunishmentStateJson.SchemaVersion,
            revision,
            JsonSerializer.Serialize(new PunishmentSnapshot { Rows = [] }, PunishmentStateJson.Options));

    public static AccountBanGate Gate(IAccountStore accounts) => new(() => RequireLoad(accounts));

    public static PunishmentSnapshot? ParsePunishmentDocument(int schemaVersion, string json, string where)
    {
        if (schemaVersion != PunishmentStateJson.SchemaVersion)
            throw new InvalidOperationException(
                $"punishment state at {where} has schema version {schemaVersion}; this build reads {PunishmentStateJson.SchemaVersion}");
        using (var document = JsonDocument.Parse(json))
        {
            JsonElement rowsProp = default;
            bool foundRows = false;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!property.Name.Equals("rows", StringComparison.OrdinalIgnoreCase))
                    continue;
                rowsProp = property.Value;
                foundRows = true;
                break;
            }

            if (!foundRows)
            {
                throw new InvalidOperationException(
                    $"punishment state at {where} is missing Rows; world_state system='{PunishmentStateJson.System}'");
            }

            if (rowsProp.ValueKind == JsonValueKind.Null)
            {
                throw new InvalidOperationException(
                    $"punishment state at {where} has null Rows; world_state system='{PunishmentStateJson.System}'");
            }
        }

        PunishmentSnapshot? snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize<PunishmentSnapshot>(json, PunishmentStateJson.Options);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"punishment state at {where} is not valid: {ex.Message}", ex);
        }

        if (snapshot == null)
            throw new InvalidOperationException($"punishment state at {where} is null");
        if (snapshot.Rows == null)
        {
            throw new InvalidOperationException(
                $"punishment state at {where} has null Rows; world_state system='{PunishmentStateJson.System}'");
        }

        return snapshot;
    }

}
