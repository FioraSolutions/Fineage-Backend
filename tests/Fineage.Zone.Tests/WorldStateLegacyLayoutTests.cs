using System.Text.Json;
using Fineage.Accounts;
using Fineage.Zone.Persistence;
using Fineage.Zone.SevenSigns;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// The sidecars the pre-#984 writers left on disk have no <c>schemaVersion</c>: the snapshots (no naming policy) saved
/// <c>"Version": 1</c> in PascalCase, indented. The cutover reads that layout explicitly, and only that layout; every
/// other unversioned file still stops the start naming the system and the file.
/// The samples below are byte-for-byte the shape <c>JsonSevenSignsStore.Save</c> (47d82283, #147) and its siblings
/// wrote before c9b4afbe (#984).
/// </summary>
public sealed class WorldStateLegacyLayoutTests
{
    static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);

    /// <summary>A real seven-signs.json from the pre-#984 writer (period 2, dawn owns Avarice, two cabal members).</summary>
    const string LegacySevenSigns = """
        {
          "Version": 1,
          "Cycle": 14,
          "Period": 2,
          "PreviousWinner": 1,
          "DawnStonePoints": 104250,
          "DuskStonePoints": 98800,
          "DawnFestivalScore": 1620,
          "DuskFestivalScore": 1390,
          "NextChangeUnixMs": 1798761600000,
          "AvariceOwner": 1,
          "GnosisOwner": 2,
          "StrifeOwner": 1,
          "Players": [
            {
              "CharacterId": 268435456,
              "Cabal": 1,
              "Seal": 1,
              "BlueStones": 12,
              "GreenStones": 3,
              "RedStones": 0,
              "Contribution": 4200,
              "AncientAdena": 650
            },
            {
              "CharacterId": 268435901,
              "Cabal": 2,
              "Seal": 2,
              "BlueStones": 0,
              "GreenStones": 0,
              "RedStones": 9,
              "Contribution": 1800,
              "AncientAdena": 0
            }
          ]
        }
        """;

    static string TempStateDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), "fineage-world-state-legacy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    static WorldStateCutoverResult CutOver(MemoryAccountStore store, string directory, string system) =>
        Assert.Single(WorldStateCutover.Run(store, directory, () => Now), r => r.System == system);

    [Fact]
    public void Seven_signs_pre_schema_sidecar_is_imported_with_every_value_and_archived()
    {
        string directory = TempStateDirectory();
        try
        {
            var store = MemoryAccountStore.InMemory();
            string path = Path.Combine(directory, "seven-signs.json");
            File.WriteAllText(path, LegacySevenSigns);

            var result = CutOver(store, directory, WorldStateSystems.SevenSigns);

            Assert.Equal(WorldStateCutoverAction.Imported, result.Action);
            Assert.False(File.Exists(path));
            Assert.True(File.Exists(result.ArchivedPath));
            Assert.Equal(LegacySevenSigns, File.ReadAllText(result.ArchivedPath!));

            var saved = store.LoadWorldState(WorldStateSystems.SevenSigns)!;
            Assert.Equal(1, saved.SchemaVersion);
            Assert.Equal(1, saved.Revision);
            var snapshot = WorldStateCatalog.SevenSigns.Parse(saved);
            Assert.Equal(1, snapshot.SchemaVersion);
            Assert.Equal(14, snapshot.Cycle);
            Assert.Equal(2, snapshot.Period);
            Assert.Equal(1, snapshot.PreviousWinner);
            Assert.Equal(104_250, snapshot.DawnStonePoints);
            Assert.Equal(98_800, snapshot.DuskStonePoints);
            Assert.Equal(1620, snapshot.DawnFestivalScore);
            Assert.Equal(1390, snapshot.DuskFestivalScore);
            Assert.Equal(1_798_761_600_000, snapshot.NextChangeUnixMs);
            Assert.Equal((1, 2, 1), (snapshot.AvariceOwner, snapshot.GnosisOwner, snapshot.StrifeOwner));
            Assert.Equal(2, snapshot.Players.Count);
            var first = snapshot.Players[0];
            Assert.Equal((268_435_456, 1, 1, 12, 3, 0, 4200, 650),
                (first.CharacterId, first.Cabal, first.Seal, first.BlueStones, first.GreenStones, first.RedStones, first.Contribution, first.AncientAdena));
            Assert.Equal(268_435_901, snapshot.Players[1].CharacterId);
            Assert.Equal(9, snapshot.Players[1].RedStones);

            // The stored document carries schemaVersion, never the old key.
            using var stored = JsonDocument.Parse(saved.Json);
            Assert.Equal(1, stored.RootElement.GetProperty("schemaVersion").GetInt32());
            Assert.False(stored.RootElement.TryGetProperty("Version", out _));

            // And the engine opens on it.
            var festival = new SevenSignsFestivalRuntime(SevenSignsFestivalCatalog.LoadDefault());
            Assert.NotNull(SevenSignsEngine.Open(WorldStateStore.Open(store), Now, festival));

            Assert.All(WorldStateCutover.Run(store, directory, () => Now), r => Assert.Equal(WorldStateCutoverAction.None, r.Action));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>One pre-#984 file per other kind that saved PascalCase <c>Version</c>.</summary>
    public static TheoryData<string, string, string> OtherPreSchemaSidecars => new()
    {
        {
            WorldStateSystems.Olympiad, "olympiad.json",
            """
            {
              "Version": 1,
              "Cycle": 3,
              "Period": 0,
              "OlympiadEndUnixMs": 1799000000000,
              "ValidationEndUnixMs": 1799500000000,
              "NextWeeklyUnixMs": 1798500000000,
              "Granted": [ 268435456 ],
              "Nobles": [ { "CharacterId": 268435456, "ClassId": 88, "Name": "Dwarf", "Points": 18, "Done": 4, "Won": 3, "Lost": 1, "Drawn": 0 } ],
              "Heroes": [],
              "LastPeriod": [],
              "Passes": [ { "CharacterId": 268435456, "Passes": 2 } ]
            }
            """
        },
        {
            WorldStateSystems.Lottery, "lottery.json",
            """
            {
              "Version": 1,
              "Number": 7,
              "Prize": 123456,
              "EndUnixMs": 1799000000000,
              "SuspendAnnounced": false,
              "NextSerial": 5,
              "Draws": [],
              "Tickets": []
            }
            """
        },
        {
            WorldStateSystems.MonsterRace, "monster-race-state.json",
            """
            {
              "Version": 1,
              "RaceNumber": 22,
              "CycleStartUnixMs": 1798000000000,
              "LastHandledCountdown": -1,
              "History": [],
              "BetsPerLane": { "3": 5000 },
              "Runners": [],
              "Speeds": [],
              "FirstLaneIndex": 2,
              "SecondLaneIndex": 5,
              "State": 0,
              "PacketCodeIndex": 0
            }
            """
        },
        {
            // The old snapshot kept PeriodEndUnixMs as a field, which the writer never serialized.
            WorldStateSystems.FishingChampionship, "fishing-championship.json",
            """
            {
              "Version": 1,
              "Current": [ { "Name": "Anglerfish", "Length": 41.5, "Claimed": false } ],
              "Winners": []
            }
            """
        },
        {
            WorldStateSystems.Punishment, "punishments.json",
            """
            {
              "Version": 1,
              "Rows": [ { "Version": 1, "Key": "spammer", "Affect": "Account", "Type": "ChatBan", "ExpirationUnixMs": 1799000000000, "Reason": "ads", "PunishedBy": "gm" } ]
            }
            """
        }
    };

    [Theory]
    [MemberData(nameof(OtherPreSchemaSidecars))]
    public void Every_kind_whose_pre_schema_writer_used_PascalCase_Version_imports_its_sidecar(string system, string fileName, string json)
    {
        string directory = TempStateDirectory();
        try
        {
            var store = MemoryAccountStore.InMemory();
            string path = Path.Combine(directory, fileName);
            File.WriteAllText(path, json);

            var result = CutOver(store, directory, system);

            Assert.Equal(WorldStateCutoverAction.Imported, result.Action);
            Assert.False(File.Exists(path));
            var saved = store.LoadWorldState(system)!;
            using var stored = JsonDocument.Parse(saved.Json);
            Assert.Equal(1, stored.RootElement.GetProperty("schemaVersion").GetInt32());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Fishing_pre_schema_snapshot_is_state_not_the_settings_catalog_and_keeps_its_entries()
    {
        string directory = TempStateDirectory();
        try
        {
            var store = MemoryAccountStore.InMemory();
            File.WriteAllText(Path.Combine(directory, "fishing-championship.json"),
                "{ \"Version\": 1, \"Current\": [ { \"Name\": \"Anglerfish\", \"Length\": 41.5, \"Claimed\": false } ], \"Winners\": [] }");

            Assert.Equal(WorldStateCutoverAction.Imported, CutOver(store, directory, WorldStateSystems.FishingChampionship).Action);

            var snapshot = WorldStateCatalog.FishingChampionship.Parse(store.LoadWorldState(WorldStateSystems.FishingChampionship)!);
            var entry = Assert.Single(snapshot.Current);
            Assert.Equal("Anglerfish", entry.Name);
            Assert.Equal(41.5, entry.Length);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("""{ "Version": 2, "Cycle": 1 }""", "'Version' key is 2")]
    [InlineData("""{ "Version": "1", "Cycle": 1 }""", "'Version' key is \"1\"")]
    [InlineData("""{ "Version": 1, "Cycle": 1, "Ancient": 5, "Mystery": true }""", "unexpected key(s): Ancient, Mystery")]
    [InlineData("""{ "Cycle": 14, "Period": 2 }""", "missing schemaVersion")]
    [InlineData("""{ "schemaVersion": 9, "Cycle": 1 }""", "unsupported schemaVersion 9")]
    [InlineData("""[ { "Version": 1 } ]""", "root JSON value must be an object")]
    [InlineData("""{ "Version": 1, "Cycle": "many" }""", "does not match the snapshot schema")]
    public void Seven_signs_sidecar_that_is_not_the_known_legacy_layout_still_stops_the_start(string json, string expectedInMessage)
    {
        string directory = TempStateDirectory();
        try
        {
            var store = MemoryAccountStore.InMemory();
            string path = Path.Combine(directory, "seven-signs.json");
            File.WriteAllText(path, json);

            var ex = Assert.Throws<WorldStateCutoverException>(() => WorldStateCutover.Run(store, directory, () => Now));

            Assert.Equal(WorldStateSystems.SevenSigns, ex.System);
            Assert.Equal(path, ex.FilePath);
            Assert.Contains(path, ex.Message, StringComparison.Ordinal);
            Assert.Contains(expectedInMessage, ex.Message, StringComparison.Ordinal);
            Assert.True(File.Exists(path));
            Assert.Null(store.LoadWorldState(WorldStateSystems.SevenSigns));
            Assert.Empty(store.ListWorldStateImports());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Camel_case_kinds_still_read_their_lowercase_version_and_do_not_accept_PascalCase_Version()
    {
        string directory = TempStateDirectory();
        try
        {
            var store = MemoryAccountStore.InMemory();
            string path = Path.Combine(directory, "boss-schedule.json");
            File.WriteAllText(path, """{ "version": 1, "bosses": [] }""");
            Assert.Equal(WorldStateCutoverAction.Imported, CutOver(store, directory, WorldStateSystems.BossSchedule).Action);

            File.WriteAllText(path, """{ "Version": 1, "bosses": [] }""");
            var ex = Assert.Throws<WorldStateCutoverException>(() => WorldStateCutover.Run(MemoryAccountStore.InMemory(), directory, () => Now));
            Assert.Equal(WorldStateSystems.BossSchedule, ex.System);
            Assert.Contains("missing schemaVersion", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
