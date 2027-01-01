using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>
/// Base combat stats in data/classes.json match pinned aCis class XML
/// (<c>ref/acis-382-stable/data/xml/classes/*.xml</c> &lt;set str=... runSpd=.../&gt; per class id).
/// </summary>
public sealed class AcisClassTemplateParityTests
{
    [Fact]
    public void Every_acis_class_template_row_exists_with_matching_base_stats()
    {
        var catalog = ClassCatalog.Load(Path.Combine(AcisPinnedClassXml.RepoRoot(), "data"));
        var mismatches = new List<string>();

        foreach (var row in AcisPinnedClassXml.LoadClassTemplates())
        {
            if (!catalog.TryGet(row.ClassId, out var template))
            {
                mismatches.Add($"class {row.ClassId} missing from classes.json");
                continue;
            }

            void Check(string field, int fineage, int acis)
            {
                if (fineage != acis)
                    mismatches.Add($"class {row.ClassId} {field} {fineage} != aCis {acis}");
            }

            Check("str", template.Str, row.Str);
            Check("dex", template.Dex, row.Dex);
            Check("con", template.Con, row.Con);
            Check("int", template.Int, row.Int);
            Check("wit", template.Wit, row.Wit);
            Check("men", template.Men, row.Men);
            Check("pAtk", template.PAtk, row.PAtk);
            Check("pDef", template.PDef, row.PDef);
            Check("mAtk", template.MAtk, row.MAtk);
            Check("mDef", template.MDef, row.MDef);
            Check("runSpeed", template.RunSpeed, row.RunSpeed);
            Check("walkSpeed", template.WalkSpeed, row.WalkSpeed);
        }

        Assert.True(mismatches.Count == 0, string.Join("\n", mismatches.Take(20)));
    }
}