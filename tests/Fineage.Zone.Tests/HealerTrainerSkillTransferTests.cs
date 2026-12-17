using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Shops;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.NpcHtml;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius <c>ai/others/HealerTrainer</c> SkillTransfer learn/cleanse (#1252): HF script behaviour with CT0 Interlude transfer trees.
/// </summary>
public sealed class HealerTrainerSkillTransferTests
{
    const int HealerNpcObjectId = 62000;
    const int HealerNpcTemplateId = 30032;

    static NetTestKit TrainerKit() =>
        new(loadTestCombat: LoadTestCombatSettings.Disabled,
            spawns: SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                [SpawnCatalog.DefaultMapId] = new(SpawnCatalog.DefaultMapId, true,
                [
                    new SpawnNpcDefinition(
                        HealerNpcObjectId, HealerNpcTemplateId, "Yohanes", NetTestKit.ElfX + 100, NetTestKit.ElfY,
                        NetTestKit.ElfZ, 0, false, 100, 80f, 40f, 60, 0, "Priest", "Trainer", Lethalable: true)
                ])
            }),
            SpawnCatalog.DefaultMapId);

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player)> EnterAtTrainerAsync(NetTestKit kit)
    {
        var (session, player) = await kit.EnterAsync();
        return (kit, session, player);
    }

    /// <summary>Seed the HTML-action cache as if <c>main.htm</c> (SkillTransfer menu) were shown (#1271).</summary>
    static void PrimeTransferMainMenu(ZoneSession session)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "data/html/trainer/main.htm");
        string html = File.ReadAllText(path);
        session.HtmlActions.RecordPage(HtmlActionScope.NpcHtml, HealerNpcObjectId, html);
    }

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player)> ThirdClassHealerAtTrainerAsync(
        int classId,
        long adena = 20_000_000)
    {
        var kit = TrainerKit();
        var (_, session, player) = await EnterAtTrainerAsync(kit);
        player.ClassId = classId;
        player.Level = 76;
        player.KnownSkills.Clear();
        player.LearnedSkills.Clear();
        player.Sp = 0;
        if (adena > 0)
            player.Inventory!.Add(ShopTrade.AdenaItemId, (int)adena);
        return (kit, session, player);
    }

    static Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player)> CardinalAtTrainerAsync(long adena = 20_000_000) =>
        ThirdClassHealerAtTrainerAsync(TransferSkills.CardinalClassId, adena);

    [Fact]
    public async Task SkillTransferLearn_refuses_wrong_class_with_noteach_page()
    {
        var kit = TrainerKit();
        var (_, session, player) = await EnterAtTrainerAsync(kit);
        player.ClassId = 0;
        player.Level = 80;
        var rec = kit.Record();
        PrimeTransferMainMenu(session);
        Assert.Null(await kit.World.TryBypassAsync(session, HealerNpcObjectId,
            "bypass -h Quest HealerTrainer SkillTransferLearn", default));
        Assert.Contains("different path", rec.LastHtml()!.Html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SkillTransferLearn_refuses_low_level_with_learn_lowlevel_page()
    {
        var kit = TrainerKit();
        var (_, session, player) = await EnterAtTrainerAsync(kit);
        player.ClassId = 97;
        player.Level = 40;
        var rec = kit.Record();
        PrimeTransferMainMenu(session);
        Assert.Null(await kit.World.TryBypassAsync(session, HealerNpcObjectId,
            "bypass -h Quest HealerTrainer SkillTransferLearn", default));
        Assert.Contains("3rd class transfer", rec.LastHtml()!.Html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SkillTransferLearn_with_no_remaining_skills_sends_sysmsg_750()
    {
        var (kit, session, player) = await CardinalAtTrainerAsync();
        MarkAllTransferSkillsLearned(kit.Game, player);
        var rec = kit.Record();
        PrimeTransferMainMenu(session);
        Assert.Null(await kit.World.TryBypassAsync(session, HealerNpcObjectId,
            "bypass -h Quest HealerTrainer SkillTransferLearn", default));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutAcquireSkillList)));
        var sys = Assert.IsType<SystemMessageMsg>(rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Single()[1]);
        Assert.Equal(750, sys.Id);
    }

    [Fact]
    public async Task SkillTransferLearn_opens_acquire_list_when_skills_remain()
    {
        var (kit, session, _) = await CardinalAtTrainerAsync();
        var rec = kit.Record();
        PrimeTransferMainMenu(session);
        Assert.Null(await kit.World.TryBypassAsync(session, HealerNpcObjectId,
            "bypass -h Quest HealerTrainer SkillTransferLearn", default));
        var list = Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutAcquireSkillList)));
        var msg = Assert.IsType<AcquireSkillListMsg>(list[1]);
        Assert.Equal(ZoneWorld.AcquireSkillTypeTransfer, msg.SkillType);
        Assert.NotEmpty(msg.Skills);
    }

    [Fact]
    public async Task SkillTransferCleanse_refuses_without_enough_adena()
    {
        var (kit, session, _) = await CardinalAtTrainerAsync(adena: 1);
        var rec = kit.Record();
        PrimeTransferMainMenu(session);
        Assert.Null(await kit.World.TryBypassAsync(session, HealerNpcObjectId,
            "bypass -h Quest HealerTrainer SkillTransferCleanse", default));
        var sys = Assert.IsType<SystemMessageMsg>(rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Single()[1]);
        Assert.Contains("not enough Adena", sys.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(15307)]
    [InlineData(15308)]
    [InlineData(15309)]
    public async Task SkillTransferCleanse_refuses_while_any_holy_pomander_remains_in_bag(int pomanderItemId)
    {
        var (kit, session, player) = await CardinalAtTrainerAsync();
        Assert.Null(await kit.World.TryGiveItemAsync(session, pomanderItemId, 1, default));
        player.LearnedSkills[1013] = 32;
        var rec = kit.Record();
        PrimeTransferMainMenu(session);
        Assert.Null(await kit.World.TryBypassAsync(session, HealerNpcObjectId,
            "bypass -h Quest HealerTrainer SkillTransferCleanse", default));
        Assert.Contains("use all your Holy Pomanders", rec.LastHtml()!.Html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SkillTransferCleanse_strips_skills_refunds_pomander_and_charges_adena()
    {
        const int Recharge = 1013;
        var (kit, session, player) = await CardinalAtTrainerAsync();
        player.LearnedSkills[Recharge] = 32;
        player.KnownSkills[Recharge] = 32;
        long adenaBefore = player.Inventory!.CountOf(ShopTrade.AdenaItemId);
        var rec = kit.Record();
        PrimeTransferMainMenu(session);
        Assert.Null(await kit.World.TryBypassAsync(session, HealerNpcObjectId,
            "bypass -h Quest HealerTrainer SkillTransferCleanse", default));
        Assert.False(player.KnownSkills.ContainsKey(Recharge));
        Assert.False(player.LearnedSkills.ContainsKey(Recharge));
        Assert.Equal(1, player.Inventory.CountOf(15307));
        Assert.Equal(adenaBefore - ZoneWorld.FeeDeleteTransferSkills, player.Inventory.CountOf(ShopTrade.AdenaItemId));
        Assert.DoesNotContain(rec.Html(), h => h.Html.Contains("use all your Holy Pomanders", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(TransferSkills.CardinalClassId, 15307)]
    [InlineData(TransferSkills.EvaSaintClassId, 15308)]
    [InlineData(TransferSkills.ShillienSaintClassId, 15309)]
    public async Task SkillTransferCleanse_refunds_correct_pomander_for_each_third_class(int classId, int pomanderId)
    {
        const int transferSkill = 1013;
        var (kit, session, player) = await ThirdClassHealerAtTrainerAsync(classId);
        if (classId != TransferSkills.CardinalClassId)
        {
            int treeClassId = TransferSkills.ResolveTreeClassId(kit.Game.Classes, classId);
            var tree = kit.Game.TransferSkillTrees.FindClass(treeClassId);
            Assert.NotNull(tree);
            var row = tree.Skills[0];
            player.LearnedSkills[row.SkillId] = row.Level;
            player.KnownSkills[row.SkillId] = row.Level;
        }
        else
        {
            player.LearnedSkills[transferSkill] = 32;
            player.KnownSkills[transferSkill] = 32;
        }

        PrimeTransferMainMenu(session);
        Assert.Null(await kit.World.TryBypassAsync(session, HealerNpcObjectId,
            "bypass -h Quest HealerTrainer SkillTransferCleanse", default));
        Assert.Equal(1, player.Inventory!.CountOf(pomanderId));
    }

    [Fact]
    public async Task SkillTransferCleanse_after_partial_tree_refunds_one_pomander_per_removed_skill()
    {
        var (kit, session, player) = await CardinalAtTrainerAsync();
        player.LearnedSkills[1013] = 32;
        player.KnownSkills[1013] = 32;
        PrimeTransferMainMenu(session);
        Assert.Null(await kit.World.TryBypassAsync(session, HealerNpcObjectId,
            "bypass -h Quest HealerTrainer SkillTransferCleanse", default));
        Assert.Equal(1, player.Inventory!.CountOf(15307));
        Assert.False(player.KnownSkills.ContainsKey(1013));
    }

    [Fact]
    public async Task SkillTransferCleanse_second_attempt_shows_no_skills_page()
    {
        var (kit, session, player) = await CardinalAtTrainerAsync();
        player.LearnedSkills[1013] = 32;
        player.KnownSkills[1013] = 32;
        PrimeTransferMainMenu(session);
        Assert.Null(await kit.World.TryBypassAsync(session, HealerNpcObjectId,
            "bypass -h Quest HealerTrainer SkillTransferCleanse", default));
        var rec = kit.Record();
        Assert.Null(await kit.World.TryBypassAsync(session, HealerNpcObjectId,
            "bypass -h Quest HealerTrainer SkillTransferCleanse", default));
        Assert.Contains("Do not fret", rec.LastHtml()!.Html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SkillTransferCleanse_leaves_foreign_transfer_skill_on_other_classes_tree()
    {
        const int evaTransferSkill = 1018;
        var (kit, session, player) = await CardinalAtTrainerAsync();
        player.LearnedSkills[1013] = 32;
        player.KnownSkills[1013] = 32;
        player.LearnedSkills[evaTransferSkill] = 3;
        player.KnownSkills[evaTransferSkill] = 3;
        PrimeTransferMainMenu(session);
        Assert.Null(await kit.World.TryBypassAsync(session, HealerNpcObjectId,
            "bypass -h Quest HealerTrainer SkillTransferCleanse", default));
        Assert.False(player.KnownSkills.ContainsKey(1013));
        Assert.True(player.KnownSkills.ContainsKey(evaTransferSkill));
        Assert.Equal(1, player.Inventory!.CountOf(15307));
    }

    [Fact]
    public async Task SkillTransferCleanse_posts_ledger_for_adena_fee_and_pomander_refund()
    {
        const int Recharge = 1013;
        var (kit, session, player) = await CardinalAtTrainerAsync();
        player.LearnedSkills[Recharge] = 32;
        player.KnownSkills[Recharge] = 32;
        int ledgerBefore = kit.Ledger.Entries.Count;
        PrimeTransferMainMenu(session);
        Assert.Null(await kit.World.TryBypassAsync(session, HealerNpcObjectId,
            "bypass -h Quest HealerTrainer SkillTransferCleanse", default));
        var newEntries = kit.Ledger.Entries.Skip(ledgerBefore).Select(e => e.Transaction).ToList();
        var bag = LedgerAccount.Inventory(player.ObjectId);
        var cleanse = Assert.Single(newEntries, t => t.Kind == LedgerTxKind.TrainerSkillLearn && t.Reference == 15307);
        Assert.Contains(cleanse.Postings, p => p.Account == bag && p.ItemId == ShopTrade.AdenaItemId && p.Amount < 0);
        Assert.Contains(cleanse.Postings, p => p.Account == bag && p.ItemId == 15307 && p.Amount > 0);
    }

    static void MarkAllTransferSkillsLearned(GameData game, ZoneEntity player)
    {
        int treeClassId = TransferSkills.ResolveTreeClassId(game.Classes, player.ClassId);
        var tree = game.TransferSkillTrees.FindClass(treeClassId);
        Assert.NotNull(tree);
        foreach (var row in tree.Skills)
        {
            player.LearnedSkills[row.SkillId] = row.Level;
            player.KnownSkills[row.SkillId] = row.Level;
        }
    }
}