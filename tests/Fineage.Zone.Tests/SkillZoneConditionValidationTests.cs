using Fineage.Game;
using Fineage.Game.RequiredData;
using Fineage.Game.Skills;
using Fineage.Zone.Geo.ZoneTypes;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1247: every <c>&lt;player insideZoneId="N"/&gt;</c> is checked when the skill catalog is bound to the world, not when
/// a player casts. Mobius registers all zone rows at startup, so <c>ConditionPlayerInsideZoneId</c>
/// (<c>ConditionPlayerInsideZoneId.java:41-53</c> → <c>ZoneManager.getZones</c>, <c>ZoneManager.java:643-655</c>) only
/// ever answers geometry; an id no row carries is a datapack hole that must fail the load. Before this gate the hole
/// surfaced once at the first cast as a log line, and the skill stayed silently unusable for the life of the process.
/// </summary>
public sealed class SkillZoneConditionValidationTests
{
    /// <summary>Small real zone row set: one ScriptZone with id 2234, the same id skill 2234 names.</summary>
    static ZoneTypeRegistry ZonesWith(int zoneId) => ZoneTypeRegistry.Parse($$"""
        {
          "zones": [
            {
              "type": "ScriptZone", "name": "allow_s_disrupting_arrow", "id": {{zoneId}},
              "shape": "NPoly", "minZ": -10000, "maxZ": -8000,
              "nodes": [[-90000, -153000], [-87000, -153000], [-87000, -153500], [-90000, -153500]]
            }
          ]
        }
        """, "test-zone-types.json");

    static SkillCatalog ArrowSkill(int zoneId) => SkillCatalog.Parse($$"""
        {
          "skills": [
            {
              "skillId": 2234, "name": "Disrupting Arrow", "operateType": "A1", "targetType": "ONE",
              "castRange": 900,
              "acisSkillType": "PDAM", "canBeReflected": true, "acisCastRange": 900,
              "levelData": [ { "level": 1, "power": 2320, "hitTimeMs": 500, "coolTimeMs": 0 } ],
              "castCondition": { "op": "player", "insideZoneId": {{zoneId}} }
            }
          ]
        }
        """, "test-skills.json");

    [Fact]
    public void Load_fails_naming_skill_zone_and_file_when_the_zone_row_is_missing()
    {
        var skills = ArrowSkill(zoneId: 999_999);
        var zones = ZonesWith(zoneId: 2234);

        var error = Assert.Throws<RequiredDataException>(
            () => SkillZoneConditionValidator.RequireKnownZoneIds(skills, zones));

        Assert.Equal(RequiredDataKind.Skill, error.Kind);
        Assert.Equal("2234", error.Key);
        Assert.Equal("test-skills.json", error.CatalogFile);
        Assert.Contains("insideZoneId=999999", error.Message, StringComparison.Ordinal);
        Assert.Contains("skill 2234", error.Message, StringComparison.Ordinal);
        Assert.Contains("test-skills.json", error.Message, StringComparison.Ordinal);
        Assert.Contains("zone-types.json", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_passes_when_every_named_zone_row_is_loaded()
    {
        SkillZoneConditionValidator.RequireKnownZoneIds(ArrowSkill(zoneId: 2234), ZonesWith(zoneId: 2234));
    }

    [Fact]
    public void Load_checks_nested_conditions_not_only_the_root_player_node()
    {
        // The real row is compound: <and><using kind=BOW/><player insideZoneId=..></and>.
        var skills = SkillCatalog.Parse("""
            {
              "skills": [
                {
                  "skillId": 2234, "name": "Disrupting Arrow", "operateType": "A1", "targetType": "ONE",
                  "castRange": 900,
                  "acisSkillType": "PDAM", "canBeReflected": true, "acisCastRange": 900,
                  "levelData": [ { "level": 1, "power": 2320, "hitTimeMs": 500, "coolTimeMs": 0 } ],
                  "castCondition": {
                    "op": "and",
                    "items": [
                      { "op": "using", "kinds": ["BOW"] },
                      { "op": "player", "insideZoneId": 424242 }
                    ]
                  }
                }
              ]
            }
            """, "test-skills.json");

        var error = Assert.Throws<RequiredDataException>(
            () => SkillZoneConditionValidator.RequireKnownZoneIds(skills, ZonesWith(zoneId: 2234)));

        Assert.Contains("insideZoneId=424242", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_rejects_a_zone_id_that_is_not_a_number_instead_of_dropping_it()
    {
        var skills = SkillCatalog.Parse("""
            {
              "skills": [
                {
                  "skillId": 2234, "name": "Disrupting Arrow", "operateType": "A1", "targetType": "ONE",
                  "acisSkillType": "PDAM", "canBeReflected": true, "acisCastRange": 900,
                  "levelData": [ { "level": 1, "power": 2320, "hitTimeMs": 500, "coolTimeMs": 0 } ],
                  "castCondition": { "op": "player", "insideZoneId": "castle" }
                }
              ]
            }
            """, "test-skills.json");

        var error = Assert.Throws<RequiredDataException>(
            () => SkillZoneConditionValidator.RequireKnownZoneIds(skills, ZonesWith(zoneId: 2234)));

        Assert.Contains("insideZoneId=\"castle\"", error.Message, StringComparison.Ordinal);
        Assert.Contains("skill 2234", error.Message, StringComparison.Ordinal);
    }

    /// <summary>The shipped catalog must load: its two insideZoneId rows name zone rows that exist.</summary>
    [Fact]
    public void Shipped_skill_and_zone_data_load_without_a_zone_condition_hole()
    {
        var game = TestCatalogs.Game;
        SkillZoneConditionValidator.RequireKnownZoneIds(game.Skills, ZoneTypeRegistry.SharedDefault);
        Assert.True(ZoneTypeRegistry.SharedDefault.HasId(2234));
        Assert.True(ZoneTypeRegistry.SharedDefault.HasId(5015));
    }

    /// <summary>
    /// The gate sits on the world's own binding step, so a world built over holey skills never starts: boot fails with
    /// the concrete id instead of the skill quietly refusing every cast.
    /// </summary>
    [Fact]
    public void World_construction_fails_on_a_skill_catalog_with_an_unknown_zone_id()
    {
        var data = GameData.From(
            TestCatalogs.Game.Items,
            new StarterKits([]),
            skills: ArrowSkill(zoneId: 999_999));

        var error = Assert.Throws<RequiredDataException>(() => TestZoneWorld.Own(new ZoneWorld(loadTestCombat: LoadTestCombatSettings.Disabled, expertisePenalty: true, trainerSpLearn: true, game: data, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate)));

        Assert.Contains("insideZoneId=999999", error.Message, StringComparison.Ordinal);
        Assert.Contains("skill 2234", error.Message, StringComparison.Ordinal);
    }
}
