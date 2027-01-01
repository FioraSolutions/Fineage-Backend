using Fineage.Game;

namespace Fineage.Zone.Combat;

/// <summary>
/// Interlude combat constants and pure roll helpers (melee/magic/blow/lethal, ranges).
/// Split across partials: this file holds constants / naked slots / swing timing;
/// <c>ZoneCombat.Ranges</c> and <c>ZoneCombat.Rolls</c> hold geometry and damage rolls.
/// World orchestration stays on <c>ZoneWorld*</c>.
/// </summary>
public static partial class ZoneCombat
{
    /// <summary>
    /// Interlude player physical attack range: weapon atkRange 40 (fists/1h/2h) + collision radii
    /// (player ~9 + NPC ~10-25). Mobius checks <c>isInsideRadius(target, physRange + collisions)</c>;
    /// matches <see cref="MobMeleeRange"/>. Out of range the server walks the player in (moveToPawn).
    /// </summary>
    public const int MeleeRange = 80;
    /// <summary>aCis <c>Stats.POWER_ATTACK_ANGLE</c> default for polearms (full arc in degrees).</summary>
    public const int DefaultPowerAttackAngle = 120;
    /// <summary>
    /// Ground pickup gate. Mobius never picks loot up at range: <c>PlayerAI.thinkPickUp</c> calls
    /// <c>maybeMoveToPawn(target, 36)</c> and <c>CreatureAI.maybeMoveToPawn</c> only proceeds when
    /// <c>isInsideRadius2D(target, 36 + collisionRadius)</c>; a dropped <c>Item</c> is not a Creature, so the
    /// gate is 36 + the player's template collisionRadius (9) = <b>45</b>. Anything farther runs in first.
    /// </summary>
    public const int PickupRange = 45;
    /// <summary>Mobius AI_INTENTION_PICK_UP moveToPawn offset (36) — the approach stop distance base.</summary>
    public const int PickupReach = 36;
    /// <summary>
    /// Mobius <c>CreatureAI.onIntentionInteract</c> (<c>CreatureAI.java:488</c>): <c>moveToPawn(object, 60)</c>.
    /// The walk stops at 60 + both collision radii, so the arrival check (<c>maybeMoveToPawn(target, 36)</c>) and the
    /// 3D <c>Npc.INTERACTION_DISTANCE</c> gate both pass. The 250 talk radius is the gate, never the walk: aiming the
    /// walk at 250 − slack left the pawn 230 away in XY, which is outside the 3D sphere as soon as the NPC stands on a
    /// ledge or a platform, and every bypass then answered "range".
    /// </summary>
    public const int InteractOffset = 60;
    /// <summary>Mobius RequestDropItem: isInsideRadius3D(x, y, z, 150) and |dz| &lt;= 50, else CANNOT_DISCARD_DISTANCE_TOO_FAR.</summary>
    public const int DropRange = 150;
    public const int DropMaxZDelta = 50;
    /// <summary>
    /// How far inside the reach an approach stops. Mobius <c>Creature.moveToLocation</c> backs off a flat 5 units
    /// (<c>distance -= offset - 5</c> after the offset already lost the height gap), while Fineage used to subtract 20
    /// from every reach. Twenty is nearly a third of the 80 melee reach and, on a 250 talk reach, parked the pawn 230
    /// units away — further than the 3D gate it then had to pass. The height fold itself lives in
    /// <see cref="World.ZoneWorld.ApproachStopDistance"/>.
    /// </summary>
    public const int ApproachSlack = 5;
    /// <summary>Mobius <c>CreatureTemplate</c> default <c>baseRunSpd</c> when a template has none.</summary>
    public const float DefaultPlayerRunSpeed = 120f;
    /// <summary>Mobius <c>CreatureTemplate</c> default <c>baseWalkSpd</c> when a template has none.</summary>
    public const float DefaultWalkSpeed = 50f;
    /// <summary>
    /// Interlude <c>baseMoveSpd/slowSwim</c> and <c>fastSwim</c>: 50 in every player template. Kept as the template
    /// default for swim bases we have no data for — swim speed still goes through the runSpd stat pipeline.
    /// </summary>
    public const float DefaultSwimSpeed = 50f;
    /// <summary>
    /// Mobius <c>Character.ini MaxRunSpeed</c> (250): <c>PlayerStat.getRunSpeed/getWalkSpeed</c> cap the result after
    /// the stat fold and <c>Config.RUN_SPD_BOOST</c>. Players only — NPC templates (Valakas 300) are never capped.
    /// </summary>
    public const float MaxRunSpeed = 250f;
    /// <summary>Target drift that forces a fresh MoveToPawn during an approach (Mobius follow re-issue).</summary>
    public const int ApproachRepathDistance = 40;
    /// <summary>
    /// First wait after an approach attempt that closed no distance. Mobius has no such timer: it re-runs
    /// <c>maybeMoveToPawn</c> on every AI tick and lets the geo pathfinder answer inside the tick. Fineage defers the
    /// search to a shared per-step budget, so an unreachable pawn must not ask again every step. Doubles per consecutive
    /// failure up to <see cref="ApproachRetryMaxMs"/>.
    /// </summary>
    public const int ApproachRetryMinMs = 250;
    /// <summary>Ceiling of the approach retry backoff: one attempt per second is enough to notice a target becoming reachable.</summary>
    public const int ApproachRetryMaxMs = 1_000;
    /// <summary>Tolerance at hitTime: swing lands only if attacker is still within melee range + this.</summary>
    public const int HitRangeTolerance = 40;
    /// <summary>
    /// Mobius <c>isInSurroundingRegion</c> at hitTime: the 3x3 world regions (2048 each) around the attacker. A
    /// pending hit lands unless the target has left that; reach is checked only when the swing starts.
    /// </summary>
    public const int SurroundingRegionRange = 4096;
    /// <summary>Client MoveTo within this of the approach path is a position sync, not a cancel.</summary>
    public const int ApproachPathTolerance = 80;
    /// <summary>Fallback physical stats when a template has none (Interlude fighter base / Gremlin).</summary>
    public const int DefaultPlayerPAtk = 4;
    public const int DefaultPlayerPDef = 80;
    public const int DefaultPlayerPAtkSpd = 300;
    public const int DefaultNpcPAtkSpd = 253;
    /// <summary>Mobius <c>CreatureTemplate</c> default <c>baseMAtkSpd</c> (WIT 20 → 333 on the standard NPC stat block).</summary>
    public const int MobiusBaseCastSpeed = 333;
    /// <summary>Mobius <c>Config.MAX_MATK_SPEED</c> — <c>CreatureStat.getMAtkSpd</c> clamps before the client sees cast speed.</summary>
    public const int MaxMAtkSpeed = 1999;

