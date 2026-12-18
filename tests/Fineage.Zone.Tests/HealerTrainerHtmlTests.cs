using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Game.L10n;
using Fineage.Protocol;
using Fineage.Zone.NpcHtml;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1249: Mobius HealerTrainer healers (42 Trainer templates) serve their first talk from the
/// <c>ai/others/HealerTrainer</c> script (<c>AbstractNpcAI.onFirstTalk</c> → <c>{id}.html</c>), not from
/// <c>data/html/trainer/</c>. Their pages are imported into <c>data/html/trainer/</c> and the script pipeline
/// serves first talk, the <c>-1.html</c> info page and the skill-transfer pages for exactly those ids.
/// </summary>
public sealed class HealerTrainerHtmlTests
{
    static readonly int[] SampleHealerTrainers = [30032, 30116];

    [Fact]
    public void Healer_trainers_serve_their_own_first_page_not_nothing_to_say()
    {
        var world = TestZoneWorld.Own(new ZoneWorld(loadTestCombat: LoadTestCombatSettings.Disabled, expertisePenalty: true, trainerSpLearn: true, ledgerJournal: new MemoryLedgerJournal(), adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        foreach (int npcId in SampleHealerTrainers)
        {
            string page = world.ReadNpcPage("en", "Trainer", npcId, 0);
            Assert.DoesNotContain(NpcHtmlText.NothingToSay, page, StringComparison.Ordinal);
            Assert.Contains("SkillList", page, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Talk_to_a_healer_trainer_opens_the_script_page_and_info_bypass_works()
    {
        var npc = new SpawnNpcDefinition(
            61000, 30032, "Yohanes", NetTestKit.ElfX + 100, NetTestKit.ElfY, NetTestKit.ElfZ, 0, false, 100, 80f, 40f, 60, 0, "Priest", "Trainer",
                      Lethalable: true);
        var map = new SpawnMapDefinition(SpawnCatalog.DefaultMapId, true, [npc]);
        var spawns = SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { [SpawnCatalog.DefaultMapId] = map });
        using var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, spawns, SpawnCatalog.DefaultMapId);
        var rec = kit.Record();
        var (session, _) = await kit.EnterAsync();
        Assert.Null(await kit.World.TryNpcTalkAsync(session, 61000, CancellationToken.None));
        string firstPage = Assert.IsType<NpcHtmlMsg>(rec.LastHtml()).Html;
        Assert.Contains("Yohanes", firstPage, StringComparison.Ordinal);
        Assert.Contains("SkillList", firstPage, StringComparison.Ordinal);

        // Real entrance: the packet the client sends for the {id}-1.html link on the first page
        // (bypass -h Quest HealerTrainer 30032-1.html), checked on the wire — no test hook.
        Assert.Null(await kit.World.TryBypassAsync(session, 61000, "bypass -h Quest HealerTrainer 30032-1.html", CancellationToken.None));
        string infoPage = Assert.IsType<NpcHtmlMsg>(rec.LastHtml()).Html;
        Assert.Contains("Einhasad", infoPage, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_spawned_trainer_in_the_starting_towns_has_a_first_page()
    {
        var catalog = NpcHtmlCatalog.LoadDefault();
        var spawns = SpawnCatalog.LoadDefault();
        var towns = new[]
        {
            SpawnCatalog.TalkingIslandVillageMapId,
            "dark_elven_village", "dark_elf_starting",
            "gludin", "gludio", "dion", "giran"
        };
        var missing = new List<string>();
        foreach (string mapId in towns)
        {
            foreach (var row in spawns.GetMap(mapId).Npcs)
            {
                if (row.Attackable)
                    continue;
                bool typed = row.NpcType == "Trainer" || row.NpcType.StartsWith("VillageMaster", StringComparison.Ordinal);
                if (!typed)
                    continue;
                string folder = NpcHtmlPaths.Folder(row.NpcType, row.NpcId);
                bool hasPage = catalog.Contains($"{folder}/{row.NpcId}.htm")
                    || catalog.Contains($"{folder}/{row.NpcId}-noteach.htm")
                    || catalog.Contains($"default/{row.NpcId}.htm");
                if (!hasPage)
                    missing.Add($"{mapId} npc {row.NpcId} ({row.NpcType}) expected data/html/{folder}/{row.NpcId}.htm");
            }
        }

        Assert.True(missing.Count == 0, "Starters without a first page:\n  " + string.Join("\n  ", missing));
    }

    [Fact]
    public void A_non_healer_trainer_keeps_the_trainer_folder()
    {
        Assert.Equal("trainer", NpcHtmlPaths.Folder("Trainer", 30010));
        var catalog = NpcHtmlCatalog.FromDocuments(new Dictionary<string, string>
        {
            ["trainer/30010.htm"] = "<html>Master Auron</html>"
        });
        var pages = new LocalizedHtml(LocalizationCatalog.Empty(new FineageLocalizationLog()), catalog);
        Assert.Equal("<html>Master Auron</html>", pages.ReadNpc("en", "Trainer", 30010, 0));
    }
}
