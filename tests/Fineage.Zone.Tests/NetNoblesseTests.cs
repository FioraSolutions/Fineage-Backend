using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Game.Quests;
using Fineage.Game.Shops;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Block G1 noblesse after Mobius <c>Player.setNoble</c> and Q247 Possessor of a Precious Soul 4: the flag,
/// the noble skill tree, the UserInfo tail, the clan rank floor, persistence, and the quest that grants it.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NetNoblesseTests
{
    const int Caradine = 31740, LadyOfTheLake = 31745, Hannavalt = 30109;
    const int CaradinesLetter3 = 7679, NoblesseTiara = 7694;

    static string LastHtml(WorldBench bench) =>
        Assert.IsType<NpcHtmlMsg>(bench.Rec.Of("FanoutNpcHtml").Last()[1]).Html;

    // The full datapack catalog: Hannavalt's first page links "Subclass 0", and the add list links each
    // "Subclass 4 <id>", so the clicks below are ones the client could actually make (#1271).
    static WorldBench Bench() => new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, html: Fineage.Zone.NpcHtml.NpcHtmlCatalog.LoadDefault());

    static async Task ClickAsync(BenchPlayer p, ZoneEntity npc, string verb) =>
        Assert.Null(await p.BypassAsync(0, $"npc_{npc.ObjectId}_{verb}"));

    static async Task OpenMasterAsync(BenchPlayer p, ZoneEntity master)
    {
        Assert.Null(await p.Talk(master.ObjectId));
        await ClickAsync(p, master, "Subclass 0");
        await ClickAsync(p, master, "Subclass 1");
    }

    static async Task AddPaladinAsync(BenchPlayer p, ZoneEntity master)
    {
        await OpenMasterAsync(p, master);
        await ClickAsync(p, master, "Subclass 4 5");
    }

    [Fact]
    public async Task Noblesse_grants_skills_rank_and_wire_flag_and_survives_relog()
    {
        var bench = Bench();
        var p = await bench.EnterAsync(classId: 2, level: 76);
        Assert.False(p.Player.Noble);
        Assert.DoesNotContain(1323, p.Player.KnownSkills.Keys);

        Assert.True(bench.World.TrySetNoble(p.ObjectId, true));
        Assert.True(p.Player.Noble);
        foreach (int id in new[] { 325, 326, 327, 1323, 1324, 1325, 1326, 1327 })
            Assert.Equal(1, p.Player.KnownSkills[id]);
        Assert.Equal(5, p.Player.PledgeClass);
        Assert.True(Assert.IsType<UserInfoMsg>(bench.Rec.Of("FanoutUserInfo").Last()[1]).Noble);
        Assert.NotEmpty(bench.Rec.Of("FanoutSkillList"));
        Assert.True(p.SavedRecord().Noble);

        await bench.World.LeaveAsync(p.Session, CancellationToken.None);
        var again = await bench.EnterAsync(p.Ticket.Account, p.Ticket.CharacterName);
        Assert.True(again.Player.Noble);
        Assert.Equal(1, again.Player.KnownSkills[1323]);
    }

    [Fact]
    public async Task Hero_skills_only_on_the_base_class()
    {
        var bench = Bench();
        var p = await bench.EnterAsync(classId: 2, level: 76);
        var master = bench.World.SpawnFolkForTests(Hannavalt, p.Player.X + 30, p.Player.Y, p.Player.Z);
        p.Player.Hero = true;
        bench.World.TrySetNoble(p.ObjectId, true);
        Assert.Equal(1, p.Player.KnownSkills[395]);

        await AddPaladinAsync(p, master);
        Assert.True(p.Player.SubClassActive);
        Assert.DoesNotContain(395, p.Player.KnownSkills.Keys);
        Assert.Equal(1, p.Player.KnownSkills[1323]); // noble skills follow every class
    }

    [Fact]
    public async Task Possessor_of_a_precious_soul_4_makes_a_subclass_character_noble()
    {
        var bench = Bench();
        var p = await bench.EnterAsync(classId: 2, level: 76, items: [new StoredItem(CaradinesLetter3, 1, -1)]);
        var master = bench.World.SpawnFolkForTests(Hannavalt, p.Player.X + 30, p.Player.Y, p.Player.Z);
        var caradine = bench.World.SpawnFolkForTests(Caradine, p.Player.X + 20, p.Player.Y, p.Player.Z);

        // Base class: Caradine has nothing for it.
        Assert.Null(await p.QuestEvent(caradine.ObjectId, 247, ""));
        Assert.Null(p.Player.Quests.Find(247));
        Assert.NotNull(await p.QuestEvent(caradine.ObjectId, 247, "31740-03"));
        Assert.Null(p.Player.Quests.Find(247));

        await AddPaladinAsync(p, master);
        p.Player.Level = 75;
        Assert.Null(await p.QuestEvent(caradine.ObjectId, 247, "31740-03"));
        Assert.Equal(1, p.Player.Quests.Find(247)!.Cond);
        Assert.Equal(0, p.Inventory.CountOf(CaradinesLetter3));

        Assert.Null(await p.QuestEvent(caradine.ObjectId, 247, "TELEPORT"));
        Assert.Equal(2, p.Player.Quests.Find(247)!.Cond);

        var lady = bench.World.SpawnFolkForTests(LadyOfTheLake, p.Player.X + 20, p.Player.Y, p.Player.Z);
        Assert.Null(await p.QuestEvent(lady.ObjectId, 247, ""));
        Assert.Contains("quest_event:247:31745-02", LastHtml(bench));
        Assert.Null(await p.QuestEvent(lady.ObjectId, 247, "31745-05"));

        Assert.True(p.Player.Noble);
        Assert.Equal(1, p.Inventory.CountOf(NoblesseTiara));
        Assert.Equal(QuestPhase.Completed, p.Player.Quests.Find(247)!.Phase);
        Assert.Contains(bench.Rec.Of("FanoutSocialAction"), c => (SocialActionId)c[2]! == SocialActionId.Victory);
        Assert.True(p.SavedRecord().Noble);
    }

    [Fact]
    public async Task Unshown_RequestNobless_at_village_master_is_dropped_even_after_Q247_gate()
    {
        var bench = Bench();
        var p = await bench.EnterAsync(classId: 2, level: 76,
            items: [new StoredItem(CaradinesLetter3, 1, -1), new StoredItem(ShopTrade.AdenaItemId, 938360, -1)]);
        var master = bench.World.SpawnFolkForTests(Hannavalt, p.Player.X + 30, p.Player.Y, p.Player.Z);
        var caradine = bench.World.SpawnFolkForTests(Caradine, p.Player.X + 20, p.Player.Y, p.Player.Z);

        await AddPaladinAsync(p, master);
        p.Player.Level = 75;
        p.Player.Sp = 93837;
        Assert.Null(await p.QuestEvent(caradine.ObjectId, 247, "31740-03"));
        p.Player.Quests.Find(247)!.Set("cond", NoblesseGrant.GateReadyCond.ToString());

        int spBefore = p.Player.Sp;
        // Villagemaster pages never show a RequestNobless link (no such link in Mobius CT0 datapack):
        // the Fineage village-master bypass is unreachable after #1271 validation — dropped, not dispatched.
        Assert.Null(await p.Talk(master.ObjectId));
        Assert.Equal(NpcHtmlProtocol.HtmlAction, await p.BypassAsync(0, $"npc_{master.ObjectId}_RequestNobless"));
        Assert.False(p.Player.Noble);
        Assert.Equal(spBefore, p.Player.Sp);

        // The noblesse effect itself is still verified through the direct quest entry — Mobius Q247
        // Lady of the Lake (31745-05 gives setNoble + tiara + exp/sp), no bypass involved.
        var lady = bench.World.SpawnFolkForTests(LadyOfTheLake, p.Player.X + 20, p.Player.Y, p.Player.Z);
        int adenaBefore = p.Inventory.CountOf(ShopTrade.AdenaItemId);
        Assert.Null(await p.QuestEvent(lady.ObjectId, 247, "31745-05"));

        Assert.True(p.Player.Noble);
        Assert.Equal(1, p.Inventory.CountOf(NoblesseTiara));
        Assert.Equal(QuestPhase.Completed, p.Player.Quests.Find(247)!.Phase);

        var bag = LedgerAccount.Inventory(p.Player.ObjectId);
        var questsAcct = LedgerAccount.Of(SystemAccount.Quests);
        var tx = bench.Ledger.Entries.Select(e => e.Transaction)
            .Last(t => t.Kind == LedgerTxKind.QuestReward && t.Reference == NoblesseGrant.GateQuestId);
        Assert.Equal(p.Player.ObjectId, tx.CausedBy);
        Assert.DoesNotContain(tx.Postings, post => post.Account == bag && post.ItemId == ShopTrade.AdenaItemId && post.Amount < 0);
        Assert.Equal(adenaBefore, p.Inventory.CountOf(ShopTrade.AdenaItemId));
        Assert.Contains(tx.Postings, post => post.Account == bag && post.ItemId == NoblesseTiara && post.Amount == 1);
        Assert.True(p.Player.Sp >= spBefore); // Q247 31745-05 pays exp/sp instead of charging certification
    }

    [Fact]
    public async Task Unshown_RequestNobless_before_Q247_gate_is_dropped()
    {
        var bench = Bench();
        var p = await bench.EnterAsync(classId: 2, level: 76);
        var master = bench.World.SpawnFolkForTests(Hannavalt, p.Player.X + 30, p.Player.Y, p.Player.Z);
        Assert.Null(await p.Talk(master.ObjectId));
        // No villagemaster page shows RequestNobless (absent from Mobius CT0 datapack): dropped by
        // validateHtmlAction (#1271) before any handler runs — not the old gate refusal.
        Assert.Equal(NpcHtmlProtocol.HtmlAction, await p.BypassAsync(0, $"npc_{master.ObjectId}_RequestNobless"));
        Assert.False(p.Player.Noble);
    }

    [Fact]
    public async Task Precious_soul_1_wants_an_active_subclass()
    {
        var bench = Bench();
        var p = await bench.EnterAsync(classId: 2, level: 76);
        var talien = bench.World.SpawnFolkForTests(31739, p.Player.X + 20, p.Player.Y, p.Player.Z);
        Assert.Null(await p.QuestEvent(talien.ObjectId, 241, ""));
        Assert.DoesNotContain("quest_event:241:31739-03", LastHtml(bench));
        Assert.NotNull(await p.QuestEvent(talien.ObjectId, 241, "31739-03"));
        Assert.Null(p.Player.Quests.Find(241));
        var html = LastHtml(bench);
        Assert.False(string.IsNullOrWhiteSpace(html));
        Assert.Contains("Talien", html);
    }
}