    /// <summary>Materialized or live cast speed after modifiers, capped like Mobius <c>getMAtkSpd</c>.</summary>
    public static int CapCastSpd(double value) => (int)Math.Min(MaxMAtkSpeed, Math.Max(1d, value));
    public const int AutoAttackTickMs = 200;

    /// <summary>Fists / 1h / 2h Mobius <c>attack_range</c>.</summary>
    public const int DefaultWeaponRange = 40;
    /// <summary>Collision allowance added to the weapon range (player ~9 + NPC radius); 40 + 40 = <see cref="MeleeRange"/>.</summary>
    public const int CollisionAllowance = MeleeRange - DefaultWeaponRange;

    /// <summary>Mobius player template <c>collisionRadius</c> (Interlude fighters/mystics are 9).</summary>
    public const int PlayerCollisionRadius = 9;

    /// <summary>
    /// Fallback NPC radius when a template has none, so <see cref="PlayerAttackReach(int)"/> stays
    /// weapon + <see cref="CollisionAllowance"/> (40 + 9 + 31 = 80).
    /// </summary>
    public const int DefaultNpcCollision = CollisionAllowance - PlayerCollisionRadius;

    /// <summary>
    /// Player reach for an auto-attack when the target's collision is unknown: weapon range +
    /// <see cref="CollisionAllowance"/> (Mobius <c>physRange + both collision radii</c> with the default NPC radius).
    /// </summary>
    public static int PlayerAttackReach(int weaponRange) => PlayerAttackReach(weaponRange, DefaultNpcCollision);

