using Fineage.Zone.Geo;
using Fineage.Game;
using Fineage.Game.Quests;
using Fineage.Accounts;
using Fineage.Protocol;
using Fineage.Zone.Chat;
using Fineage.Zone.Combat;
using Fineage.Zone.Interest;
using Fineage.Zone.Spawns;
using Fineage.Zone.Drops;
using Fineage.Zone.Bosses;
using Fineage.Game.Shops;
using Fineage.Zone.NpcHtml;
using Fineage.Zone.Shops;
using Fineage.Zone.SevenSigns;
using Fineage.Zone.Dungeons;
using Fineage.Zone.Siege;
using Fineage.Zone.Olympiad;
using Fineage.Game.Services;
using Fineage.Zone.Simulation;

namespace Fineage.Zone.World;

sealed partial class ZoneEntity : IRegionMember
{
    ActiveSets _activeSets;

    public int ObjectId { get; init; }

    /// <summary>The scheduling sets this entity is in; the owning region indexes them.</summary>
    public ActiveSets ActiveSets => _activeSets;

    ActiveSets IRegionMember.ActiveSets
    {
        get => _activeSets;
        set => _activeSets = value;
    }
    public ZoneEntityKind Kind { get; init; }
    /// <summary>Mobius template <c>race</c> (UNDEAD, HUMANOID, …). NPCs only.</summary>
    public string CreatureRace { get; init; } = "";
    /// <summary>Display name. Init for most spawns; pets may rename once (Mobius <c>RequestChangePetName</c>).</summary>
    public string Name { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>NPC template payload; null until first template access (#353 composition).</summary>
    public ZoneNpcTemplatePayload? NpcTemplate { get; set; }

    /// <summary>Mobius instance type (Merchant, Guard, Monster, …).</summary>
    public string NpcType
    {
        get => NpcTemplate?.NpcType ?? "";
        init => EnsureNpcTemplate().NpcType = value ?? "";
    }
    public int X { get; set; }
    public int Y { get; set; }
    public int Z { get; set; }
    /// <summary>Facing 0..65535 (Mobius heading); updated while moving and when swinging at a target.</summary>
    public int Heading { get; set; }
    /// <summary>What a player has asked for and the simulation carries out (auto attack, approach, pending actions); written only from commands and stages.</summary>
    PlayerIntent? _intent;
    public PlayerIntent Intent => _intent ??= new PlayerIntent(this);
    /// <summary>The swing in flight (Mobius <c>_attackEndTime</c>), players and NPCs alike; written by the attack pipeline.</summary>
    public Combat.AttackState Attack { get; } = new();

    /// <summary>Next Mobius Fear onActionTime. Shared by players and mobs so a mob flees the caster, not its hate target.</summary>
    public long FearFleeAtUnixMs { get; set; }
    /// <summary>Mobius <c>ArenaZone</c> membership already announced (enter/leave combat zone).</summary>
    public bool InArena { get; set; }
    /// <summary>Mobius <c>Attackable._absorbersList</c>: player object id → monster HP when their Soul Crystal landed.</summary>
    public Dictionary<int, int>? SoulAbsorbers { get; set; }
    /// <summary>Mobius <c>npc.setScriptValue(1)</c> after an onAttack step spawned helpers (once per mob).</summary>
    public bool QuestAttackSpawned { get; set; }
    /// <summary>Set on NPCs a quest step raised: owner, despawn timer, saga summon data.</summary>
    public QuestSpawnState? QuestSpawn { get; set; }
    /// <summary>Dimensional rift room mob: which party instance owns this spawn.</summary>
    public int RiftPartyId { get; set; }
    /// <summary>Festival instance mob owned by one party run.</summary>
    public int FestivalPartyId { get; set; }
    /// <summary>Mobius festival monster blood offering multiplier (1, 2, or 5).</summary>
    public int FestivalOfferingBonus { get; set; } = 1;
    /// <summary>Players: changes on class transfer (Mobius setClassId).</summary>
    public int ClassId { get; set; }
    public int NpcId
    {
        get => NpcTemplate?.NpcId ?? 0;
        init => EnsureNpcTemplate().NpcId = value;
    }

    public bool Attackable
    {
        get => NpcTemplate?.Attackable ?? false;
        init => EnsureNpcTemplate().Attackable = value;
    }
    /// <summary>Shared vitals payload; null until first HP/MP/XP access (#353 composition).</summary>
    public ZoneEntityVitalsPayload? Vitals { get; set; }

    public int CurHp
    {
        get => Vitals?.CurHp ?? 0;
        set
        {
            EnsureVitals().CurHp = value;
            // Mobius PlayerStatus.setCurrentHp (PlayerStatus.java:315-327) runs the tutorial's 30% test after the write,
            // for every caller: damage, drain, lethal, regen and the login restore. No hook is attached until the player
            // is inserted into the world, so building the entity from the DB never notifies; the insert applies the
            // loaded HP through this setter once the hook exists (Mobius Player.java:6674).
            HpChanged?.Invoke(this);
        }
    }

    public int MaxHp
    {
        get => Vitals?.MaxHp ?? 0;
        set => EnsureVitals().MaxHp = value;
    }

    public int CurMp
    {
        get => Vitals?.CurMp ?? 0;
        set => EnsureVitals().CurMp = value;
    }

    public int MaxMp
    {
        get => Vitals?.MaxMp ?? 0;
        set => EnsureVitals().MaxMp = value;
    }

    public int CurCp
    {
        get => Vitals?.CurCp ?? 0;
        set => EnsureVitals().CurCp = value;
    }

    public int MaxCp
    {
        get => Vitals?.MaxCp ?? 0;
        set => EnsureVitals().MaxCp = value;
    }

    public int Level
    {
        get => Vitals?.Level ?? 1;
        set => EnsureVitals().Level = value;
    }

    public long Exp
    {
        get => Vitals?.Exp ?? 0;
        set => EnsureVitals().Exp = value;
    }

    /// <summary>Mobius <c>_expBeforeDeath</c>: set on death penalty, cleared when a resurrection restores exp.</summary>
    public long ExpBeforeDeath
    {
        get => Vitals?.ExpBeforeDeath ?? 0;
        set => EnsureVitals().ExpBeforeDeath = value;
    }

    /// <summary>Mobius <c>_reviveRequested</c>.</summary>
    public bool ReviveRequested
    {
        get => Vitals?.ReviveRequested ?? false;
        set => EnsureVitals().ReviveRequested = value;
    }

    /// <summary>Mobius <c>_revivePower</c> (restore percent).</summary>
    public double RevivePower
    {
        get => Vitals?.RevivePower ?? 0;
        set => EnsureVitals().RevivePower = value;
    }

    public int Sp
    {
        get => Vitals?.Sp ?? 0;
        set => EnsureVitals().Sp = value;
    }
    /// <summary>NPC kill reward from the Mobius template (acquire exp/sp). Zero for players.</summary>
    public long RewardExp
    {
        get => NpcTemplate?.RewardExp ?? 0;
        init => EnsureNpcTemplate().RewardExp = value;
    }

    public int RewardSp
    {
        get => NpcTemplate?.RewardSp ?? 0;
        init => EnsureNpcTemplate().RewardSp = value;
    }
    public QuestJournal Quests { get; set; } = new();
    /// <summary>When true, regen rates double (classic sitting rest).</summary>
    public bool Sitting
    {
        get => Vitals?.Sitting ?? false;
        set => EnsureVitals().Sitting = value;
    }

    /// <summary>
    /// Mobius <c>_sittingInProgress</c>: the 2500 ms sit/stand animation lock (<c>SitDownTask</c> / <c>StandUpTask</c>).
    /// A stand keeps <see cref="Sitting"/> true until the lock ends, exactly like Mobius.
    /// </summary>
    public bool SittingInProgress => (Vitals?.SitTransitionDueMs ?? 0) > 0;

    public long SitTransitionDueMs
    {
        get => Vitals?.SitTransitionDueMs ?? 0;
        set => EnsureVitals().SitTransitionDueMs = value;
    }

    public bool SitTransitionStanding
    {
        get => Vitals?.SitTransitionStanding ?? false;
        set => EnsureVitals().SitTransitionStanding = value;
    }

    /// <summary>
    /// Mobius <c>_isFakeDeath</c>. The pawn keeps full HP/MP and is never <see cref="Dead"/>; it just plays the death
    /// animation (<c>ChangeWaitType WT_START_FAKEDEATH</c>), drops every mob's hate and refuses actions until it wakes.
    /// </summary>
    public bool FakeDeath
    {
        get => Vitals?.FakeDeath ?? false;
        set => EnsureVitals().FakeDeath = value;
    }

    ZoneEntityVitalsPayload EnsureVitals() => Vitals ??= new ZoneEntityVitalsPayload();

    /// <summary>
    /// Every HP assignment on this entity, whoever makes it. The zone subscribes it once per live player to repeat
    /// Mobius <c>PlayerStatus.setCurrentHp</c>: the tutorial hears <c>CE45</c> at or under 30% of max HP regardless of
    /// what changed the HP (<c>PlayerStatus.java:315-327</c>). Not an entity callback: it has no owner reference and
    /// stays a plain hook so the setter does not reach into the world.
    /// </summary>
    public Action<ZoneEntity>? HpChanged { get; set; }

    /// <summary>
    /// Stored HP read at load, before the world exists for this body. The insert assigns it through
    /// <see cref="CurHp"/> after subscribing <see cref="HpChanged"/>, which is the Mobius login order: read the row,
    /// then <c>setCurrentHp</c> (<c>Player.java:6674</c>), so the tutorial's CE45 test runs for a login exactly as it
    /// runs for damage and needs no separate check. Null once applied: the value is a one-shot restore, never a live
    /// source, so a replayed insert or a reconnect cannot write the stored bar over the current one. A later enter
    /// builds a new entity and loads a fresh value from the store.
    /// </summary>
    internal int? HpRestoreFromLoad { get; set; }
}
