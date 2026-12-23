using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fineage.Accounts;

/// <summary>
/// Backup JSON for <c>store_snapshot</c>. Account credentials live only in the normalized <c>accounts</c> table;
/// the snapshot must never persist password material.
/// </summary>
public static class StoreSnapshotDocument
{
    static readonly string[] CredentialPropertyNames = ["passwordHash", "passwordSalt", "iterations"];

    /// <summary>Removes account credential fields from a full store snapshot JSON string.</summary>
    public static string ScrubCredentialSecrets(string snapshotJson)
    {
        ArgumentNullException.ThrowIfNull(snapshotJson);
        JsonNode? node = JsonNode.Parse(snapshotJson);
        if (node is not JsonObject root)
            return snapshotJson;

        if (root["accounts"] is JsonArray accounts)
        {
            foreach (JsonNode? accountNode in accounts)
            {
                if (accountNode is not JsonObject account)
                    continue;
                foreach (string name in CredentialPropertyNames)
                    account.Remove(name);
            }
        }

        return root.ToJsonString(SnapshotJsonOptions.Options);
    }

    /// <summary>Whether any account object still carries a credential field (pre-scrub legacy payloads).</summary>
    public static bool ContainsCredentialSecrets(string snapshotJson)
    {
        using var doc = JsonDocument.Parse(snapshotJson);
        if (!doc.RootElement.TryGetProperty("accounts", out var accounts) || accounts.ValueKind != JsonValueKind.Array)
            return false;

        foreach (var account in accounts.EnumerateArray())
        {
            foreach (string name in CredentialPropertyNames)
            {
                if (account.TryGetProperty(name, out var value)
                    && value.ValueKind == JsonValueKind.String
                    && !string.IsNullOrEmpty(value.GetString()))
                {
                    return true;
                }

                if (account.TryGetProperty(name, out var number) && number.ValueKind == JsonValueKind.Number)
                    return true;
            }
        }

        return false;
    }
}

/// <summary>Shared JSON options for snapshot scrub/export where camelCase must match the in-memory store.</summary>
static class SnapshotJsonOptions
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };
}