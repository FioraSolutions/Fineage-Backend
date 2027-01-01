namespace Fineage.QaBots.Sdk;

public sealed record QaHighSignalEntry(
    DateTimeOffset At,
    string Kind,
    string Name,
    string Detail);