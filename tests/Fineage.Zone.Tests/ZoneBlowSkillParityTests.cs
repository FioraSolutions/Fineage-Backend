using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.RequiredData;
using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Npcs;
using Fineage.Zone.Simulation;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1254 blow parity on real data. Mobius runs one blow path for every attacker/target pair
/// (<c>Formulas.calcBlowSuccess</c> <c>Formulas.java:1740</c>; <c>calcBlowDamage</c> <c>:521</c>;
/// <c>calcBackstabDamage</c> <c>:594</c>; <c>calcCrit(attacker, target, skill)</c> <c>:1035</c>; the effect handlers
/// <c>FatalBlow</c> / <c>Backstab</c> under <c>dist/game/data/scripts/handlers/effecthandlers/</c> only pick the formula).
///
/// Nothing here reaches into the world: the player casts through <see cref="ZoneWorld.TrySkillUseAsync"/>, the
/// monster comes from the world's own spawn table and casts through its skill-chance roll, and every hit is
/// resolved by the combat tick that is due. A rule that only works when a test pokes the world by hand cannot pass.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ZoneBlowSkillParityTests
{
    /// <summary>Ant Patrol, <c>data/npcs.json</c>: level 34, pAtk 121.20802, randomDamage 30, AI skill 4067 lv3.</summary>
    const int AntPatrol = 20084;
    /// <summary>NPC Mortal Blow, <c>data/skill-combat.json</c>: fatalBlow, blowChance 20, power lv3 = 656.</summary>
    const int NpcMortalBlow = 4067;
    /// <summary>Backstab, <c>data/skill-combat.json</c>: backstab, blowChance 30, power lv1 = 1107, baseCritRate 20.</summary>
    const int Backstab = 30;
    const int Dagger = 10;
    /// <summary>Short Bow, <c>data/items.json</c>: the one weapon Lethal Shot's <c>using kind="BOW"</c> accepts.</summary>
    const int ShortBow = 13;
    /// <summary>Lethal Shot, <c>data/skill-combat.json</c>: physical, power lv1 = 5132, fullLethal 6, halfLethal 2.</summary>
    const int LethalShot = 343;
    /// <summary>Duelist Spirit (297 lv2), <c>data/skill-stat-effects.json</c>: <c>pvpPhysSkillsDmg</c> ×1.1.</summary>
    const int DuelistSpirit = 297;
    /// <summary>Summon Kat the Cat (1111), <c>data/summons.json</c>: materializes servitor 14111.</summary>
    const int SummonKatTheCat = 1111;
    /// <summary>D-grade crystal (1458), the summon cost.</summary>
    const int CrystalD = 1458;
    /// <summary>Banish Undead (405): <c>RunAway</c> + <c>Lethal</c> fullLethal 25, no damage row in skill-combat.json.</summary>
    const int BanishUndead = 405;
    /// <summary>Soul Ore (1785), Banish Undead's <c>itemConsumeId</c>.</summary>
    const int SoulOre = 1785;
    /// <summary>Marsh Zombie, <c>data/npcs.json</c>: level 13, race UNDEAD, type Monster.</summary>
    const int MarshZombie = 20015;

    /// <summary>
    /// Draws the Mobius rolls in the order the blow path asks for them, so a test states which chance checks pass.
    /// Anything the world draws before the cast (enter, spawn, aggro) gets the permissive default and is cleared by
    /// <see cref="Reset"/>.
    /// </summary>
    sealed class ScriptedRolls : Random
    {
        public readonly Queue<int> Under100 = new();
        public readonly Queue<int> Under1000 = new();
        public readonly Queue<int> UnderMillion = new();
        public readonly Queue<int> Spread = new();
        public void Reset() { Under100.Clear(); Under1000.Clear(); UnderMillion.Clear(); Spread.Clear(); }

        public override int Next(int maxValue) => maxValue switch
        {
            <= 1 => 0,
            100 => Clamp(Under100, maxValue),
            1000 => Clamp(Under1000, maxValue),
            1_000_000 => Clamp(UnderMillion, maxValue),
            _ => 0
        };

        static int Clamp(Queue<int> q, int maxValue) => q.Count == 0 ? 0 : Math.Clamp(q.Dequeue(), 0, maxValue - 1);

        // Mobius getRandomDamageMultiplier: Rnd(−r, r+1). An exhausted queue gives the spread's midpoint, so a draw
        // that happens earlier (skill chance, spawn, aggro) cannot silently turn the blow into the −r case.
        public override int Next(int minValue, int maxValue) =>
            Spread.Count == 0
                ? minValue < 0 && maxValue > 0 ? 0 : minValue
                : Math.Clamp(Spread.Dequeue(), minValue, maxValue - 1);
    }

    static ScriptedRolls Rolls() => new();

    /// <summary>One map holding exactly the rows a test needs; the world bootstraps it like any live map.</summary>
    static SpawnCatalog Map(string id, params SpawnNpcDefinition[] npcs) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { [id] = new(id, true, npcs) });

    /// <summary>Ant Patrol materialised from its datapack row, standing at the spawn point.</summary>
    static SpawnNpcDefinition AntPatrolAt(int objectId, int x, int y, int z)
    {
        var template = NpcCatalog.LoadDefault().Get(AntPatrol);
        var row = SpawnCatalog.FromTemplate(objectId, template, x, y, z, heading: 0);
        // The datapack row is not aggressive at its home spot; this instance is, so it engages on its own timer.
        return row with { Aggressive = true, AggroRange = 1_000 };
    }

    /// <summary>A Marsh Zombie (undead Monster) materialised from the datapack row at the given spot.</summary>
    static SpawnNpcDefinition UndeadAt(int objectId, int x, int y, int z)
    {
        var template = NpcCatalog.LoadDefault().Get(MarshZombie);
        return SpawnCatalog.FromTemplate(objectId, template, x, y, z, heading: 0);
    }

    /// <summary>
    /// NPC blow on a player, cast by the monster's own AI on its own timer. Before the fix
    /// <see cref="ZoneWorld.RollNpcSkillDamage"/> ran every physical NPC skill through <c>PhysicalSkillDamage</c>
    /// (76·(pAtk + power)/pDef, no blow roll), so a monster's Mortal Blow could never miss its 20 % blow chance and
    /// used the wrong coefficient. Red: the missed-roll case dealt damage.
    /// </summary>
    [Fact]
    public async Task Npc_mortal_blow_on_a_player_rolls_calcBlowSuccess_and_calcBlowDamage()
    {
        var rolls = Rolls();
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            Map("blowmap", AntPatrolAt(9_000_100, 20_000, 20_000, -3400)),
            "blowmap",
            geo: GeoEngine.Empty,
            combatRandom: rolls
);
        Assert.True(kit.World.TryGetEntityById(9_000_100, out var mob));
        Assert.Equal(AntPatrol, mob.NpcId);
        Assert.Equal(NpcMortalBlow, mob.AiSkills?.Single().SkillId);
        Assert.Equal(3, mob.AiSkills!.Single().Level);

        var (session, victim) = await kit.EnterAsync();
        victim.X = mob.X - 30;
        victim.Y = mob.Y;
        victim.Z = mob.Z;
        victim.MaxHp = victim.CurHp = 5_000;
        session.X = victim.X;
        session.Y = victim.Y;
        session.Z = victim.Z;
        mob.Heading = 32_768;                               // facing west, towards the victim
        // The production entry into combat: SetAggroTarget enrols the NPC in the AI-busy set the attack stage
        // iterates, which assigning AggroTargetId by hand does not.
        kit.World.SetAggroTarget(mob, victim.ObjectId);
        mob.NextMobAttackMs = 0;
        mob.NpcSoulShotLeft = 0;
        mob.NpcSpiritShotLeft = 0;

        var catalog = SkillCombatCatalog.LoadDefault();
        Assert.True(catalog.TryGet(NpcMortalBlow, out var combat));
        Assert.Equal(SkillDamageKind.Blow, combat.Kind);
        Assert.Equal(BlowEffect.FatalBlow, combat.Blow);
        Assert.Equal(20, combat.BlowChance);
        Assert.Equal(656d, combat.PowerAt(3));

        // The AI cast has hitTime 1000 ms: the combat tick that is due resolves the pending hit. The skill-chance roll
        // (Rnd(100) < Rnd(100, 100)) passes on 0, then calcBlowSuccess sees 50 — above the 20 % · DEX · front rate,
        // so the blow must miss.
        rolls.Reset();
        rolls.Under100.Enqueue(0);          // skill-chance threshold
        rolls.Under100.Enqueue(0);          // Npc.isSkillChance
        rolls.Under100.Enqueue(50);         // calcBlowSuccess → miss
        await TickUntilAsync(kit, 1_000);
        Assert.Equal(5_000, victim.CurHp);

        // The pre-fix branch had no blow roll: it always dealt the physical skill formula's number.
        double pAtk = mob.PAtk;
        double pDef = kit.World.PlayerStats(victim).PDefPrecise;
        int physicalSkill = ZoneCombat.PhysicalSkillDamage(pAtk, pDef, 656d, soulshot: false, crit: false);
        Assert.True(physicalSkill > 0, "the physical skill formula is what the pre-fix NPC branch always applied");

        // Roll 0 lands. Mobius calcBlowDamage with no soulshot, no crit (baseCritRate 0), no shield, no Lethal
        // (full/half 0), attacker not playable so no PvP term, proximity front = 1, random multiplier 1.00:
        //   damage = 77 · (power 656 + P.Atk) / P.Def
        // Lethal contributes no HP here: Lethal.java writes CP/HP on the victim, never extra HP in the damage number.
        rolls.Reset();
        rolls.Under100.Enqueue(0);          // skill-chance threshold
        rolls.Under100.Enqueue(0);          // Npc.isSkillChance
        rolls.Under100.Enqueue(0);          // calcBlowSuccess lands
        rolls.Spread.Enqueue(0);            // getRandomDamageMultiplier → 1.00
        mob.NextMobAttackMs = 0;
        mob.CastingUntilMs = 0;
        int hpBefore = victim.CurHp;
        // Skill 4067 has a 6 s reuse written at the cast start, so the next skill-chance instant is the tick past it.
        await TickUntilAsync(kit, 7_000);

        int expected = (int)(77d * (656d + pAtk) / pDef);
        int dealt = hpBefore - victim.CurHp;
        Assert.True(expected == dealt,
            $"expected blow damage {expected} (77·(656+{pAtk})/{pDef}), got {dealt}");
        // 77·(power + P.Atk)/P.Def is calcBlowDamage; 76·(power + P.Atk)/P.Def is the physical skill formula.
        Assert.NotEqual(physicalSkill, dealt);
    }

    /// <summary>
    /// Player blow on a player in PvP, cast through the command a client sends. Before the fix <c>RollBlow</c> read
    /// <c>NpcPDef</c> / <c>NpcShieldRate</c> for the target, so a player victim threw "npc PDef missing npcId=0" instead
    /// of taking damage. The blow now runs calcBackstabDamage with
    /// <c>isPvP = attacker.isPlayable() &amp;&amp; target.isPlayer()</c>: the attacker's <c>PVP_PHYS_SKILL_DMG</c>
    /// multiplies the damage and the target's <c>PVP_PHYS_SKILL_DEF</c> the defence, and the Lethal effect of the same
    /// skill writes CP (half) or CP and HP (full) to 1.
    /// </summary>
    [Fact]
    public async Task Player_backstab_on_a_player_lands_in_pvp_and_applies_pvp_and_lethal()
    {
        var rolls = Rolls();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty, combatRandom: rolls);
        var rec = kit.Record();
        var (attackerSession, a) = await kit.EnterAsync(classId: HumanClasses.Fighter);
        var (victimSession, t) = await kit.EnterAsync(classId: HumanClasses.Fighter);
        // Mobius isAutoAttackable: a flagged player needs no Ctrl.
        t.PvpFlagged = true;
        t.MaxHp = t.CurHp = 5_000;
        t.MaxCp = t.CurCp = 1_000;
        // Backstab carries <conditions><using kind="DAGGER"/></conditions>; a level-1 kit has none.
        var bag = a.Inventory!;
        bag.Equip(bag.Add(Dagger));
        a.KnownSkills[Backstab] = 1;
        a.CurMp = a.MaxMp = 500;
        // Attacker west of the victim, both facing east: the attacker→victim vector matches the victim's heading, so
        // Mobius Creature.isBehind is true (proximity 1.2) and isInFrontOf false — Backstab's front refusal is skipped.
        a.X = -30; a.Y = 0; a.Z = 0; a.Heading = 0;
        t.X = 0; t.Y = 0; t.Z = 0; t.Heading = 0;
        attackerSession.X = -30; attackerSession.Y = 0; attackerSession.Z = 0;
        victimSession.X = 0; victimSession.Y = 0; victimSession.Z = 0;
        // The enter AOI was taken at the elf start; re-register both where the blow happens so they see each other.
        kit.World.MoveAoiNow(a.ObjectId, -30, 0);
        kit.World.MoveAoiNow(t.ObjectId, 0, 0);

        // Attacker-side PVP_PHYS_SKILL_DMG from Duelist Spirit 2 (+10 %) — the Mobius pvpBonus term.
        ZoneAbnormals.Apply(a.Abnormals, DuelistSpirit, 2, 1_200, 0L, 2);

        var catalog = SkillCombatCatalog.LoadDefault();
        Assert.True(catalog.TryGet(Backstab, out var combat));
        Assert.Equal(BlowEffect.Backstab, combat.Blow);
        Assert.Equal(30, combat.BlowChance);
        Assert.Equal(1107d, combat.PowerAt(1));
        Assert.Equal(20, combat.BaseCritRate);

        // Rolls in Mobius effect order: calcBlowSuccess, weapon random spread, calcCrit, Lethal.
        // 0 lands; 0 spread keeps the weapon multiplier at 1.00; 999 misses the 200 ‰ skill crit; 0 is a full Lethal.
        rolls.Reset();
        rolls.Under100.Enqueue(0);
        rolls.Spread.Enqueue(0);
        rolls.Under1000.Enqueue(999);
        rolls.UnderMillion.Enqueue(0);

        Assert.Null(await kit.World.TrySkillUseAsync(attackerSession, Backstab, t.ObjectId, CancellationToken.None));
        await TickUntilPlayerSkillHitAsync(kit, a, Backstab);

        // calcBackstabDamage: base = 77·(power 1107 + pAtk)/pDef · ss1.00; then
        // · CRITICAL_DAMAGE (the attacker's critDmg) · proximity 1.2 (behind) · PVP_PHYS_SKILL_DMG 1.1,
        // with the defence multiplied by the victim's PVP_PHYS_SKILL_DEF (1.00 with no such buff).
        double pAtk = kit.World.PlayerStats(a).PAtkPrecise;
        double pDef = kit.World.PlayerStats(t).PDefPrecise;
        double expected = 77d * (1107d + pAtk) / pDef * kit.World.PlayerStats(a).CritDmg * 1.2 * 1.1;
        int expectedDamage = (int)expected;
        // The PvP term is real, not a 1× placeholder: without Duelist Spirit's PVP_PHYS_SKILL_DMG the blow is 1/1.1.
        int withoutPvpBonus = (int)(77d * (1107d + pAtk) / pDef * kit.World.PlayerStats(a).CritDmg * 1.2);
        Assert.NotEqual(withoutPvpBonus, expectedDamage);

        Assert.True(t.CurCp == 1 && t.CurHp == 1,
            $"Lethal full must write CP and HP to 1, got cp={t.CurCp} hp={t.CurHp} (blow damage {expectedDamage}, " +
            $"maxCp={t.MaxCp})");
        Assert.Equal(1_000, t.MaxCp);
        AssertRecorderDamage(rec, t.ObjectId, expectedDamage);
        Assert.True(expectedDamage > 0);
    }

    /// <summary>
    /// Lethal Shot (343) is PhysicalAttack + Lethal, no blow. Before the fix the Lethal result was folded into the
    /// damage number while the barrier skipped the Lethal payload, so a player victim lost HP as damage instead of
    /// taking the Mobius write (CP and HP to 1 on a full lethal). Cast through the client command.
    /// </summary>
    [Fact]
    public async Task Lethal_shot_on_a_player_writes_cp_and_hp_instead_of_adding_hp_damage()
    {
        var rolls = Rolls();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty, combatRandom: rolls);
        var (attackerSession, a) = await kit.EnterAsync(classId: HumanClasses.Fighter);
        var (victimSession, t) = await kit.EnterAsync(classId: HumanClasses.Fighter);
        t.PvpFlagged = true;
        // The physical hit of Lethal Shot (power 5132) must not kill the victim before the Lethal write lands, so the
        // bar is far above one hit: hp 100k survives the damage and only the Lethal outcome moves it.
        t.MaxHp = t.CurHp = 100_000;
        t.MaxCp = t.CurCp = 50_000;
        a.KnownSkills[LethalShot] = 1;
        a.CurMp = a.MaxMp = 5_000;
        // Lethal Shot carries <castCondition op="using" kinds=["BOW"]>: without a bow the cast is refused.
        var bag = a.Inventory!;
        bag.Equip(bag.Add(ShortBow));
        a.X = -30; a.Y = 0; a.Z = 0; a.Heading = 0;
        t.X = 0; t.Y = 0; t.Z = 0; t.Heading = 0;
        attackerSession.X = -30; attackerSession.Y = 0; attackerSession.Z = 0;
        victimSession.X = 0; victimSession.Y = 0; victimSession.Z = 0;
        kit.World.MoveAoiNow(a.ObjectId, -30, 0);
        kit.World.MoveAoiNow(t.ObjectId, 0, 0);

        var catalog = SkillCombatCatalog.LoadDefault();
        Assert.True(catalog.TryGet(LethalShot, out var combat));
        Assert.Null(combat.Blow);
        Assert.Equal((6, 2), (combat.FullLethal, combat.HalfLethal));

        // The physical-skill evasion and crit rolls are 0 on this pair; the Lethal roll lands at 0 ‰ (full).
        rolls.Reset();
        rolls.Under1000.Enqueue(999);   // calcCrit: 999 ‰, above the 100 ‰ base crit rate → no crit
        rolls.Under100.Enqueue(100);    // calcPhysicalSkillEvasion → no dodge
        rolls.UnderMillion.Enqueue(0);  // Lethal: 0.0 % < fullLethal 6 % → full

        Assert.Null(await kit.World.TrySkillUseAsync(attackerSession, LethalShot, t.ObjectId, CancellationToken.None));
        await TickUntilPlayerSkillHitAsync(kit, a, LethalShot);

        Assert.True(t.CurCp == 1 && t.CurHp == 1,
            $"a full Lethal must write CP and HP to 1 (Lethal.java:76-82), got cp={t.CurCp}/{t.MaxCp} hp={t.CurHp}/{t.MaxHp}");
        Assert.True(t.CurHp < t.MaxHp && t.CurHp > 0);
    }

    /// <summary>
    /// Half-Kill on a player is a CP-only write (<c>Lethal.java:95-100</c>): CP to 1, HP untouched. The skill's own
    /// damage may still move HP; that is the damage row, not the Lethal outcome, so HP must not be reset to 1.
    /// </summary>
    [Fact]
    public async Task Half_lethal_on_a_player_drains_cp_and_leaves_hp()
    {
        var rolls = Rolls();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty, combatRandom: rolls);
        var (attackerSession, a) = await kit.EnterAsync(classId: HumanClasses.Fighter);
        var (victimSession, t) = await kit.EnterAsync(classId: HumanClasses.Fighter);
        t.PvpFlagged = true;
        t.MaxHp = t.CurHp = 100_000;
        // CP deliberately empty: the skill's damage row must be able to reach HP, otherwise the CP barrier absorbs
        // the hit and the test cannot tell a Lethal HP write from ordinary damage.
        t.MaxCp = 50_000;
        t.CurCp = 0;
        a.KnownSkills[LethalShot] = 1;
        a.CurMp = a.MaxMp = 5_000;
        var bag = a.Inventory!;
        bag.Equip(bag.Add(ShortBow));
        a.X = -30; a.Y = 0; a.Z = 0;
        t.X = 0; t.Y = 0; t.Z = 0;
        attackerSession.X = -30; attackerSession.Y = 0; attackerSession.Z = 0;
        victimSession.X = 0; victimSession.Y = 0; victimSession.Z = 0;
        kit.World.MoveAoiNow(a.ObjectId, -30, 0);
        kit.World.MoveAoiNow(t.ObjectId, 0, 0);

        // 7.0 % is past fullLethal 6 and below 6 + halfLethal 2 → half.
        rolls.Reset();
        rolls.Under1000.Enqueue(999);   // calcCrit: no crit
        rolls.Under100.Enqueue(100);    // calcPhysicalSkillEvasion: no dodge
        rolls.UnderMillion.Enqueue(70_000);

        Assert.Null(await kit.World.TrySkillUseAsync(attackerSession, LethalShot, t.ObjectId, CancellationToken.None));
        await TickUntilPlayerSkillHitAsync(kit, a, LethalShot);

        Assert.Equal(1, t.CurCp);
        // HP only moved by the damage row, which is far below the bar: no Lethal HP write happened.
        Assert.True(t.CurHp > 1, $"half lethal must leave HP alone, got hp={t.CurHp}/{t.MaxHp}");
        Assert.True(t.CurHp < t.MaxHp, "the skill's damage row must still have landed");
    }

    /// <summary>
    /// A damage skill's <c>&lt;for&gt;</c> block runs on the same hit that dealt its damage, so Lethal Shot's payload
    /// pass follows the damage — but the skill's Lethal row is <em>one</em> effect, not two, and it must roll once.
    /// The damage path rolls it (<see cref="ZoneWorld.RollSkillDamage"/>) and the barrier applies that outcome; the
    /// payload pass that follows skips the same row because <c>skill-combat.json</c> owns the skill's damage.
    /// <para>
    /// The scripted rolls make a second roll visible: the skill draws <c>Next(1_000_000)</c> once for its own Lethal
    /// (0 ‰ → full). If the payload pass rolled it again the queue would be empty, the fallback draw would be 0 as
    /// well, and the victim would be on 1 HP — so the test makes the first roll <em>miss</em> (half-lethal band only)
    /// and leaves a full-lethal value queued for any second draw: a victim left with HP above 1 is the proof that the
    /// payload pass did not roll again.
    /// </para>
    /// </summary>
    [Fact]
    public async Task A_damage_skills_lethal_payload_does_not_roll_the_row_a_second_time()
    {
        var rolls = Rolls();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty, combatRandom: rolls);
        var (attackerSession, a) = await kit.EnterAsync(classId: HumanClasses.Fighter);
        var (victimSession, t) = await kit.EnterAsync(classId: HumanClasses.Fighter);
        t.PvpFlagged = true;
        t.MaxHp = t.CurHp = 100_000;
        t.MaxCp = t.CurCp = 50_000;
        a.KnownSkills[LethalShot] = 1;
        a.CurMp = a.MaxMp = 5_000;
        var bag = a.Inventory!;
        bag.Equip(bag.Add(ShortBow));
        a.X = -30; a.Y = 0; a.Z = 0;
        t.X = 0; t.Y = 0; t.Z = 0;
        attackerSession.X = -30; attackerSession.Y = 0; attackerSession.Z = 0;
        victimSession.X = 0; victimSession.Y = 0; victimSession.Z = 0;
        kit.World.MoveAoiNow(a.ObjectId, -30, 0);
        kit.World.MoveAoiNow(t.ObjectId, 0, 0);

        // Lethal Shot is fullLethal 6 / halfLethal 2: 7.0 % is the half band. A second roll of the same row would
        // take the next queued value (0 ‰ → full) and put HP on 1.
        rolls.Reset();
        rolls.Under1000.Enqueue(999);   // calcCrit: no crit
        rolls.Under100.Enqueue(100);    // calcPhysicalSkillEvasion: no dodge
        rolls.UnderMillion.Enqueue(70_000); // the skill's own Lethal: half, CP only
        rolls.UnderMillion.Enqueue(0);      // a second roll of the same row would be a full lethal

        Assert.Null(await kit.World.TrySkillUseAsync(attackerSession, LethalShot, t.ObjectId, CancellationToken.None));
        await TickUntilPlayerSkillHitAsync(kit, a, LethalShot);

        Assert.Equal(1, t.CurCp);
        Assert.True(t.CurHp > 1,
            $"the Lethal row of a damage skill rolled once (half), not twice: a second roll would be full and leave " +
            $"HP at 1, got hp={t.CurHp}/{t.MaxHp}");
        // The full-lethal value is still queued: nothing drew it, i.e. the payload pass did not roll the same row again.
        Assert.Single(rolls.UnderMillion);
    }

    /// <summary>
    /// A skill whose only Lethal is an instant payload — Banish Undead (405), no <c>skill-combat.json</c> damage row —
    /// goes down the hostile-utility handler and reaches the same rule through <see cref="ZoneWorld.ApplyLethalEffect"/>.
    /// This is the other half of the rule the payload pass applies: a Lethal row the damage catalog does
    /// <em>not</em> own is still rolled and written here, so removing the caller-level flag must not lose it. Cast
    /// through the client command on a real undead Monster row.
    /// </summary>
    [Fact]
    public async Task Lethal_only_payload_of_a_non_damage_skill_still_writes_the_victim()
    {
        var rolls = Rolls();
        var undead = UndeadAt(9_000_200, NetTestKit.ElfX + 40, NetTestKit.ElfY, NetTestKit.ElfZ);
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map("lethalmap", undead), "lethalmap", geo: GeoEngine.Empty, combatRandom: rolls);
        var (session, caster) = await kit.EnterAsync(classId: HumanClasses.Fighter, level: 70);
        Assert.True(kit.World.TryGetEntityById(9_000_200, out var mob));
        Assert.Equal(MarshZombie, mob.NpcId);
        Assert.Equal("UNDEAD", mob.CreatureRace);
        mob.MaxHp = mob.CurHp = 5_000;
        caster.KnownSkills[BanishUndead] = 1;
        caster.CurMp = caster.MaxMp = 5_000;
        caster.Inventory!.Add(SoulOre, 20);
        caster.X = mob.X - 30; caster.Y = mob.Y; caster.Z = mob.Z;

        var catalog = SkillCombatCatalog.LoadDefault();
        Assert.False(catalog.TryGet(BanishUndead, out _), "405 has no damage row: its Lethal is a pure payload");

        rolls.Reset();
        rolls.UnderMillion.Enqueue(0);   // Lethal: 0.00 % < fullLethal 25 % → full
        Assert.Null(await kit.World.TrySkillUseAsync(session, BanishUndead, mob.ObjectId, CancellationToken.None));
        await TickUntilPlayerSkillHitAsync(kit, caster, BanishUndead);

        Assert.Equal(1, mob.CurHp);
        Assert.False(mob.Dead, "a full lethal leaves the monster on 1 HP, it does not kill it");
        Assert.Equal(0, mob.CurCp);
    }

    /// <summary>
    /// A summon is a <see cref="ZoneEntityKind.Npc"/> carrying <see cref="ZoneEntity.Summon"/>; <c>Lethal.java:84-88</c>
    /// gives it the monster write (HP to 1 on a full strike) and no CP, because it has no CP bar. The summon comes from
    /// the real summon skill and the blow is cast through the client command.
    /// </summary>
    [Fact]
    public async Task Full_lethal_on_a_summon_writes_hp_and_no_cp()
    {
        var rolls = Rolls();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty, combatRandom: rolls);
        var (ownerSession, owner) = await kit.EnterAsync(classId: 25, race: 0, level: 40);
        owner.KnownSkills[SummonKatTheCat] = 1;
        owner.Inventory!.Add(CrystalD, 10);
        owner.CurMp = owner.MaxMp = 5_000;

        Assert.Null(await kit.World.TrySkillUseAsync(ownerSession, SummonKatTheCat, targetObjectId: 0,
            CancellationToken.None));
        await TickUntilAsync(kit, 16_000);          // hitTime 15000: the real pending-hits stage materializes it
        Assert.NotEqual(0, owner.SummonObjectId);
        Assert.True(kit.World.TryGetEntityById(owner.SummonObjectId, out var summon));
        Assert.Equal(ZoneEntityKind.Npc, summon!.Kind);
        Assert.NotNull(summon.Summon);
        Assert.True(summon.MaxHp > 1, $"the servitor must have a bar to write, got maxHp={summon.MaxHp}");
        // The skill's own damage row (Lethal Shot power 5132) must not kill the servitor before the Lethal write
        // lands, exactly as on the player case: give it a bar far above one hit and only the outcome moves it.
        summon.MaxHp = summon.CurHp = 100_000;

        var (attackerSession, a) = await kit.EnterAsync(classId: HumanClasses.Fighter, x: -600, y: 0);
        a.KnownSkills[LethalShot] = 1;
        a.CurMp = a.MaxMp = 5_000;
        var bag = a.Inventory!;
        bag.Equip(bag.Add(ShortBow));
        attackerSession.X = summon.X - 30;
        attackerSession.Y = summon.Y;
        attackerSession.Z = summon.Z;
        a.X = summon.X - 30; a.Y = summon.Y; a.Z = summon.Z;
        kit.World.MoveAoiNow(a.ObjectId, summon.X - 30, summon.Y);

        rolls.Reset();
        rolls.Under1000.Enqueue(999);   // no crit
        rolls.Under100.Enqueue(100);    // no dodge
        rolls.UnderMillion.Enqueue(0);  // full lethal

        // Mobius isAutoAttackable answers false for a summon whose owner is not flagged, so an offensive cast on it
        // needs the Ctrl press — the same gate the client applies when it sends RequestMagicSkillUse.
        var refusal = await kit.World.TrySkillUseAsync(attackerSession, LethalShot, summon.ObjectId,
            CancellationToken.None, ctrlPressed: true);
        Assert.True(refusal == null, $"the cast on a summon must be accepted, got '{refusal}'");
        await TickUntilPlayerSkillHitAsync(kit, a, LethalShot);

        Assert.Equal(1, summon.CurHp);
        Assert.Equal(0, summon.CurCp);
        Assert.False(summon.Dead, "a full lethal on a summon leaves it on 1 HP, it does not kill it");
    }

    /// <summary>Runs combat ticks with the clock moved past <paramref name="milliseconds"/>, i.e. the real hit timer.</summary>
    static async Task TickUntilAsync(NetTestKit kit, int milliseconds)
    {
        kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + milliseconds);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
    }

    /// <summary>
    /// Scaled hit moment for a player cast (<see cref="ZoneCombat.AcisPlayerSkillCastTimes"/>), same path as live
    /// <c>CastTimesOf</c> for attack/debuff skills.
    /// </summary>
    static int ScaledPlayerSkillHitMs(NetTestKit kit, ZoneEntity player, int skillId, int level = 1)
    {
        SkillDefinition template = kit.Game.Skills.Require(skillId);
        if (template.MagicType == 2)
            return template.HitTimeMsAt(level);
        var ps = kit.World.PlayerStats(player);
        bool magic = template.MagicType == 1;
        return ZoneCombat.AcisPlayerSkillCastTimes(
            template.HitTimeMsAt(level),
            template.CoolTimeMsAt(level),
            magic,
            ps.MAtkSpd,
            ps.PAtkSpd,
            spiritshotChargedAtCastStart: false,
            template.StaticHitTime,
            effectWhileCasting: false).HitMs;
    }

    /// <summary>Waits one simulation step past the player's scaled skill hit time so the pending hit resolves.</summary>
    static Task TickUntilPlayerSkillHitAsync(NetTestKit kit, ZoneEntity caster, int skillId, int level = 1)
    {
        int hitMs = ScaledPlayerSkillHitMs(kit, caster, skillId, level);
        return TickUntilAsync(kit, hitMs + ZoneSimulationSettings.StepMilliseconds);
    }

    /// <summary>Every hit row the server published for a target, in order.</summary>
    static SkillHitRow[] RecorderHits(NetBridgeRecorder rec, int targetObjectId) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillLaunched))
            .SelectMany(args => (SkillHitRow[])args[5]!)
            .Where(row => row.TargetObjectId == targetObjectId)
            .ToArray();

    /// <summary>The number the server put on the wire for the victim row (the client plays it on the skill clip).</summary>
    static void AssertRecorderDamage(NetBridgeRecorder rec, int targetObjectId, int expectedDamage)
    {
        var hits = RecorderHits(rec, targetObjectId);
        Assert.NotEmpty(hits);
        Assert.Equal(expectedDamage, hits[^1].Damage);
    }

    /// <summary>
    /// Fail-loud: a <c>kind=blow</c> row without the numbers the Mobius handler reads must refuse the load naming the
    /// skill, not compute 1 damage / always miss. Before the fix these rows were accepted and the blow path fell back
    /// to the physical skill formula.
    /// </summary>
    [Theory]
    [InlineData(false, true, true, "no blowEffect")]
    [InlineData(true, false, true, "blowChance=0")]
    [InlineData(true, true, false, "power=0")]
    public void Blow_row_missing_mobius_numbers_fails_the_load_naming_the_skill(bool blowEffect, bool blowChance,
        bool power, string reason)
    {
        string row = BlowRow(blowEffect, blowChance, power);
        var json = $"{{\"skills\": [{row}]}}";

        var error = Assert.Throws<RequiredDataException>(() => SkillCombatCatalog.Parse(json));

        Assert.Equal(RequiredDataKind.Skill, error.Kind);
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
        Assert.Contains(SkillCombatCatalog.FileName, error.Message, StringComparison.Ordinal);
        Assert.Equal("9001", error.Key);
    }

    /// <summary>One <c>kind=blow</c> catalog row with the Mobius blow fields optionally left out.</summary>
    static string BlowRow(bool blowEffect, bool blowChance, bool power) =>
        "{" +
        "\"skillId\": 9001, \"name\": \"Blow Probe\", \"levels\": 1, \"kind\": \"blow\", \"magic\": false, " +
        (power ? "\"power\": [100], " : "\"power\": [0], ") +
        "\"mpConsume\": [10], \"mpInitialConsume\": [0], " +
        "\"reuseDelayMs\": 0, \"castRange\": 40, \"baseCritRate\": 0" +
        (blowEffect ? ", \"blowEffect\": \"fatalBlow\"" : "") +
        (blowChance ? ", \"blowChance\": 20" : "") +
        "}";

    /// <summary>The shipped catalog is clean: every blow row carries the Mobius numbers (guard against a data edit).</summary>
    [Fact]
    public void Shipped_blow_rows_all_carry_mobius_numbers()
    {
        var catalog = SkillCombatCatalog.LoadDefault();
        foreach (int id in new[] { 16, 30, 4067 })
        {
            Assert.True(catalog.TryGet(id, out var row));
            Assert.Equal(SkillDamageKind.Blow, row.Kind);
            Assert.NotNull(row.Blow);
            Assert.True(row.BlowChance > 0);
            for (int level = 1; level <= row.Levels; level++)
                Assert.True(row.PowerAt(level) > 0, $"skill {id} level {level}");
        }
    }
}
