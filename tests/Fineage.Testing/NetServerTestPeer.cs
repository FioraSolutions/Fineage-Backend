using System.Net.Sockets;
using Fineage.Net.Host;

namespace Fineage.Testing;

/// <summary>Opens a guarded server <see cref="NetConnection"/> for in-process TCP test harnesses.</summary>
public static class NetServerTestPeer
{
    public static NetServerSession Open(
        TcpClient accepted,
        TcpConnectionAdmissionSettings? settings = null,
        TimeProvider? time = null,
        string endpoint = "test",
        int inboxCapacity = 64,
        int outboundCapacity = NetConnection.DefaultOutboundCapacity) =>
        NetServerSession.Open(
            accepted,
            accepted.GetStream(),
            settings ?? TcpConnectionAdmissionSettings.ProductionListen,
            time ?? TimeProvider.System,
            CancellationToken.None,
            inboxCapacity,
            endpoint,
            outboundCapacity);

    /// <summary>Marks transport authenticated so outbound-only tests skip pre-auth inbound counting.</summary>
    public static NetServerSession OpenAuthenticated(
        TcpClient accepted,
        TcpConnectionAdmissionSettings? settings = null,
        TimeProvider? time = null,
        string endpoint = "test",
        int inboxCapacity = 64,
        int outboundCapacity = NetConnection.DefaultOutboundCapacity)
    {
        NetServerSession session = Open(accepted, settings, time, endpoint, inboxCapacity, outboundCapacity);
        session.Connection.MarkTransportAuthenticated();
        return session;
    }
}