namespace Fineage.Net.Host;

/// <summary>
/// Explicit protocol session states shared by Login and Zone dispatchers (SEC-9 / #1314).
/// </summary>
[Flags]
public enum ProtocolSessionState : byte
{
    None = 0,
    Connected = 1 << 0,
    Authenticated = 1 << 1,
    CharacterSelected = 1 << 2,
    EnteringWorld = 1 << 3,
    InWorld = 1 << 4,
    LeavingWorld = 1 << 5,
}