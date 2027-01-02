using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.Inventory;
using Fineage.Zone.CursedWeapons;
using Fineage.Zone.Geo;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis Interlude C6 cursed weapons (#1734 PR5): global uniqueness, PK stages, death roll, restrictions.</summary>
public sealed class CursedWeaponsMechanicsTests
{
    const int Gremlin = 20001;

    sealed class FixedRoll(int value) : Random
    {
        public override int Next(int maxValue) => Math.Clamp(value, 0, Math.Max(0, maxValue - 1));
        public override int Next(int minValue, int maxValue) =>
            Math.Clamp(value, minValue, Math.Max(minValue, maxValue - 1));
    }

    sealed class SequenceRoll : Random
    {
        readonly int[] _values;
        int _i;

        public SequenceRoll(params int[] values) => _values = values;

        public override int Next(int maxValue)
        {
            int v = _values[Math.Min(_i++, _values.Length - 1)];
            return Math.Clamp(v, 0, Math.Max(0, maxValue - 1));
        }

        public override int Next(int minValue, int maxValue) => Next(maxValue);
    }

    static async Task<(WorldBench Bench, BenchPlayer Kit)> ArmedAsync(Random? dropRandom = null)
    {
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            geo: GeoEngine.Empty,
            dropRandom: dropRandom ?? new FixedRoll(0));
        var kit = await bench.EnterAsync(level: 76);
        Assert.Null(await kit.World.TryGiveItemAsync(kit.Session, OlympiadProtocol.Zariche, 1, default));
        kit.World.RunOnWorldThread(() => kit.World.ActivateCursedWeapon(kit.Player, OlympiadProtocol.Zariche));
        return (bench, kit);
    }

    [Fact]
    public void Skill_level_scales_with_stage_kills_and_caps_at_max()
    {
        var def = new CursedWeaponDefinition(8190, "Zariche", 3603, 301, 50, 1, 72, 72, 24, 10);
        var runtime = new CursedWeaponRuntime(def);
        Assert.Equal(1, runtime.SkillLevel(10));
        runtime.NbKills = 9;
        Assert.Equal(1, runtime.SkillLevel(10));
        runtime.NbKills = 10;
        Assert.Equal(2, runtime.SkillLevel(10));
        runtime.NbKills = 99;
        Assert.Equal(10, runtime.SkillLevel(10));
        runtime.NbKills = 200;
        Assert.Equal(10, runtime.SkillLevel(10));
    }

    [Fact]
    public void Definition_rolls_duration_between_min_and_max()
    {
        var def = new CursedWeaponDefinition(8190, "Zariche", 3603, 301, 50, 1, 60, 90, 24, 10);
        Assert.Equal(75, def.RollDurationMinutes(new FixedRoll(75)));
        Assert.Equal(60, def.RollDurationMinutes(new FixedRoll(60)));
        Assert.Equal(90, def.RollDurationMinutes(new FixedRoll(90)));
    }

    [Fact]
    public async Task Only_one_active_zariche_but_akamanah_can_still_drop()
    {
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            geo: GeoEngine.Empty,
            dropRandom: new FixedRoll(0));
        var kit = await bench.EnterAsync(level: 76);
        var mob = bench.World.SpawnMonsterAt(Gremlin, kit.Player.X + 40, kit.Player.Y, kit.Player.Z);
        mob.MaxHp = mob.CurHp = 1;
        bench.World.KillNpcOnDeathPath(mob, kit.Player);
        Assert.True(bench.World.CursedWeapons.Get(OlympiadProtocol.Zariche)!.Dropped);

        var mob2 = bench.World.SpawnMonsterAt(Gremlin, kit.Player.X + 50, kit.Player.Y, kit.Player.Z);
        mob2.MaxHp = mob2.CurHp = 1;
        bench.World.KillNpcOnDeathPath(mob2, kit.Player);
        Assert.True(bench.World.CursedWeapons.Get(OlympiadProtocol.Zariche)!.IsActive);
        Assert.True(bench.World.CursedWeapons.Get(OlympiadProtocol.Akamanah)!.Dropped);
    }

    [Fact]
    public async Task Unequip_is_blocked_while_wielding()
    {
        var (bench, kit) = await ArmedAsync();
        Assert.Equal(InventoryProtocol.Blocked,
            await kit.World.TryUnequipItemAsync(kit.Session, (int)PaperdollSlot.RHand, default));
        Assert.True(kit.Player.Inventory!.FindByItemId(OlympiadProtocol.Zariche)!.IsEquipped);
        _ = bench;
    }

    [Fact]
    public async Task Player_pk_advances_cursed_skill_and_refills_vitals()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty);
        var killer = await bench.EnterAsync(level: 76, classId: 0);
        var victim = await bench.EnterAsync(level: 76, classId: 1);
        Assert.Null(await killer.World.TryGiveItemAsync(killer.Session, OlympiadProtocol.Zariche, 1, default));
        killer.World.RunOnWorldThread(() => killer.World.ActivateCursedWeapon(killer.Player, OlympiadProtocol.Zariche));

        var runtime = killer.World.CursedWeapons.Get(OlympiadProtocol.Zariche)!;
        long beforeEnd = runtime.EndTimeUnixMs;
        killer.Player.CurHp = 1;
        killer.Player.CurMp = 1;
        killer.Player.CurCp = 1;

        for (int i = 0; i < 10; i++)
            killer.World.RunOnWorldThread(() => killer.World.UpdatePvPKarmaOnKill(killer.Player, victim.Player));

        Assert.Equal(2, killer.Player.CursedSkills[3603]);
        Assert.Equal(killer.Player.MaxHp, killer.Player.CurHp);
        Assert.Equal(killer.Player.MaxMp, killer.Player.CurMp);
        Assert.Equal(killer.Player.MaxCp, killer.Player.CurCp);
        Assert.True(runtime.EndTimeUnixMs < beforeEnd);
    }

    [Fact]
    public async Task Owner_death_disappear_roll_ends_blade()
    {
        var (bench, kit) = await ArmedAsync(new SequenceRoll(0));
        int victimNpc = bench.World.NpcObjectIds.First();
        bench.World.TryGetEntityById(victimNpc, out var npc);
        bench.World.KillPlayerByNpcOnStep(kit.Player, npc!);
        Assert.False(bench.World.CursedWeapons.Get(OlympiadProtocol.Zariche)!.IsActive);
        Assert.False(bench.World.WieldsCursedWeapon(kit.Player));
    }

    [Fact]
    public async Task Owner_death_drop_roll_spawns_ground_blade()
    {
        var (bench, kit) = await ArmedAsync(new SequenceRoll(99));
        kit.Player.CurHp = 1;
        int victimNpc = bench.World.NpcObjectIds.First();
        bench.World.TryGetEntityById(victimNpc, out var npc);
        bench.World.KillPlayerByNpcOnStep(kit.Player, npc!);
        var runtime = bench.World.CursedWeapons.Get(OlympiadProtocol.Zariche)!;
        Assert.False(runtime.Activated);
        Assert.True(runtime.Dropped);
        Assert.True(runtime.GroundObjectId > 0);
    }
}