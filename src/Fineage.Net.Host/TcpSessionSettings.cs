namespace Fineage.Net.Host;

public static class TcpSessionSettings
{
    // 30 min without gameplay traffic (any opcode except Ping). Ping/Pong is connection telemetry only;
    // see NetZoneServer.HandleAsync idle.Touch exclusion for NetOpcode.Ping.
    public const int DefaultIdleSeconds = 1800;

    public static TimeSpan IdleTimeout
    {
        get
        {
            string? text = Environment.GetEnvironmentVariable("FINEAGE_TCP_IDLE_SECONDS");
            if (string.IsNullOrWhiteSpace(text) || !int.TryParse(text, out int seconds))
                seconds = DefaultIdleSeconds;
            return seconds <= 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Clamp(seconds, 5, 86_400));
        }
    }
}
