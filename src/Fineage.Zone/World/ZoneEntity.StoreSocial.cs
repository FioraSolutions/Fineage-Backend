using Fineage.Zone.Geo;
using Fineage.Game;
using Fineage.Game.Quests;
using Fineage.Accounts;
using Fineage.Protocol;
using Fineage.Zone.Chat;
using Fineage.Zone.Combat;
using Fineage.Zone.Interest;
using Fineage.Zone.Npcs;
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

namespace Fineage.Zone.World;

sealed partial class ZoneEntity
{
    /// <summary>Player store/manufacture payload; null until first store access (#353 composition).</summary>
    public ZonePlayerStorePayload? Store { get; set; }

    /// <summary>Mobius <c>PrivateStoreType</c> (None / Sell / Buy).</summary>
    public byte PrivateStoreType
    {
        get => Store?.PrivateStoreType ?? 0;
        set => EnsureStore().PrivateStoreType = value;
    }

    /// <summary>Store title shown above the sitting pawn (Mobius PrivateStoreMsgSell/Buy).</summary>
    public string PrivateStoreMessage
    {
        get => Store?.PrivateStoreMessage ?? "";
        set => EnsureStore().PrivateStoreMessage = value ?? "";
    }

    /// <summary>Active sell listings while <see cref="PrivateStoreType"/> is Sell.</summary>
    public List<PrivateStoreSellListing> PrivateSellList => EnsureStore().PrivateSellList;

    /// <summary>Active buy listings while <see cref="PrivateStoreType"/> is Buy (by template id).</summary>
    public List<PrivateStoreBuyListing> PrivateBuyList => EnsureStore().PrivateBuyList;

    /// <summary>Active manufacture listings while <see cref="PrivateStoreType"/> is Manufacture.</summary>
    public List<ManufactureListing> ManufactureList => EnsureStore().ManufactureList;

    /// <summary>Mobius recipe book: known <c>RecipeList</c> ids (make-self / book open).</summary>
    public HashSet<int> KnownRecipes => EnsureStore().KnownRecipes;

    ZonePlayerStorePayload EnsureStore() => Store ??= new ZonePlayerStorePayload();

    /// <summary>NPC Mobius physical attack (0 = unknown → level placeholder). Players read the class template.</summary>
    public double PAtk
    {
        get => NpcTemplate?.PAtk ?? 0;
        set => EnsureNpcTemplate().PAtk = value;
    }

    /// <summary>NPC Mobius <c>vitals hpRegen</c>: HP restored per 3 s regen tick (players use the class table).</summary>
    public double HpRegen
    {
        get => NpcTemplate?.HpRegen ?? 0;
        set => EnsureNpcTemplate().HpRegen = value;
    }

    /// <summary>NPC Mobius <c>vitals mpRegen</c>: MP restored per 3 s regen tick.</summary>
    public double MpRegen
    {
        get => NpcTemplate?.MpRegen ?? 0;
        set => EnsureNpcTemplate().MpRegen = value;
    }

    /// <summary>NPC Mobius physical defence (0 = unknown).</summary>
    public double PDef
    {
        get => NpcTemplate?.PDef ?? 0;
        set => EnsureNpcTemplate().PDef = value;
    }

    /// <summary>NPC Mobius attack speed (Pspd, 0 = default 253).</summary>
    public int PAtkSpd
    {
        get => NpcTemplate?.PAtkSpd ?? 0;
        set => EnsureNpcTemplate().PAtkSpd = value;
    }

    /// <summary>NPC Mobius cast speed (Cspd / MAtkSpd on wire, 0 = default 333).</summary>
    public int MAtkSpd
    {
        get => NpcTemplate?.MAtkSpd ?? 0;
        init => EnsureNpcTemplate().MAtkSpd = value;
    }

    /// <summary>NPC template physical attack range (Mobius atkRange: 40 melee, 1100 archers); 0 = default.</summary>
    public int AttackRange
    {
        get => NpcTemplate?.AttackRange ?? 0;
        set => EnsureNpcTemplate().AttackRange = value;
    }

    /// <summary>Mobius <c>stats/attack type</c> (BOW, SWORD, …); empty for players or typeless NPCs.</summary>
    public string AttackType
    {
        get => NpcTemplate?.AttackType ?? "";
        init => EnsureNpcTemplate().AttackType = value ?? "";
    }

