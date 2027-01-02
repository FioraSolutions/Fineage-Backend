using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1254 round 4: every NPC pawn is materialized from its template through one builder, so
/// <see cref="ZoneEntity.NpcLethalable"/> — Mobius <c>Creature.isLethalable</c> — is always answered, and doors are the
/// one family that says <c>false</c> (Mobius <c>Door.java:82</c> <c>setLethalable(false)</c>).
/// <para>
/// Both cases below are Lethal rolls against a pawn the world raised itself, not against a fixture: a quest
/// <c>spawn_npc</c> monster and a live clan hall gate. Before the unification the quest spawn carried no lethalable
/// value at all (the tick died on <c>NpcLethalable</c>), and the gate would have answered <c>true</c>.
/// </para>
/// </summary>
public sealed class NpcPawnLethalableTests
{
    /// <summary>aCis lethal still rolls <c>Rnd(1000)</c>; pin the combat stream so a lethalable pawn always lands full.</summary>
    sealed class LethalRollRandom : Random
    {
        public override int Next(int maxValue) => 0;
    }

    const int HallId = 28;
    const int HallDoorId = 17220001;

    static DoorTable HallDoorTable() => new([
        new DoorInstance
        {
            Id = HallDoorId,
            Name = "test_gate",
            X = -84495,
            Y = 155208,
            Z = -3150,
            Nodes = [(-84494, 155208), (-84494, 155246), (-84497, 155246), (-84496, 155208)],
            MinZ = -3192,
            MaxZ = -2742,
            MinX = -84497,
            MaxX = -84494,
            MinY = 155208,
            MaxY = 155246,
            ClanHallId = HallId,
            CloseTimeSec = 0
        }
    ]);

    [Fact]
    public async Task Lethal_rolls_on_a_quest_spawn_materialized_from_its_template()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, combatRandom: new LethalRollRandom());
        var (_, elf) = await kit.EnterAsync(classId: 25);
        elf.X = 10_000;
        elf.Y = 20_000;
        elf.Z = -3000;

        // Q409 addSpawn: Lizardman Warrior 27032 is a plain Monster, lethalable in data/npcs.json.
        kit.World.SpawnQuestNpcNear(elf, anchorNpcId: 30424, elf.X, elf.Y, elf.Z, [27032]);
        var lizard = kit.World.FindNpcByTemplate(27032);
        Assert.NotNull(lizard);
        Assert.True(lizard!.NpcLethalable);

        // Mobius Lethal.onStart rolls only a lethalable target. FullLethal 100 makes the roll certain, so the only way
        // to come back with None is the lethalability gate — which is what this test pins.
        var outcome = kit.World.RollLethalFor(elf, lizard, fullLethal: 100, halfLethal: 0, magicLevel: 40,
            hpAfterDamage: lizard.CurHp);
        Assert.Equal(ZoneCombat.LethalOutcome.Full, outcome);

        kit.World.ApplyLethalOutcome(lizard, outcome);
        Assert.Equal(1, lizard.CurHp);
    }

    [Fact]
    public async Task Lethal_never_rolls_on_a_door_and_the_gate_is_not_lethalable()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, mapId: "gludin");
        bench.World.LoadCastleDoorsFromTable(HallDoorTable());
        var door = bench.World.FindCastleDoorEntity(HallDoorId);
        Assert.NotNull(door);

        // Mobius Door.java:82 clears lethalability in the constructor, so the gate answers false here whatever the
        // caller rolls.
        Assert.False(door!.NpcLethalable);

        var attacker = await bench.EnterAsync("doorgate", "DoorGate");
        Assert.Equal(ZoneCombat.LethalOutcome.None,
            bench.World.RollLethalFor(attacker.Player, door, fullLethal: 100, halfLethal: 0, magicLevel: 40,
                hpAfterDamage: door.CurHp));

        // A Lethal write on the gate is a no-op: only siege damage moves its HP.
        int hpBefore = door.CurHp;
        bench.World.ApplyLethalOutcome(door, ZoneCombat.LethalOutcome.Full);
        Assert.Equal(hpBefore, door.CurHp);
    }

    /// <summary>
    /// Mobius <c>NonLethalableNpcs.java:47</c> is an AI-script opt-out, and it reaches the template as
    /// <c>lethalable: false</c>. The builder reads that row rather than Creature's default, on a quest-spawned id too.
    /// </summary>
    [Fact]
    public async Task A_template_opt_out_survives_the_materialization_path()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, elf) = await kit.EnterAsync(classId: 25);
        elf.X = 10_000;
        elf.Y = 20_000;
        elf.Z = -3000;

        var templates = Fineage.Zone.Npcs.NpcCatalog.LoadDefault();
        var optedOut = templates.ById.Values.FirstOrDefault(t => !t.Lethalable && t.Type is "Monster" or "Folk");
        Assert.NotNull(optedOut);

        kit.World.SpawnQuestNpcNear(elf, anchorNpcId: 30424, elf.X, elf.Y, elf.Z, [optedOut!.NpcId]);
        var pawn = kit.World.FindNpcByTemplate(optedOut.NpcId);
        Assert.NotNull(pawn);
        Assert.False(pawn!.NpcLethalable);
        Assert.Equal(ZoneCombat.LethalOutcome.None,
            kit.World.RollLethalFor(elf, pawn, fullLethal: 100, halfLethal: 0, magicLevel: 40,
                hpAfterDamage: pawn.CurHp));
    }
}
