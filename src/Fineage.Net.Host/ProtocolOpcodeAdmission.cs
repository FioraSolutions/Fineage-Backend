namespace Fineage.Net.Host;

public readonly record struct ProtocolOpcodeAdmission(
    ProtocolSessionState States,
    ProtocolConnectedHelloPhase ConnectedHello = ProtocolConnectedHelloPhase.Irrelevant);