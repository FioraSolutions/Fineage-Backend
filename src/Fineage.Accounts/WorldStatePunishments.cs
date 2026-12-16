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
        if (Load(accounts) != null)
            return;
        accounts.CommitEconomy([], [], [EmptyDocument(revision: 1)]);
    }

    public static WorldStateDocument EmptyDocument(long revision) =>
        new(
            PunishmentStateJson.System,
            PunishmentStateJson.SchemaVersion,
            revision,
            JsonSerializer.Serialize(new PunishmentSnapshot(), PunishmentStateJson.Options));

    public static AccountBanGate Gate(IAccountStore accounts) => new(() => RequireLoad(accounts));

    public static PunishmentSnapshot? ParsePunishmentDocument(int schemaVersion, string json, string where)
    {
        if (schemaVersion != PunishmentStateJson.SchemaVersion)
            throw new InvalidOperationException(
                $"punishment state at {where} has schema version {schemaVersion}; this build reads {PunishmentStateJson.SchemaVersion}");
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
        snapshot.Rows ??= [];
        return snapshot;
    }

}