    /// <summary>Mobius <c>equipment rhand</c> item id (0 = none / player).</summary>
    public int Rhand
    {
        get => NpcTemplate?.Rhand ?? 0;
        init => EnsureNpcTemplate().Rhand = value;
    }

    /// <summary>Mobius <c>equipment lhand</c> item id (0 = none).</summary>
    public int Lhand
    {
        get => NpcTemplate?.Lhand ?? 0;
        init => EnsureNpcTemplate().Lhand = value;
    }

    /// <summary>aCis <c>getAiType()</c> for mob thinkAttack flee/cast policy.</summary>
    public Npcs.NpcAiType NpcAiType
    {
        get => NpcTemplate?.NpcAiType ?? Npcs.NpcAiType.Default;
        init => EnsureNpcTemplate().NpcAiType = value;
    }

    /// <summary>aCis scripted <c>seeThroughSilentMove</c> on <see cref="Fineage.Game.Services.AttackableAiScriptCatalog"/> spawn.</summary>
    public bool SeeThroughSilentMove
    {
        get => NpcTemplate?.SeeThroughSilentMove ?? false;
        set => EnsureNpcTemplate().SeeThroughSilentMove = value;
    }

    /// <summary>Mobius NPC <c>collisionRadius</c>; 0 when unknown (range checks then use the default NPC radius).</summary>
    public int CollisionRadius
    {
        get => NpcTemplate?.CollisionRadius ?? 0;
        init => EnsureNpcTemplate().CollisionRadius = value;
    }

    /// <summary>Mobius <c>ai isAggressive</c>; attacks players inside <see cref="AggroRange"/> on its own.</summary>
    public bool Aggressive
    {
        get => NpcTemplate?.Aggressive ?? false;
        init => EnsureNpcTemplate().Aggressive = value;
    }

    public int AggroRange
    {
        get => NpcTemplate?.AggroRange ?? 0;
        init => EnsureNpcTemplate().AggroRange = value;
    }

    /// <summary>Mobius <c>clanHelpRange</c> + <c>clanList</c>: same-clan mobs in range join the fight.</summary>
    public int ClanHelpRange
    {
        get => NpcTemplate?.ClanHelpRange ?? 0;
        init => EnsureNpcTemplate().ClanHelpRange = value;
    }

    public IReadOnlyList<string>? Clans
    {
        get => NpcTemplate?.Clans;
        init => EnsureNpcTemplate().Clans = value;
    }

    public IReadOnlyList<int>? IgnoreNpcIds
    {
        get => NpcTemplate?.IgnoreNpcIds;
        init => EnsureNpcTemplate().IgnoreNpcIds = value;
    }
    /// <summary>NPC aggro/chase payload; null until first aggro access (#353 composition).</summary>
    public ZoneNpcAggroPayload? Aggro { get; set; }

    /// <summary>NPC: Mobius AggroList (attacker objectId → hate). <see cref="AggroTargetId"/> is the most hated.</summary>
    public Dictionary<int, long> HateList => EnsureAggro().HateList;

    /// <summary>
    /// NPC: damage dealt per attacker (Mobius <c>AggroInfo.getDamage</c>). Exp/SP are paid as a share of this, so a
    /// kill belongs to everyone who hit the mob, not only to the last blow.
    /// </summary>
    public Dictionary<int, long> DamageBy => EnsureAggro().DamageBy;

    /// <summary>Max attacker level seen on this mob for deep-blue drop/spoil rolls (survives attacker despawn).</summary>
    public int HighestAttackerLevel
    {
        get => Aggro?.HighestAttackerLevel ?? 0;
        set => EnsureAggro().HighestAttackerLevel = value;
    }

    public long NextAggroScanMs
    {
        get => Aggro?.NextAggroScanMs ?? 0;
        set => EnsureAggro().NextAggroScanMs = value;
    }

    public long NextClanCallMs
    {
        get => Aggro?.NextClanCallMs ?? 0;
        set => EnsureAggro().NextClanCallMs = value;
    }

    /// <summary>Attack stance the watchers were last told (Mobius AutoAttackStart / AutoAttackStop).</summary>
    public bool StanceShown
    {
        get => Aggro?.StanceShown ?? false;
        set => EnsureAggro().StanceShown = value;
    }
    /// <summary>NPC Mobius base accuracy / evasion / crit / random spread / DEX (players use the class template).</summary>
    public double BaseAccuracy
    {
        get => NpcTemplate?.BaseAccuracy ?? 0;
        init => EnsureNpcTemplate().BaseAccuracy = value;
    }

