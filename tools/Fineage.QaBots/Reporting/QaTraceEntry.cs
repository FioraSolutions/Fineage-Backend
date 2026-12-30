namespace Fineage.QaBots.Reporting;

public sealed record QaTraceEntry(DateTimeOffset At, string Direction, string Opcode, string Detail);