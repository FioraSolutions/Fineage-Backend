namespace Fineage.Game.Skills;

/// <summary>
/// One aCis <c>&lt;effect&gt;</c> row under <c>&lt;for&gt;</c> that can feed
/// <c>Formulas.calcEffectSuccess</c> (PR B2). Raw template attrs plus resolved power/type at import.
/// </summary>
public sealed record AcisLandEffectTemplate(
    string Name,
    string? RawEffectPower,
    string? RawEffectType,
    int? ResolvedEffectPower,
    string? ResolvedEffectType);