    /// <summary>
    /// One Mobius physical reach: attacker's weapon/NPC attackRange + both collision radii.
    /// The other side's attackRange is never included. Used for players and NPCs, start/hit/chase.
    /// </summary>
    public static int AttackReach(int attackRange, int casterCollision, int targetCollision) =>
        Math.Max(DefaultWeaponRange, attackRange) + Math.Max(0, casterCollision) + Math.Max(0, targetCollision);

    /// <summary>
    /// Mobius <c>maybeMoveToPawn(target, getPhysicalAttackRange())</c>: weapon attackRange + both collision radii.
    /// </summary>
    public static int PlayerAttackReach(int weaponRange, int targetCollision) =>
        AttackReach(weaponRange, PlayerCollisionRadius, targetCollision);

    /// <summary>
    /// Mobius <c>maybeMoveToPawn(target, skill.getCastRange())</c>: <c>castRange + casterRadius + targetRadius</c>.
    /// The +100 in <c>maybeMoveToPawn</c> is follow hysteresis for a moving target already being followed, not extra
    /// start range.
    /// </summary>
    public static int SkillCastReach(int castRange, int casterCollision, int targetCollision) =>
        Math.Max(0, castRange) + Math.Max(0, casterCollision) + Math.Max(0, targetCollision);

    public const int NakedLegsPDef = 18;
    public const int MysticNakedChestPDef = 15;
    public const int MysticNakedLegsPDef = 8;

    /// <summary>Mobius PlayerTemplate naked M.Def split (sum 41): ears 9, fingers 5, neck 13.</summary>
    public static readonly (PaperdollSlot Slot, int NakedMDef)[] NakedMDefBySlot =
    [
        (PaperdollSlot.Lear, 9),
        (PaperdollSlot.Rear, 9),
        (PaperdollSlot.LFinger, 5),
        (PaperdollSlot.RFinger, 5),
        (PaperdollSlot.Neck, 13),
    ];

    /// <summary>Mobius PlayerTemplate naked P.Def split (sum 80): equipping a slot replaces its share.</summary>
    public static readonly (PaperdollSlot Slot, int NakedPDef)[] NakedPDefBySlot =
    [
        (PaperdollSlot.Chest, 31),
        (PaperdollSlot.Legs, NakedLegsPDef),
        (PaperdollSlot.Head, 12),
        (PaperdollSlot.Feet, 7),
        (PaperdollSlot.Gloves, 8),
        (PaperdollSlot.Under, 3),
        (PaperdollSlot.Cloak, 1),
    ];

    /// <summary>Gremlin (20001) Mobius <c>defence physical</c>; reference for <see cref="SampleMeleeDamage"/>.</summary>
    public const double GremlinPDef = 44.444;

    /// <summary>Reference hit: base fighter (P.Atk 4) vs Gremlin through <see cref="PhysicalDamage"/> (= 6).</summary>
    public static readonly int SampleMeleeDamage = PhysicalDamage(DefaultPlayerPAtk, GremlinPDef);

    /// <summary>Mobius <c>Formulas.calculateTimeBetweenAttacks</c>: 500000 / Pspd (ms), floor 100.</summary>
    public static int AttackTimeMs(int pAtkSpd) => AttackTimeMs((double)pAtkSpd);

