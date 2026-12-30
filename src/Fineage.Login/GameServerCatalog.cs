using Fineage.Accounts;
using Fineage.Net.Contract;

namespace Fineage.Login;

/// <summary>
/// Single-source catalog for the login server-select list (#3037). Today one world shard;
/// additional rows belong here, not in the wire handlers.
/// </summary>
public sealed class GameServerCatalog
{
    public static GameServerCatalog Default { get; } = FromEnvironment();

    public GameServerCatalog(IReadOnlyList<GameServerDefinition> servers, int maxPlayers)
    {
        Servers = servers;
        MaxPlayers = maxPlayers;
        DefaultServerId = servers.Count > 0 ? servers[0].ServerId : 0;
    }

    public IReadOnlyList<GameServerDefinition> Servers { get; }
    public int DefaultServerId { get; }
    public int MaxPlayers { get; }

    public bool TryGet(int serverId, out GameServerDefinition definition)
    {
        foreach (GameServerDefinition row in Servers)
        {
            if (row.ServerId == serverId)
            {
                definition = row;
                return true;
            }
        }

        definition = default;
        return false;
    }

    public static GameServerCatalog FromEnvironment()
    {
        int serverId = ReadInt("FINEAGE_GAME_SERVER_ID", 1, 1, int.MaxValue);
        string name = ReadString("FINEAGE_GAME_SERVER_NAME", "Fineage");
        string type = ReadString("FINEAGE_GAME_SERVER_TYPE", "normal");
        int maxPlayers = ReadInt("FINEAGE_GAME_SERVER_MAX_PLAYERS", 0, 0, 100_000);
        var servers = new[]
        {
            new GameServerDefinition(serverId, name, type, ZoneHandoff.AdvertiseHost, ZoneHandoff.AdvertisePort)
        };
        return new GameServerCatalog(servers, maxPlayers);
    }

    public async Task<ServerListMsg> BuildListAsync(
        LoginService login,
        string account,
        IZoneStatusSource zoneStatus,
        CancellationToken cancellationToken)
    {
        int lastServerId = login.GetLastServerId(account);
        ZoneStatusReading reading = await zoneStatus.ReadAsync(cancellationToken).ConfigureAwait(false);
        bool canMeasure = zoneStatus is not UnavailableZoneStatus;
        var rows = new GameServerEntryNet[Servers.Count];
        for (int i = 0; i < Servers.Count; i++)
        {
            GameServerDefinition def = Servers[i];
            (string status, string traffic) = GameServerPresence.Describe(canMeasure, reading, MaxPlayers);
            rows[i] = new GameServerEntryNet
            {
                ServerId = def.ServerId,
                Name = def.Name,
                Host = def.Host,
                Port = def.Port,
                Status = status,
                Traffic = traffic,
                Type = def.Type
            };
        }

        return new ServerListMsg { LastServerId = lastServerId, Servers = rows };
    }

    static int ReadInt(string variable, int defaultValue, int min, int max)
    {
        string? text = Environment.GetEnvironmentVariable(variable);
        if (!int.TryParse(text, out int value))
            return defaultValue;
        return Math.Clamp(value, min, max);
    }

    static string ReadString(string variable, string defaultValue)
    {
        string? text = Environment.GetEnvironmentVariable(variable);
        return string.IsNullOrWhiteSpace(text) ? defaultValue : text.Trim();
    }
}

public readonly record struct GameServerDefinition(int ServerId, string Name, string Type, string Host, int Port);

/// <summary>Maps zone reachability and player counts to retail server-select strings.</summary>
public static class GameServerPresence
{
    public static (string Status, string Traffic) Describe(bool canMeasure, ZoneStatusReading reading, int maxPlayers)
    {
        if (!canMeasure)
            return ("unknown", "unknown");
        if (!reading.Reachable)
            return ("offline", "unknown");
        if (maxPlayers <= 0)
            return ("online", "unknown");

        double ratio = reading.PlayersOnline / (double)maxPlayers;
        if (ratio >= 1.0)
            return ("traffic", "full");
        string traffic = ratio >= 0.85 ? "busy" : ratio >= 0.5 ? "normal" : "good";
        return ("online", traffic);
    }
}