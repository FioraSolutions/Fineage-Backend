using System.Net;

namespace Fineage.Login;

/// <summary>Loopback peer used for CLI and acceptance helpers that have no real remote socket.</summary>
static class LoginCliPeer
{
    public static IPEndPoint Loopback { get; } = new(IPAddress.Loopback, 1);
}