    /// <summary>
    /// Mobius <c>Creature.calculateTimeBetweenAttacks</c>: <c>(int)(500000 / getPAtkSpd())</c>.
    /// The divisor stays a double; truncating P.Atk.Spd first was a 2 ms miss (416.9 → 416 → 1201 vs 1199).
    /// </summary>
    public static int AttackTimeMs(double pAtkSpd) => Math.Max(100, (int)(500000d / Math.Max(1d, pAtkSpd)));

    /// <summary>Mobius <c>Creature.doAttack</c>: damage lands at timeAtk / 2.</summary>
    public static int HitTimeMs(int pAtkSpd) => AttackTimeMs(pAtkSpd) / 2;

    /// <summary>
    /// Mobius <c>Creature.doAttack</c> delay of a player swing's first hit row, from the swing start. <paramref name="timeAtkMs"/>
    /// is <c>calculateTimeBetweenAttacks</c> alone, without the bow reuse. Bow: <c>doAttackHitByBow</c> schedules its
    /// HitTask at <c>sAtk = timeAtk</c> (<c>Creature.java:1240</c>), the arrow is the hit. Dual / fist:
    /// <c>doAttackHitByDual</c> first hit at <c>timeAtk / 4</c> (the second at <c>timeAtk / 2</c>). Everything else:
    /// <c>timeToHit = timeAtk / 2</c>.
    /// </summary>
    public static long FirstHitDelayMs(WeaponType weapon, long timeAtkMs) => weapon switch
    {
        WeaponType.Bow => timeAtkMs,
        WeaponType.Dual or WeaponType.Fist => timeAtkMs / 4,
        _ => timeAtkMs / 2,
    };

    /// <summary>
    /// Mobius <c>Weapon</c> constructor: a ranged weapon with <c>reuse_delay</c> 0 defaults to 1500 ms.
    /// Interlude items.json does not store the field, so bows use this default.
    /// </summary>
    public const int DefaultBowReuseDelayMs = 1500;

    public static int WeaponReuseDelayMs(WeaponType weapon, int storedReuseDelayMs = 0) =>
        storedReuseDelayMs > 0
            ? storedReuseDelayMs
            : weapon == WeaponType.Bow ? DefaultBowReuseDelayMs : 0;

    /// <summary>Mobius <c>Creature.calculateReuseTime</c>: <c>(reuseDelay * 333) / pAtkSpd</c>.</summary>
    public static int WeaponReuseMs(int reuseDelayMs, int pAtkSpd) =>
        WeaponReuseMs(reuseDelayMs, (double)pAtkSpd);

    public static int WeaponReuseMs(int reuseDelayMs, double pAtkSpd) =>
        reuseDelayMs <= 0 ? 0 : (int)(reuseDelayMs * 333d / Math.Max(1d, pAtkSpd));

    /// <summary>
    /// Mobius <c>doAttack</c> interval until the next swing: <c>calculateTimeBetweenAttacks</c>
    /// plus bow <c>calculateReuseTime</c> (<c>Creature.java</c> schedules ready-to-act at <c>timeAtk + reuse</c>).
    /// </summary>
    public static int AttackIntervalMs(int pAtkSpd, WeaponType weapon, int storedReuseDelayMs = 0) =>
        AttackIntervalMs((double)pAtkSpd, weapon, storedReuseDelayMs);

    public static int AttackIntervalMs(double pAtkSpd, WeaponType weapon, int storedReuseDelayMs = 0) =>
        AttackTimeMs(pAtkSpd) + WeaponReuseMs(WeaponReuseDelayMs(weapon, storedReuseDelayMs), pAtkSpd);

    /// <summary>Interlude Attack hit flags (client Hit.cs): 0x20 crit, 0x80 miss.</summary>
    public const byte HitFlagCrit = 0x20;
    public const byte HitFlagMiss = 0x80;