    public double BaseEvasion
    {
        get => NpcTemplate?.BaseEvasion ?? 0;
        init => EnsureNpcTemplate().BaseEvasion = value;
    }

    public int BaseCritical
    {
        get => NpcTemplate?.BaseCritical ?? 0;
        set => EnsureNpcTemplate().BaseCritical = value;
    }

    public int RandomDamage
    {
        get => NpcTemplate?.RandomDamage ?? 0;
        set => EnsureNpcTemplate().RandomDamage = value;
    }
    /// <summary>Shared combat timing payload; null until first combat access (#353 composition).</summary>
    public ZoneEntityCombatPayload? Combat { get; set; }

    /// <summary>
    /// Mobius <c>getDEX()</c>: feeds <c>FuncMoveSpeed</c> (run/walk/swim speed × DEX bonus), accuracy, evasion and
    /// crit. Players copy it from the class template and re-copy it on class change.
    /// </summary>
    public int Dex
    {
        get => Combat?.Dex ?? 30;
        set => EnsureCombat().Dex = value;
    }

    /// <summary>Mobius <c>getSTR()</c>: the template <c>stats str</c> (default 40), read by <c>calcCrit</c> for
    /// skill crit rate. Split from <see cref="Dex"/> only because a player's STR comes from the class template.</summary>
    public int Str
    {
        get => NpcTemplate?.Str ?? NpcCatalog.DefaultStr;
        init => EnsureNpcTemplate().Str = value;
    }

    /// <summary>
    /// Mobius <c>Creature.isLethalable</c>: the flag the pawn was materialized with, taken from its
    /// <c>data/npcs.json</c> template row. There is no fallback: an NPC that carries no value is a materialization bug
    /// (or a fabricated pawn nobody declared), so it throws naming the entity instead of counting as lethalable.
    /// Mobius's own opt-outs are data here: doors and siege structures set <c>false</c> where
    /// <c>Door.java:82</c> calls <c>setLethalable(false)</c>. <see cref="ZoneWorld.Lethalable"/> folds this with the
    /// raid/grand-boss rule.
    /// </summary>
    public bool NpcLethalable
    {
        get
        {
            if (NpcTemplate?.Lethalable is { } lethalable)
                return lethalable;

            throw new InvalidOperationException(
                $"NPC entity {ObjectId} (npc {NpcId}, \"{Name}\") has no lethalable value: it was created without " +
                $"MaterializeNpc, or its template has no Creature.isLethalable in {Npcs.NpcCatalog.FileName}");
        }
        init => EnsureNpcTemplate().Lethalable = value;
    }
    /// <summary>NPC Mobius shield defence / block rate (players read the equipped shield).</summary>
    public int ShieldDef
    {
        get => NpcTemplate?.ShieldDef ?? 0;
        init => EnsureNpcTemplate().ShieldDef = value;
    }

    public int ShieldRate
    {
        get => NpcTemplate?.ShieldRate ?? 0;
        init => EnsureNpcTemplate().ShieldRate = value;
    }

    /// <summary>NPC Mobius magic attack / defence.</summary>
    public double MAtk
    {
        get => NpcTemplate?.MAtk ?? 0;
        set => EnsureNpcTemplate().MAtk = value;
    }

    public double MDef
    {
        get => NpcTemplate?.MDef ?? 0;
        set => EnsureNpcTemplate().MDef = value;
    }
    /// <summary>Mobius ChargedShot SOULSHOTS: weapon is charged; next swing doubles P.Atk and clears it.</summary>
    public bool SoulshotCharged
    {
        get => Status?.SoulshotCharged ?? false;
        set => EnsureStatus().SoulshotCharged = value;
    }

    /// <summary>0 none, 1 spiritshot, 2 blessed spiritshot (Mobius ShotType SPIRITSHOTS / BLESSED_SPIRITSHOTS).</summary>
    public int SpiritshotCharge
    {
        get => Status?.SpiritshotCharge ?? 0;
        set => EnsureStatus().SpiritshotCharge = value;
    }

    /// <summary>
    /// Spirit charge captured for the in-flight magic effect (debuff land / heal bonus). 0 = none; read only during effect.
    /// </summary>
    public int EffectSpiritshotCharge
    {
        get => Status?.EffectSpiritshotCharge ?? 0;
        set
        {
            if (value <= 0)
            {
                if (Status != null)
                    Status.EffectSpiritshotCharge = 0;
                return;
            }
            EnsureStatus().EffectSpiritshotCharge = value;
        }
    }

