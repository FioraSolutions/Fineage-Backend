using Fineage.Zone.Combat;
using Fineage.Zone.DayNight;
using Fineage.Zone.Fishing;
using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis Interlude C6 night mechanics (#1734 PR7): Zaken door, day/night spawns, night fishing.</summary>
public sealed class AcisNightMechanicsTests
{
    const int ZakenDoorId = DayNightMechanicsCatalog.ZakenMidnightDoorId;

    static DoorTable ZakenDoorTable() => new([
        new DoorInstance
        {
            Id = ZakenDoorId,
            Name = "Devil_006",
            X = 52423,
            Y = 219103,
            Z = -3209,
            Nodes = [(52423, 219032), (52423, 219032), (52423, 219174), (52423, 219174)],
            MinZ = -3312,
            MaxZ = -3067,
            MinX = 52423,
            MaxX = 52423,
            MinY = 219032,
            MaxY = 219174,
            CloseTimeSec = 3600
        }
    ]);

    [Fact]
    public void Zaken_door_opens_at_ig_midnight_and_closes_after_five_real_minutes()
    {
        var refTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        long refMs = refTime.ToUnixTimeMilliseconds();
        var gameTime = new ZoneGameTime(refMs);
        long hour23Ms = refMs + ZoneGameTime.MillisPerIgDay * 23 / 24;
        long midnightMs = refMs + ZoneGameTime.MillisPerIgDay;

        var clock = new SteppedNightClock(DateTimeOffset.FromUnixTimeMilliseconds(hour23Ms));
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty, clock: () => clock.Now);
        bench.World.LoadCastleDoorsFromTable(ZakenDoorTable());
        Assert.False(bench.World.IsCastleGeoDoorOpen(ZakenDoorId));

        clock.Set(DateTimeOffset.FromUnixTimeMilliseconds(midnightMs));
        bench.World.AdvanceClientGameTime(midnightMs);
        Assert.True(bench.World.IsCastleGeoDoorOpen(ZakenDoorId));

        bench.World.AdvanceDoorAutoClose(midnightMs + DayNightMechanicsCatalog.ZakenMidnightDoorOpenMs - 1);
        Assert.True(bench.World.IsCastleGeoDoorOpen(ZakenDoorId));
        bench.World.AdvanceDoorAutoClose(midnightMs + DayNightMechanicsCatalog.ZakenMidnightDoorOpenMs);
        Assert.False(bench.World.IsCastleGeoDoorOpen(ZakenDoorId));

        // Same IG day hour 0 must not re-open until the next midnight crossing.
        bench.World.AdvanceClientGameTime(midnightMs + ZoneGameTime.MillisPerIgDay / 24);
        Assert.False(bench.World.IsCastleGeoDoorOpen(ZakenDoorId));
    }

    [Fact]
    public void Game_time_night_flip_swaps_day_and_night_spawns_immediately()
    {
        const int nightMobId = 9_007_734;
        const int dayMobId = 9_007_735;
        var refTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        long refMs = refTime.ToUnixTimeMilliseconds();
        var gameTime = new ZoneGameTime(refMs);
        long dayMs = refMs + ZoneGameTime.MillisPerIgDay * 10 / 24;
        long duskMs = refMs + ZoneGameTime.MillisPerIgDay * 23 / 24;
        long afterMidnightMs = refMs + ZoneGameTime.MillisPerIgDay;

        var catalog = SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            [SpawnCatalog.DefaultMapId] = new(
                SpawnCatalog.DefaultMapId,
                Enabled: true,
                [
                    new SpawnNpcDefinition(
                        nightMobId, 20001, "Night Mob", 100, 200, -3000, 0,
                        true, 100, 80f, 40f, 60, 0, PeriodOfDay: SpawnPeriodOfDay.Night, Lethalable: true),
                    new SpawnNpcDefinition(
                        dayMobId, 20001, "Day Mob", 120, 200, -3000, 0,
                        true, 100, 80f, 40f, 60, 0, PeriodOfDay: SpawnPeriodOfDay.Day, Lethalable: true)
                ])
        });

        var clock = new SteppedNightClock(DateTimeOffset.FromUnixTimeMilliseconds(dayMs));
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            spawnCatalog: catalog,
            clock: () => clock.Now,
            gameTime: gameTime,
            spawnRandom: new Random(1),
            allowAmbientBoats: false,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));

        world.AdvanceSpawnSystem();
        Assert.Contains(dayMobId, world.NpcObjectIds);
        Assert.DoesNotContain(nightMobId, world.NpcObjectIds);

        clock.Set(DateTimeOffset.FromUnixTimeMilliseconds(duskMs));
        world.AdvanceClientGameTime(duskMs);
        Assert.Contains(dayMobId, world.NpcObjectIds);
        Assert.DoesNotContain(nightMobId, world.NpcObjectIds);

        clock.Set(DateTimeOffset.FromUnixTimeMilliseconds(afterMidnightMs));
        world.AdvanceClientGameTime(afterMidnightMs);
        Assert.Contains(nightMobId, world.NpcObjectIds);
        Assert.DoesNotContain(dayMobId, world.NpcObjectIds);

        long dawnMs = afterMidnightMs + ZoneGameTime.MillisPerIgDay * 6 / 24;
        clock.Set(DateTimeOffset.FromUnixTimeMilliseconds(dawnMs));
        world.AdvanceClientGameTime(dawnMs);
        Assert.Contains(dayMobId, world.NpcObjectIds);
        Assert.DoesNotContain(nightMobId, world.NpcObjectIds);
    }

    [Fact]
    public void FoD_area_datapack_uses_night_period_rows_and_a_sibling_map_has_day_and_night()
    {
        var fod = SpawnCatalog.LoadDefault().GetMap("others_23_16");
        Assert.True(fod.Enabled);
        Assert.True(fod.Npcs.Count(n => n.PeriodOfDay == SpawnPeriodOfDay.Night) > 10);
        var mixed = SpawnCatalog.LoadDefault().GetMap("others_21_16");
        Assert.Contains(mixed.Npcs, n => n.PeriodOfDay == SpawnPeriodOfDay.Night);
        Assert.Contains(mixed.Npcs, n => n.PeriodOfDay == SpawnPeriodOfDay.Day);
    }

    sealed class SteppedNightClock(DateTimeOffset start)
    {
        public DateTimeOffset Now { get; private set; } = start;
        public void Set(DateTimeOffset at) => Now = at;
    }
}