    /// <summary>A row of the Attack packet landed (not a miss).</summary>
    public static bool HitLanded(byte flags) => (flags & HitFlagMiss) == 0;

    /// <summary>
    /// [agent 1] Mobius <c>Creature.doAttack</c> after the hit rolls (Creature.java:1218-1226): the soulshot
    /// charge is discharged only when at least one hit of the swing landed. A total miss keeps the charge.
    /// The Attack packet still carries HITFLAG_USESS: it is built from <c>isChargedShot(SOULSHOTS)</c> at swing
    /// start (Creature.java:1122) before this decision. Auto-recharge is <c>onHitTimer</c> →
    /// <c>rechargeShots(true, false)</c> (Creature.java:5248-5250) and is a no-op when still charged.
    /// Bows are the same path (<c>doAttackHitByBow</c> returns <c>!miss1</c>, Creature.java:1344-1345); the arrow
    /// is spent either way (Creature.java:1292). Spiritshot is not this path: <c>Skill.activateSkill</c> uncharges
    /// after the skill applies (Skill.java:1408-1417), whether a target resisted or not.
    /// </summary>
    public static bool ShouldDischargeSoulshot(bool charged, bool anyHitLanded) => charged && anyHitLanded;
    /// <summary>Interlude HITFLAG_USESS (0x10) | soulshot grade in the low bits.</summary>
    public const byte HitFlagSoulshot = 0x10;
    /// <summary>Interlude HITFLAG_SHLD: target blocked with a shield.</summary>
    public const byte HitFlagShield = 0x40;
    /// <summary>Mobius Config.ALT_PERFECT_SHLD_BLOCK (%).</summary>
    public const int PerfectShieldBlockPercent = 5;
    /// <summary>Mobius crit rate cap (MAX_PCRIT_RATE 500 ‰).</summary>
    public const int MaxCritPermille = 500;
    /// <summary>Mobius <c>baseRndDam</c> for every player template (fists / weapons without random_damage).</summary>
    public const int DefaultPlayerRandomDamage = 10;

    // Mobius dist/game/data/stats/hitConditionBonus.xml (Interlude).
    public const int HitBonusBack = 10, HitBonusFront = 0, HitBonusSide = 5, HitBonusHigh = 3, HitBonusLow = -3, HitBonusDark = -10;

    /// <summary>Default fighter swing (Pspd 300 → 1666 ms).</summary>
    public static readonly int AutoAttackIntervalMs = AttackTimeMs(DefaultPlayerPAtkSpd);

    /// <summary>Mobius default NPC Pspd 253 → 1976 ms per swing.</summary>
    public static readonly int MobAttackIntervalMs = AttackTimeMs(DefaultNpcPAtkSpd);
    /// <summary>aCis changeset 356 — passive/aggressive mobs leave the fight at 2000 planar units from the target.</summary>
    public const int AggroForgetRange = 2000;

    /// <summary>Mobius <c>AttackableAI.autoAttackCondition</c>: beyond this vertical gap targets are ignored.</summary>
    public const int AggroMaxZDelta = 300;

    /// <summary>Mobius melee hitTime = attack time / 2: damage lands mid-swing (client AttackShot), not on packet.</summary>
    public static readonly int PlayerMeleeHitDelayMs = HitTimeMs(DefaultPlayerPAtkSpd);
    public static readonly int MobMeleeHitDelayMs = HitTimeMs(DefaultNpcPAtkSpd);

    /// <summary>Mobius NPC physical attack range 40 + collision radii (~gremlin/player). Mob walks in until this.</summary>
    public const int MobMeleeRange = 80;
    /// <summary>Mobius <c>NpcConfig.DEFAULT_CORPSE_TIME</c> = 7 s: corpse lies (death anim) before DeleteObject.</summary>
    public const int CorpseDecayMs = 7000;
    /// <summary>Fallback NPC run speed when the template has none.</summary>
    public const float DefaultNpcRunSpeed = 120f;
}