    /// <summary>Mobius RollingDice flood protector: unix ms when the next dice roll is allowed.</summary>
    public long DiceReadyAtMs
    {
        get => Status?.DiceReadyAtMs ?? 0;
        set => EnsureStatus().DiceReadyAtMs = Math.Max(0, value);
    }

    /// <summary>Mobius force charges (Sonic Focus / Focus Force); surfaced in EtcStatusUpdate.</summary>
    public int ForceCharges
    {
        get => Status?.ForceCharges ?? 0;
        set => EnsureStatus().ForceCharges = Math.Clamp(value, 0, 7);
    }

    /// <summary>Mobius <c>ResetChargesTask</c> deadline (runtime only; not persisted on relog).</summary>
    public long ForceChargeResetAtUnixMs
    {
        get => Status?.ForceChargeResetAtUnixMs ?? 0;
        set => EnsureStatus().ForceChargeResetAtUnixMs = Math.Max(0, value);
    }
    /// <summary>NPC remaining Mobius SoulShot stock (template starting count; decremented on fire).</summary>
    public int NpcSoulShotLeft
    {
        get => NpcTemplate?.NpcSoulShotLeft ?? 0;
        set => EnsureNpcTemplate().NpcSoulShotLeft = value;
    }

    /// <summary>NPC SoulShotRate % (template).</summary>
    public int NpcSoulShotChance
    {
        get => NpcTemplate?.NpcSoulShotChance ?? 0;
        set => EnsureNpcTemplate().NpcSoulShotChance = value;
    }

    /// <summary>NPC remaining SpiritShot stock.</summary>
    public int NpcSpiritShotLeft
    {
        get => NpcTemplate?.NpcSpiritShotLeft ?? 0;
        set => EnsureNpcTemplate().NpcSpiritShotLeft = value;
    }

    public int NpcSpiritShotChance
    {
        get => NpcTemplate?.NpcSpiritShotChance ?? 0;
        set => EnsureNpcTemplate().NpcSpiritShotChance = value;
    }

    /// <summary>Mobius <c>Npc.isChargedShot(SOULSHOTS)</c>.</summary>
    public bool NpcSoulshotCharged
    {
        get => NpcTemplate?.NpcSoulshotCharged ?? false;
        set => EnsureNpcTemplate().NpcSoulshotCharged = value;
    }

    /// <summary>Mobius <c>Npc.isChargedShot(SPIRITSHOTS)</c>.</summary>
    public bool NpcSpiritshotCharged
    {
        get => NpcTemplate?.NpcSpiritshotCharged ?? false;
        set => EnsureNpcTemplate().NpcSpiritshotCharged = value;
    }

    /// <summary>
    /// Folded aCis <c>*WpnVuln</c> multipliers from NPC skillList passives (<c>gen_acis_npc_weapon_vulns.py</c>).
    /// Keys are catalog stat names (<c>bowWpnVuln</c>, …); values are the folded product per stat.
    /// </summary>
    public IReadOnlyDictionary<string, double>? WeaponVulnMul { get; set; }

    /// <summary>Mobius weapon <c>_defenceTraits</c> multipliers (sword/bow/…); null = all 1.0.</summary>
    public IReadOnlyDictionary<string, double>? DefenceTraits
    {
        get => NpcTemplate?.DefenceTraits;
        init => EnsureNpcTemplate().DefenceTraits = value;
    }

    /// <summary>Mobius AI attack skills (skillList ∩ skill-combat); null = melee only.</summary>
    public IReadOnlyList<Fineage.Zone.Npcs.NpcAiSkill>? AiSkills
    {
        get => NpcTemplate?.AiSkills;
        init => EnsureNpcTemplate().AiSkills = value;
    }

    /// <summary>Mobius AISkillScope.HEAL rows (self/clan heal when wounded).</summary>
    public IReadOnlyList<Fineage.Zone.Npcs.NpcAiSupportSkill>? AiHealSkills
    {
        get => NpcTemplate?.AiHealSkills;
        set => EnsureNpcTemplate().AiHealSkills = value;
    }

    /// <summary>Mobius AISkillScope.BUFF rows (self buff when missing).</summary>
    public IReadOnlyList<Fineage.Zone.Npcs.NpcAiSupportSkill>? AiBuffSkills
    {
        get => NpcTemplate?.AiBuffSkills;
        set => EnsureNpcTemplate().AiBuffSkills = value;
    }
}
