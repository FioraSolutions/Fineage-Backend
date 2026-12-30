using System.Text.Json.Serialization;

namespace Fineage.Login.Cabinet;

public sealed record CabinetCharactersResponse(
    IReadOnlyList<CabinetCharacterSummary> Characters);

public sealed record CabinetCharacterSummary(
    int Id,
    string Name,
    int ClassId,
    int Level,
    long Adena,
    int Karma,
    int Hp,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MaxHp,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MaxMp,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MaxCp,
    bool InWorld,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LastAccessUtc,
    int DeleteSecondsLeft);

public sealed record CabinetInventoryResponse(
    int CharacterId,
    long Adena,
    IReadOnlyList<CabinetInventoryItem> Items);

public sealed record CabinetInventoryItem(
    int ObjectId,
    int ItemId,
    int Count,
    int EnchantLevel,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PaperdollSlot,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name,
    bool TemplateMissing);