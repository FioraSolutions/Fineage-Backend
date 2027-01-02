using Fineage.Zone.Npcs;
using Fineage.Zone.Shops;
using Fineage.Zone.Spawns;
namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    NpcCatalog? _npcMaterializeCatalog;

    NpcCatalog NpcMaterializeCatalog => _npcMaterializeCatalog ??= NpcCatalog.LoadDefault();

    (int X, int Y, int Z) ResolveSpawnPlacement(SpawnNpcDefinition def)
    {
        if (def.SpawnTerritory is { } territory)
        {
            territory.ValidateOrThrow($"spawn object {def.ObjectId} npc {def.NpcId}");
            if (SpawnTerritoryPlacement.TryAcceptAuthoredPoint(
                    territory, def.X, def.Y, def.Z, _geo, out int ax, out int ay, out int az))
                return (ax, ay, az);
            var rng = _spawnRandom.For(_regions.RegionOf(def.ObjectId, def.X, def.Y));
            if (SpawnTerritoryPlacement.TrySample(territory, rng, _geo, out int x, out int y, out int z))
                return (x, y, z);

            ZoneLog.Error(
                $"[spawn] object {def.ObjectId} npc {def.NpcId}: no valid point in spawn territory; using datapack x/y/z.");
            int fallbackZ = _geo.HasGeo(def.X, def.Y)
                ? _geo.GetHeight(def.X, def.Y, territory.SampleHeightZ)
                : def.Z;
            return (def.X, def.Y, fallbackZ);
        }

        int fixedZ = _geo.ResolveSpawnZ(def.X, def.Y, def.Z);
        return (def.X, def.Y, fixedZ);
    }

    void MaterializeSpawn(SpawnNpcDefinition def, string mapId) =>
        MaterializeNpc(def, mapId, def.MaxHp, def.MaxMp);

    /// <summary>
    /// The one builder of a template-derived NPC pawn. Every NPC that is not a player is created here — fixed spawns,
    /// quest spawns, siege structures, boats, minions, servitors and pets — so no site can hand-fill a subset of the
    /// template: combat stats, race, collision and <c>Creature.isLethalable</c> always come from the same place.
    /// <para>
    /// The builder only constructs the pawn. Everything that belongs to a lifecycle stays with the method that owns it
    /// there: the spawn slot / quest despawn timer / door table / summon ownership registration, AOI insertion
    /// (<see cref="RegisterNpcPawn"/>), walking routes, and movement flags (<c>Running</c>, <c>HomeSet</c>).
    /// </para>
    /// </summary>
    /// <param name="curHp">HP the pawn starts with; the template / row maximum when omitted.</param>
    /// <param name="curMp">MP the pawn starts with; the template / row maximum when omitted.</param>
    ZoneEntity BuildNpcPawn(SpawnNpcDefinition def, int? curHp = null, int? curMp = null)
    {
        def = MergeSpawnCombatStats(def);

        var entity = new ZoneEntity
        {
            ObjectId = def.ObjectId,
            Kind = ZoneEntityKind.Npc,
            Name = def.Name,
            Title = def.Title,
            NpcType = def.NpcType,
            X = def.X,
            Y = def.Y,
            Z = def.Z,
            Heading = def.Heading,
            NpcId = def.NpcId,
            CreatureRace = NpcMaterializeCatalog.ById.TryGetValue(def.NpcId, out var raceRow) ? raceRow.Race : "",
            Attackable = def.Attackable,
            // A respawn materializes a fresh ZoneEntity: reset the Mobius _isDead transition so the new lifecycle can
            // take damage and die again. The old corpse instance is removed by DespawnNpc and never reused.
            Dead = false,
            MaxHp = def.MaxHp,
            CurHp = Math.Clamp(curHp ?? def.MaxHp, 1, Math.Max(1, def.MaxHp)),
            MaxMp = def.MaxMp,
            CurMp = Math.Clamp(curMp ?? def.MaxMp, 0, Math.Max(0, def.MaxMp)),
            Level = def.Level,
            RewardExp = def.Exp,
            RewardSp = def.Sp,
            PAtk = def.PAtk,
            HpRegen = def.HpRegen,
            MpRegen = def.MpRegen,
            PDef = def.PDef,
            PAtkSpd = def.AttackSpeed,
            MAtkSpd = def.CastSpeed,
            BaseAccuracy = def.Accuracy,
            BaseEvasion = def.Evasion,
            BaseCritical = def.Critical,
            RandomDamage = def.RandomDamage,
            Dex = def.Dex,
            Str = def.Str,
            NpcLethalable = RequireSpawnLethalable(def),
            ShieldDef = def.ShieldDef,
            ShieldRate = def.ShieldRate,
            MAtk = def.MAtk,
            MDef = def.MDef,
            AttackRange = def.AttackRange,
            AttackType = def.AttackType,
            Rhand = def.Rhand,
            Lhand = def.Lhand,
            CollisionRadius = NpcCollisionRadius(def),
            Aggressive = def.Aggressive,
            AggroRange = def.AggroRange,
            ClanHelpRange = def.ClanHelpRange,
            Clans = def.Clans,
            IgnoreNpcIds = def.IgnoreNpcIds,
            NpcSoulShotLeft = def.SoulShot,
            NpcSoulShotChance = def.SoulShotChance,
            NpcSpiritShotLeft = def.SpiritShot,
            NpcSpiritShotChance = def.SpiritShotChance,
            DefenceTraits = def.DefenceTraits,
            WeaponVulnMul = NpcMaterializeCatalog.ById.TryGetValue(def.NpcId, out var npcTpl)
                ? npcTpl.WeaponVulnMul
                : null,
            AiSkills = FilterAttackSkills(def.AiSkills, _npcAiSupport.Get(def.NpcId)?.Suicide),
            MinSkillChance = def.MinSkillChance,
            MaxSkillChance = def.MaxSkillChance,
            AiHealSkills = _npcAiSupport.Get(def.NpcId)?.Heal,
            AiBuffSkills = _npcAiSupport.Get(def.NpcId)?.Buff,
            AiDebuffSkills = _npcAiSupport.Get(def.NpcId)?.Debuff,
            AiImmobilizeSkills = _npcAiSupport.Get(def.NpcId)?.Immobilize,
            AiSilenceSkills = _npcAiSupport.Get(def.NpcId)?.Silence,
            AiSuicideSkills = _npcAiSupport.Get(def.NpcId)?.Suicide,
            NpcAiType = ResolveMaterializedNpcAiType(def),
            GlobalAggro = -10,
            RandomAnimationEnabled = ResolveRandomAnimationEnabled(def),
        };
        if (def.NpcId > 0 && NpcMaterializeCatalog.ById.TryGetValue(def.NpcId, out var catalogTpl))
            entity.CanMove = catalogTpl.CanMove;
        entity.IsNoRndWalk = def.NpcType is "RaidBoss" or "GrandBoss";
        entity.BaseRunSpeed = def.RunSpeed;
        entity.BaseWalkSpeed = def.WalkSpeed;
        RefreshRunSpeed(entity);
        return entity;
    }

    NpcAiType ResolveMaterializedNpcAiType(SpawnNpcDefinition def)
    {
        if (def.NpcId <= 0)
            return NpcAiType.Default;
        if (_npcAiTypes.TryGet(def.NpcId, out var aiType))
            return aiType;
        // Boats, doors, and other non-attackable pawns are absent from aCis npc xml; they keep DEFAULT AI policy.
        if (!def.Attackable)
            return NpcAiType.Default;
        // Hand-built spawn rows (NetTestKit, benches) set stats on the row and use npcIds with no npcs.json template.
        if (!NpcMaterializeCatalog.ById.ContainsKey(def.NpcId))
            return NpcAiType.Default;
        return _npcAiTypes.Require(def.NpcId);
    }

    bool ResolveRandomAnimationEnabled(SpawnNpcDefinition def)
    {
        if (!NpcRandomAnimationCatalog.TypeAllowsRandomAnimation(def.NpcType))
            return false;
        if (def.NpcId > 0 && NpcMaterializeCatalog.ById.TryGetValue(def.NpcId, out var template))
            return NpcRandomAnimationRules.ResolveTemplateEnabled(template);
        return true;
    }

    /// <summary>
    /// Puts a built pawn into the world tables and the AOI. Every NPC creation site registers through here, in the
    /// same order, right after <see cref="BuildNpcPawn"/> and before its own post-build state (summon ownership,
    /// door table, quest tracking, thinking queue).
    /// </summary>
    ZoneEntity RegisterNpcPawn(ZoneEntity entity)
    {
        RefreshRunSpeed(entity);
        AssignEntityWireLife(entity);
        _byId.Add(entity.ObjectId, entity);
        if (entity.Attackable && entity.Kind == ZoneEntityKind.Npc)
            RecordAntiBotMobSpawned(entity.ObjectId);
        _aoi.Enter(entity.ObjectId, entity.X, entity.Y);
        ApplyAttackableAiScriptOnRegister(entity);
        return entity;
    }

    /// <summary>
    /// A door pawn. Doors are the one NPC family with no <c>data/npcs.json</c> row: Mobius builds them from
    /// <c>DoorTemplate</c>, so the row here is synthesized from the door data and then goes through the same
    /// <see cref="BuildNpcPawn"/>. <c>Door.java:82</c> <c>setLethalable(false)</c> runs in the constructor, before any AI
    /// or effect can touch them, so the row says <c>false</c>: a Lethal strike never rolls against a gate and only the
    /// siege damage path can break it.
    /// </summary>
    /// <param name="hp">Gate HP; the siege door upgrade ratio is already applied by the caller.</param>
    /// <param name="pDef">Physical defence, 0 when the door table carries none.</param>
    /// <param name="mDef">Magical defence, 0 when the door table carries none.</param>
    ZoneEntity BuildDoorPawn(int objectId, string name, int x, int y, int z, int hp, double pDef, double mDef,
        bool attackable, SiegeNpcInfo siege)
    {
        var def = new SpawnNpcDefinition(objectId, NpcId: 0, name, x, y, z, Heading: 0, Attackable: attackable,
            MaxHp: hp, RunSpeed: 0f, WalkSpeed: 0f, RespawnDelaySeconds: 0, RespawnRandomSeconds: 0,
            Title: "", NpcType: "Door", Level: 1, PDef: pDef, MDef: mDef, Lethalable: false);
        var entity = BuildNpcPawn(def);
        entity.SiegeNpc = siege;
        return RegisterNpcPawn(entity);
    }

    /// <summary>
    /// One Mobius-style NPC pawn from a resolved spawn row: fixed spawns, siege spawns, summon rows, and bosses
    /// all land here so combat stats always follow <see cref="SpawnCatalog.FromTemplate"/> / template merge.
    /// </summary>
    void MaterializeNpc(SpawnNpcDefinition def, string? mapId, int curHp, int curMp)
    {
        if (_byId.ContainsKey(def.ObjectId))
            return;

        var (spawnX, spawnY, spawnZ) = ResolveSpawnPlacement(def);
        var tax = MerchantTowns.For(mapId);
        def = def with { X = spawnX, Y = spawnY, Z = spawnZ };
        var entity = BuildNpcPawn(def, curHp, curMp);
        entity.Running = false;
        entity.HomeSet = true;
        entity.HomeX = spawnX;
        entity.HomeY = spawnY;
        entity.Z = spawnZ;
        entity.HomeZ = spawnZ;
        entity.ClearMoveGeoHeightCache();
        entity.MerchantCastleId = TaxCastleAt(spawnX, spawnY, spawnZ) is var zoned && zoned > 0 ? zoned : tax.CastleId;
        entity.MerchantTown = MerchantTowns.TownName(mapId);
        entity.MerchantBaseTaxPercent = tax.BaseTaxPercent;
        RegisterNpcPawn(entity);
        NoteNpcSpawned();
        AttachWalkingRoute(entity);
        SyncRandomAnimationTrack(entity);
    }

    /// <summary>
    /// Hand-built test spawn rows often omit combat stats (PDef=0). Fill from npcs.json when present so melee rolls
    /// fail loud only on genuine missing templates.
    /// <para>
    /// <c>Lethalable</c> resolves the same way as the combat stats above: the template value when the npc id has one,
    /// otherwise the row's own value, and a row that declares neither is refused by name. It is never defaulted to
    /// lethalable — the only source that says so is <c>data/npcs.json</c>, which the loader requires on every row.
    /// </para>
    /// </summary>
    SpawnNpcDefinition MergeSpawnCombatStats(SpawnNpcDefinition def)
    {
        bool? lethalableFromTemplate = null;
        if (NpcMaterializeCatalog.ById.TryGetValue(def.NpcId, out var template))
        {
            lethalableFromTemplate = template.Lethalable;
            def = def with
            {
                PAtk = def.PAtk > 0 ? def.PAtk : template.PAtk,
                PDef = def.PDef > 0 ? def.PDef : template.PDef,
                MAtk = def.MAtk > 0 ? def.MAtk : template.MAtk,
                MDef = def.MDef > 0 ? def.MDef : template.MDef,
                Level = def.Level > 1 ? def.Level : Math.Max(1, template.Level)
            };
        }

        return def with { Lethalable = lethalableFromTemplate ?? def.Lethalable };
    }

    /// <summary>
    /// The spawn row's <c>Creature.isLethalable</c>, which <see cref="MergeSpawnCombatStats"/> has already resolved
    /// from the template. A row that declares neither is refused here by name rather than materialized as lethalable.
    /// </summary>
    static bool RequireSpawnLethalable(SpawnNpcDefinition def) => def.Lethalable ?? throw new
        Fineage.Game.RequiredData.RequiredDataException(
            Fineage.Game.RequiredData.RequiredDataKind.Npc,
            def.NpcId.ToString(),
            NpcCatalog.FileName,
            $"NPC {def.NpcId} (\"{def.Name}\", object {def.ObjectId}) has no Creature.isLethalable: the spawn row " +
            "declares none and the npc has no template row");

    int NpcCollisionRadius(SpawnNpcDefinition def)
    {
        if (NpcMaterializeCatalog.ById.TryGetValue(def.NpcId, out var template) && template.CollisionRadius > 0)
            return (int)template.CollisionRadius;
        return 0;
    }
}