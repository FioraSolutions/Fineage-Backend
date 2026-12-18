namespace Fineage.Security.Behavior;

/// <summary>Versioned wire/schema constants for gameplay behavioral events (#1194).</summary>
public static class BehavioralEventSchema
{
    public const int CurrentVersion = 1;

    public const int MaxAccountLength = 64;

    public const int MaxMapIdLength = 64;

    /// <summary>Sliding window for feature extraction.</summary>
    public const int FeatureWindowMilliseconds = 5 * 60 * 1000;

    public const int MaxEventsPerCharacter = 256;

    public const int PathCellQuantizeShift = 9;
}