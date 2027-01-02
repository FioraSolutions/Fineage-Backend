namespace Fineage.QaBots.Navigation;

public sealed record StuckLocationSample(
    long Id,
    int X,
    int Y,
    int Z,
    int MapRegionX,
    int MapRegionY,
    string BotName,
    string Reason,
    DateTimeOffset TimestampUtc,
    bool Recovered);