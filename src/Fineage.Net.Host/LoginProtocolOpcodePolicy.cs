using Fineage.Net.Contract;

namespace Fineage.Net.Host;

/// <summary>Client opcode admission for the Login TCP dispatcher (#1314).</summary>
public static class LoginProtocolOpcodePolicy
{
    static readonly IReadOnlyDictionary<ushort, ProtocolOpcodeAdmission> Table = Build();

    public static IReadOnlyDictionary<ushort, ProtocolOpcodeAdmission> Admissions => Table;

    public static bool TryGetAdmission(ushort opcode, out ProtocolOpcodeAdmission admission) =>
        Table.TryGetValue(opcode, out admission);

    static Dictionary<ushort, ProtocolOpcodeAdmission> Build()
    {
        var connectedHelloDone = new ProtocolOpcodeAdmission(
            ProtocolSessionState.Connected,
            ProtocolConnectedHelloPhase.RequireHelloComplete);
        var lobby = new ProtocolOpcodeAdmission(
            ProtocolSessionState.Authenticated | ProtocolSessionState.CharacterSelected);

        return new Dictionary<ushort, ProtocolOpcodeAdmission>
        {
            [NetOpcode.Hello] = new(
                ProtocolSessionState.Connected,
                ProtocolConnectedHelloPhase.RequireHelloIncomplete),
            [NetOpcode.Auth] = connectedHelloDone,
            [NetOpcode.ListCharacters] = lobby,
            [NetOpcode.CreateCharacter] = lobby,
            [NetOpcode.DeleteCharacter] = lobby,
            [NetOpcode.RestoreCharacter] = lobby,
            [NetOpcode.SelectCharacter] = new(ProtocolSessionState.Authenticated),
            [NetOpcode.ListServers] = lobby,
            [NetOpcode.SelectServer] = lobby,
        };
    }
}