using System.Text.Json.Serialization;

namespace Fineage.QaBots.Perception;

/// <summary>Structured world view for the LLM director (PR3); bounded and PII-free.</summary>
public sealed class BotPerceptionSnapshot
{
    public required string Id { get; init; }
    public required string Why { get; init; }
    public required PerceptionSelf Self { get; init; }
    public required PerceptionPlace Place { get; init; }
    public required IReadOnlyList<PerceptionNpc> Npcs { get; init; }
    public required IReadOnlyList<PerceptionMobGroup> Mobs { get; init; }
    public required PerceptionLoot Loot { get; init; }
    public required IReadOnlyList<PerceptionQuest> Quests { get; init; }
    public required IReadOnlyList<PerceptionGround> Grounds { get; init; }
    public required IReadOnlyList<string> Places { get; init; }
    public required string Plan { get; init; }
    public required PerceptionLast10Min Last10Min { get; init; }
    public required IReadOnlyList<PerceptionFailure> Failures { get; init; }
}

public sealed record PerceptionSelf(
    int Lvl,
    int Class,
    int HpPct,
    int MpPct,
    string State,
    string Weapon,
    long Adena,
    int BagPct,
    int WeightPct,
    int Shots);

public sealed record PerceptionPlace(
    string Region,
    string Area,
    string Kind,
    string? Exit);

public sealed record PerceptionNpc(
    string Ref,
    int NpcId,
    string Role,
    int Dist);

public sealed record PerceptionMobGroup(
    int NpcId,
    string Name,
    int Lvl,
    int Count,
    int Nearest);

public sealed record PerceptionLoot(
    int Mine,
    int Nearest);

public sealed record PerceptionQuest(
    int Id,
    int Step,
    string Progress);

public sealed record PerceptionGround(
    string Id,
    int Lvl,
    int Dist,
    int DeathsLastHour);

public sealed record PerceptionLast10Min(
    int Kills,
    int Deaths,
    int XpPct,
    long Looted);

public sealed record PerceptionFailure(
    string Code,
    string Summary,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? At);