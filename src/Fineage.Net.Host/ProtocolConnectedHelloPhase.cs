namespace Fineage.Net.Host;

/// <summary>
/// When <see cref="ProtocolSessionState.Connected"/> is in the allowed mask, whether Hello must be complete or still pending.
/// </summary>
public enum ProtocolConnectedHelloPhase : byte
{
    Irrelevant = 0,
    RequireHelloIncomplete = 1,
    RequireHelloComplete = 2,
}