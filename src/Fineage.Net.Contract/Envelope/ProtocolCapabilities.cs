namespace Fineage.Net.Contract
{
    /// <summary>Negotiated in Hello / HelloAck.</summary>
    public sealed class ProtocolCapabilities
    {
        public byte Major { get; set; } = PacketEnvelope.ProtocolMajor;
        public byte Minor { get; set; } = PacketEnvelope.ProtocolMinor;
        public string ClientName { get; set; } = "";
        public uint FeatureFlags { get; set; }

        public const uint FeatureSession = 1 << 0;
        public const uint FeatureLobby = 1 << 1;
        public const uint FeatureWorldPresence = 1 << 2;
        /// <summary>Zone Ping/Pong keepalive (<see cref="NetOpcode.Ping"/> / <see cref="NetOpcode.Pong"/>).</summary>
        public const uint FeaturePing = 1 << 3;
        /// <summary>Login server list between Auth and character lobby (#3037).</summary>
        public const uint FeatureServerSelect = 1 << 4;
        /// <summary>Zone Hello (+ optional Ping) reachability probe without zone auth (#3037).</summary>
        public const uint FeatureZoneHealthProbe = 1 << 5;
    }
}
