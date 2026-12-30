using Fineage.Net.Contract;

namespace Fineage.Net.Host;

/// <summary>
/// Single source of truth for whether a client opcode is allowed in the current session state (#1314).
/// </summary>
public readonly record struct ProtocolAdmissionContext(
    ProtocolSessionState State,
    bool HelloCompleted,
    bool ZoneHealthProbe = false);

public static class ProtocolStateGate
{
    public static bool TryAdmit(
        ProtocolEndpoint endpoint,
        ushort opcode,
        NetConnection conn,
        out string code,
        out string message) =>
        TryAdmit(
            endpoint,
            opcode,
            conn.SessionState.Snapshot(),
            conn.ZoneHealthProbe,
            out code,
            out message);

    public static bool TryAdmit(
        ProtocolEndpoint endpoint,
        ushort opcode,
        ProtocolSessionSnapshot session,
        bool zoneHealthProbe,
        out string code,
        out string message) =>
        TryAdmit(
            endpoint,
            opcode,
            new ProtocolAdmissionContext(session.State, session.HelloCompleted, zoneHealthProbe),
            out code,
            out message);

    public static bool TryAdmit(
        ProtocolEndpoint endpoint,
        ushort opcode,
        in ProtocolAdmissionContext context,
        out string code,
        out string message)
    {
        if (endpoint == ProtocolEndpoint.Zone
            && opcode == NetOpcode.Ping
            && context.State == ProtocolSessionState.Connected
            && context.HelloCompleted
            && context.ZoneHealthProbe)
        {
            code = "";
            message = "";
            return true;
        }

        if (endpoint == ProtocolEndpoint.Zone
            && context.ZoneHealthProbe
            && context.HelloCompleted
            && context.State == ProtocolSessionState.Connected
            && opcode != NetOpcode.Ping)
        {
            code = "health_probe_only";
            message =
                $"Opcode {NetOpcodeTable.Format(opcode)} is not allowed on a zone health probe connection "
                + "(only optional Ping before disconnect).";
            return false;
        }

        if (!TryGetPolicy(endpoint, opcode, out ProtocolOpcodeAdmission admission))
        {
            code = "unknown_opcode";
            message = NetOpcodeTable.DescribeUnknown(opcode);
            return false;
        }

        if (!IsAllowedInState(admission, context.State, context.HelloCompleted))
        {
            code = "protocol_state";
            message =
                $"Opcode {NetOpcodeTable.Format(opcode)} is not allowed while session state is {context.State} "
                + $"(helloCompleted={context.HelloCompleted}).";
            return false;
        }

        code = "";
        message = "";
        return true;
    }

    public static IReadOnlyDictionary<ushort, ProtocolOpcodeAdmission> Admissions(ProtocolEndpoint endpoint) =>
        endpoint switch
        {
            ProtocolEndpoint.Login => LoginProtocolOpcodePolicy.Admissions,
            ProtocolEndpoint.Zone => ZoneProtocolOpcodePolicy.Admissions,
            _ => throw new ArgumentOutOfRangeException(nameof(endpoint), endpoint, "Unknown protocol endpoint."),
        };

    static bool TryGetPolicy(ProtocolEndpoint endpoint, ushort opcode, out ProtocolOpcodeAdmission admission) =>
        endpoint switch
        {
            ProtocolEndpoint.Login => LoginProtocolOpcodePolicy.TryGetAdmission(opcode, out admission),
            ProtocolEndpoint.Zone => ZoneProtocolOpcodePolicy.TryGetAdmission(opcode, out admission),
            _ => throw new ArgumentOutOfRangeException(nameof(endpoint), endpoint, "Unknown protocol endpoint."),
        };

    static bool IsAllowedInState(
        ProtocolOpcodeAdmission admission,
        ProtocolSessionState state,
        bool helloCompleted)
    {
        if ((admission.States & state) == 0)
            return false;

        if (state != ProtocolSessionState.Connected
            || admission.ConnectedHello == ProtocolConnectedHelloPhase.Irrelevant)
            return true;

        return admission.ConnectedHello switch
        {
            ProtocolConnectedHelloPhase.RequireHelloIncomplete => !helloCompleted,
            ProtocolConnectedHelloPhase.RequireHelloComplete => helloCompleted,
            _ => false,
        };
    }
}