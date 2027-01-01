namespace Fineage.Zone.Spawns;

/// <summary>
/// One fixed Mobius-style spawn row. Name, attackable, hp, and speeds come from the row
/// when the JSON sets them (Cedric gremlins). Otherwise they come from <c>data/npcs.json</c>.
/// Title and type always come from the template.
/// </summary>
public sealed record SpawnNpcDefinition(
    int ObjectId,
    int NpcId,
    string Name,
    int X,
    int Y,
    int Z,
    int Heading,
    bool Attackable,
    int MaxHp,
    float RunSpeed,
    float WalkSpeed,
    int RespawnDelaySeconds,
    int RespawnRandomSeconds,
    string Title = "",
    string NpcType = "",
    int Level = 1,
    long Exp = 0,
    int Sp = 0,
    // Defaults match L1 Gremlin (npcs.json) so hand-built test rows swing without
    // omitting combat stats. SpawnCatalog always overwrites from the template.
    double PAtk = 8.475,
    double PDef = 44.444,
    int AttackSpeed = 0,
    int CastSpeed = 0,
    double Accuracy = 0,
    double Evasion = 0,
    int Critical = 0,
    int RandomDamage = 0,
    int Dex = 30,
    /// <summary>Mobius <c>stats str</c> (default 40); only the blow crit rate reads it.</summary>
    int Str = 40,
    int ShieldDef = 0,
    int ShieldRate = 0,
    double MAtk = 0,
    double MDef = 0,
    int AttackRange = 0,
    bool Aggressive = false,
    int AggroRange = 0,
    int ClanHelpRange = 0,
    IReadOnlyList<string>? Clans = null,
    IReadOnlyList<int>? IgnoreNpcIds = null,
    double HpRegen = 0,
    double MpRegen = 0,
    int MaxMp = 0,
    int SoulShot = 0,
    int SoulShotChance = 0,
    int SpiritShot = 0,
    int SpiritShotChance = 0,
    IReadOnlyDictionary<string, double>? DefenceTraits = null,
    IReadOnlyList<Fineage.Zone.Npcs.NpcAiSkill>? AiSkills = null,
    int MinSkillChance = 7,
    int MaxSkillChance = 15,
    string AttackType = "",
    int Rhand = 0,
    int Lhand = 0,
    SpawnPeriodOfDay PeriodOfDay = SpawnPeriodOfDay.Any,
    /// <summary>
    /// Mobius <c>Creature.isLethalable</c> from the npc template row. Defaults to <c>null</c> = "this row does not
    /// decide", never to lethalable: <see cref="ZoneWorld.MaterializeNpc"/> always overwrites it from
    /// <c>data/npcs.json</c>, and the template itself refuses to load without the flag.
    /// </summary>
    bool? Lethalable = null,
    /// <summary>aCis/Mobius territory spawn polygon; fixed rows omit this.</summary>
    SpawnTerritoryDefinition? SpawnTerritory = null);

public sealed record SpawnMapDefinition(
    string MapId,
    bool Enabled,
    IReadOnlyList<SpawnNpcDefinition> Npcs);
