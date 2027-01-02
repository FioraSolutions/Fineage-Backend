using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Accounts;

namespace Fineage.Login.Net;

/// <summary>Fineage Net login path — calls <see cref="LoginService"/> directly, no V2/Interlude wire.</summary>
public sealed partial class NetLoginServer
{
    readonly LoginService _service;
    readonly TimeProvider _time;
    readonly Func<DateTimeOffset> _clock;
    readonly string _zoneHost;
    readonly int _zonePort;
    readonly int _maxMessagesPerSecond;
    readonly TimeSpan _idleTimeout;
    readonly GameServerCatalog _catalog;
    readonly IZoneStatusSource _zoneStatus;
    readonly LoginAccountSessionHub _accountSessions = new();

    public LoginAccountSessionHub AccountSessions => _accountSessions;

    public NetLoginServer(
        LoginService service,
        TimeProvider time,
        string? zoneHost = null,
        int? zonePort = null,
        Func<DateTimeOffset>? clock = null,
        int? maxMessagesPerSecond = null,
        TimeSpan? idleTimeout = null,
        GameServerCatalog? catalog = null,
        IZoneStatusSource? zoneStatus = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        _service = service;
        _time = time;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _zoneHost = string.IsNullOrWhiteSpace(zoneHost) ? "127.0.0.1" : zoneHost.Trim();
        // Tickets, the handoff validator and startup configuration share one endpoint. In particular
        // FINEAGE_ZONE_PORT must not be ignored when FINEAGE_NET_ZONE_PORT still names another Zone.
        _zonePort = zonePort is > 0 and <= 65535 ? zonePort.Value : ZoneHandoff.AdvertisePort;
        _maxMessagesPerSecond = maxMessagesPerSecond ?? LoginNetSettings.MaxMessagesPerSecond;
        _idleTimeout = idleTimeout ?? TcpSessionSettings.IdleTimeout;
        _catalog = catalog ?? GameServerCatalog.Default;
        _zoneStatus = zoneStatus ?? UnavailableZoneStatus.Instance;
    }
}
