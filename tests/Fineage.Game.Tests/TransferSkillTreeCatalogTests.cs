using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class TransferSkillTreeCatalogTests
{
    [Fact]
    public void Load_throws_when_datapack_file_missing()
    {
        var path = Path.Combine(Path.GetTempPath(), "missing-transfer-" + Guid.NewGuid().ToString("n") + ".json");
        Assert.Throws<FileNotFoundException>(() => TransferSkillTreeCatalog.Load(path));
    }

    [Fact]
    public void Parse_requires_non_empty_certificates_section()
    {
        var ex = Assert.Throws<InvalidDataException>(() =>
            TransferSkillTreeCatalog.Parse("""{"trees":[]}""", "test"));
        Assert.Contains("certificates", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_rejects_duplicate_skill_rows()
    {
        const string json = """
            {
              "certificates": [ { "itemId": 15307, "classId": 16 } ],
              "trees": [ {
                "classId": 16,
                "skills": [
                  { "skillId": 1013, "level": 32, "getLevel": 76, "certificateItemId": 15307, "count": 1 },
                  { "skillId": 1013, "level": 32, "getLevel": 76, "certificateItemId": 15307, "count": 1 }
                ]
              } ]
            }
            """;

        var ex = Assert.Throws<InvalidDataException>(() => TransferSkillTreeCatalog.Parse(json, "test"));
        Assert.Contains("repeats skill", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_rejects_duplicate_certificate_item_ids()
    {
        const string json = """
            {
              "certificates": [
                { "itemId": 15307, "classId": 16 },
                { "itemId": 15307, "classId": 16 }
              ],
              "trees": [ {
                "classId": 16,
                "skills": [
                  { "skillId": 1013, "level": 32, "getLevel": 76, "certificateItemId": 15307, "count": 1 }
                ]
              } ]
            }
            """;

        var ex = Assert.Throws<InvalidDataException>(() => TransferSkillTreeCatalog.Parse(json, "test"));
        Assert.Contains("certificate itemId", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_rejects_certificate_without_matching_tree()
    {
        const string json = """
            {
              "certificates": [ { "itemId": 15307, "classId": 99 } ],
              "trees": [ {
                "classId": 16,
                "skills": [
                  { "skillId": 1013, "level": 32, "getLevel": 76, "certificateItemId": 15307, "count": 1 }
                ]
              } ]
            }
            """;

        var ex = Assert.Throws<InvalidDataException>(() => TransferSkillTreeCatalog.Parse(json, "test"));
        Assert.Contains("unknown transfer tree", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}