using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.RequiredData;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1254 blow parity on real data. Mobius runs one blow path for every attacker/target pair
/// (<c>Formulas.calcBlowSuccess</c> <c>Formulas.java:1707-1719</c>, <c>calcBlowDamage</c> <c>:497-566</c>,
/// <c>calcBackstabDamage</c> <c>:568-638</c>; the effect handlers <c>FatalBlow</c> / <c>Backstab</c> in
/// <c>dist/game/data/scripts/handlers/effecthandlers/</c> only pick the formula). Fineage funnels both the player
/// cast path and the NPC AI cast path into <see cref="ZoneWorld.RollBlow"/>, so these tests call the paths the two
/// casters really use and compare the number against the Java expression written out in the assertions.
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
    /// <summary>Duelist Spirit (297 lv2), <c>data/skill-stat-effects.json</c>: <c>pvpPhysSkillsDmg</c> ×1.1.</summary>
    const int DuelistSpirit = 297;
    /// <summary>Heading for 180°: <c>Util.calculateHeadingFrom</c> uses 182.044444444 units per degree.</summary>
    const int HeadingWest = 32_768;

    /// <summary>
    /// Draws the Mobius rolls in the order the blow path asks for them, so a test states which chance checks pass.
    /// Anything the world draws before the cast (enter, spawn) gets the permissive default and is cleared by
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

        // Mobius getRandomDamageMultiplier: Rnd(−r, r+1).
        public override int Next(int minValue, int maxValue) =>
            Spread.Count == 0 ? minValue : Math.Clamp(Spread.Dequeue(), minValue, maxValue - 1);
    }

    static ScriptedRolls Rolls() => new();

    /// <summary>
    /// NPC blow on a player. Before the fix <see cref="ZoneWorld.RollNpcSkillDamage"/> ran every physical NPC skill
    /// through <c>PhysicalSkillDamage</c> (76·(pAtk + power)/pDef, no blow roll), so a monster's Mortal Blow could
    /// never miss its 20 % blow chance and used the wrong coefficient. Red: the missed-roll case dealt damage.
    /// </summary>
    [Fact]
    public async Task Npc_mortal_blow_on_a_player_rolls_calcBlowSuccess_and_calcBlowDamage()
    {
        var rolls = Rolls();
        var bench = new WorldBench(combatRandom: rolls);
        BenchPlayer actor = await bench.EnterAsync("npcblow", "Victim", classId: HumanClasses.Fighter, level: 1);
        var player = actor.Player;
        player.Heading = 0;                                 // facing east, the mob stands east of the player
        var mob = bench.World.SpawnMonsterForTests(AntPatrol, player.X + 30, player.Y, player.Z);
        mob.Heading = 0;
        // Soulshot recharge is its own Mobius roll (rechargeShots); keep it out so the assertion states the blow only.
        mob.NpcSoulShotLeft = 0;
        mob.NpcSpiritShotLeft = 0;

        var catalog = SkillCombatCatalog.LoadDefault();
        Assert.True(catalog.TryGet(NpcMortalBlow, out var combat));
        Assert.Equal(SkillDamageKind.Blow, combat.Kind);
        Assert.Equal(BlowEffect.FatalBlow, combat.Blow);
        Assert.Equal(20, combat.BlowChance);
        Assert.Equal(656d, combat.PowerAt(3));
        Assert.Equal(NpcMortalBlow, mob.AiSkills?.Single().SkillId);

        // calcBlowSuccess: rate = blowChance 20 · DEX(30) bonus · front 1. Roll 50 is above it → the blow fails.
        rolls.Reset();
        rolls.Under100.Enqueue(50);
        var failed = bench.World.RollNpcSkillDamage(mob, player, combat, 3);
        Assert.Equal(0, failed.Damage);
        Assert.True((failed.Flags & ZoneCombat.HitFlagMiss) != 0,
            $"a failed blow is a miss row, flags were 0x{failed.Flags:X2}");

        // The pre-fix branch had no blow roll: it always dealt the physical skill formula's number.
        double pAtk = mob.PAtk;
        double pDef = bench.World.PlayerStats(player).PDefPrecise;
        int physicalSkill = ZoneCombat.PhysicalSkillDamage(pAtk, pDef, 656d, soulshot: false, crit: false);
        Assert.True(physicalSkill > 0, "the physical skill formula is what the pre-fix NPC branch always applied");

        // Roll 0 lands. Mobius calcBlowDamage with no soulshot, no crit (baseCritRate 0), no shield, no Lethal
        // (full/half 0), attacker not playable so no PvP term, proximity front = 1, random multiplier 1.00:
        //   damage = 77 · (power 656 + P.Atk) / P.Def
        rolls.Reset();
        rolls.Under100.Enqueue(0);       // calcBlowSuccess
        rolls.Spread.Enqueue(0);         // getRandomDamageMultiplier → 1.00
        var hit = bench.World.RollNpcSkillDamage(mob, player, combat, 3);

        int expected = (int)(77d * (656d + pAtk) / pDef);
        Assert.True(expected == hit.Damage,
            $"expected blow damage {expected} (77·(656+{pAtk})/{pDef}), got {hit.Damage}, flags 0x{hit.Flags:X2}");
        Assert.True((hit.Flags & ZoneCombat.HitFlagMiss) == 0);
        // 77·(power + P.Atk)/P.Def is calcBlowDamage; 76·(power + P.Atk)/P.Def is the physical skill formula.
        Assert.NotEqual(physicalSkill, hit.Damage);
    }

    /// <summary>
    /// Player blow on a player in PvP. Before the fix <c>RollBlow</c> read <c>NpcPDef</c> / <c>NpcShieldRate</c> for
    /// the target, so a player victim threw "npc PDef missing npcId=0" instead of taking damage. The blow now runs
    /// calcBackstabDamage with <c>isPvP = attacker.isPlayable() &amp;&amp; target.isPlayer()</c>: the attacker's
    /// <c>PVP_PHYS_SKILL_DMG</c> multiplies the damage and the target's <c>PVP_PHYS_SKILL_DEF</c> the defence, and the
    /// Lethal effect of the same skill writes CP (half) or CP and HP (full) to 1.
    /// </summary>
    [Fact]
    public async Task Player_backstab_on_a_player_lands_in_pvp_and_applies_pvp_and_lethal()
    {
        var rolls = Rolls();
        var bench = new WorldBench(geo: GeoEngine.Empty, combatRandom: rolls);
        BenchPlayer attacker = await bench.EnterAsync("pvpblow", "Rogue", classId: HumanClasses.Fighter, level: 1);
        BenchPlayer victim = await bench.EnterAsync("pvpvictim", "Target", classId: HumanClasses.Fighter, level: 1);
        var a = attacker.Player;
        var t = victim.Player;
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
        attacker.Session.X = -30; attacker.Session.Y = 0;
        victim.Session.X = 0; victim.Session.Y = 0;
        // The enter AOI was taken at the elf start; re-register both where the blow happens so they see each other.
        bench.World.EnterAoiForTests(a.ObjectId, -30, 0);
        bench.World.EnterAoiForTests(t.ObjectId, 0, 0);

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

        Assert.Null(await bench.World.TrySkillUseAsync(attacker.Session, Backstab, t.ObjectId, CancellationToken.None));
        Assert.NotNull(a.PendingHit);
        bench.World.ResolvePendingHitForTest(a);

        // calcBackstabDamage: base = 77·(power 1107 + pAtk)/pDef · ss1.00; then
        // · CRITICAL_DAMAGE (the attacker's critDmg) · proximity 1.2 (behind) · PVP_PHYS_SKILL_DMG 1.1,
        // with the defence multiplied by the victim's PVP_PHYS_SKILL_DEF (1.00 with no such buff).
        double pAtk = bench.World.PlayerStats(a).PAtkPrecise;
        double pDef = bench.World.PlayerStats(t).PDefPrecise;
        double expected = 77d * (1107d + pAtk) / pDef * bench.World.PlayerStats(a).CritDmg * 1.2 * 1.1;
        int expectedDamage = (int)expected;
        // The PvP term is real, not a 1× placeholder: without Duelist Spirit's PVP_PHYS_SKILL_DMG the same blow is 1/1.1.
        int withoutPvpBonus = (int)(77d * (1107d + pAtk) / pDef * bench.World.PlayerStats(a).CritDmg * 1.2);
        Assert.NotEqual(withoutPvpBonus, expectedDamage);

        Assert.True(t.CurCp == 1 && t.CurHp == 1,
            $"Lethal full must write CP and HP to 1, got cp={t.CurCp} hp={t.CurHp} (blow damage {expectedDamage}, " +
            $"maxCp={t.MaxCp})");
        Assert.Equal(1_000, t.MaxCp);
        AssertRecorderDamage(bench, t.ObjectId, expectedDamage);
        Assert.True(expectedDamage > 0);
    }

    /// <summary>The number the server put on the wire for the victim row (the client plays it on the skill clip).</summary>
    static void AssertRecorderDamage(WorldBench bench, int targetObjectId, int expectedDamage)
    {
        var hits = bench.Rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillLaunched))
            .SelectMany(args => (SkillHitRow[])args[5]!)
            .Where(row => row.TargetObjectId == targetObjectId)
            .ToArray();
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
        "\"mpConsume\": [10], \"mpInitialConsume\": [0], \"hitTimeMs\": 1000, \"coolTimeMs\": 0, " +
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
