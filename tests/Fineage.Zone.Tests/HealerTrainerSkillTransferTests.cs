using Fineage.Game;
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

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player)> CardinalAtTrainerAsync(long adena = 20_000_000)
    {
        var kit = TrainerKit();
        var (_, session, player) = await EnterAtTrainerAsync(kit);
        player.ClassId = 97;
        player.Level = 76;
        player.KnownSkills.Clear();
        player.LearnedSkills.Clear();
        player.Sp = 0;
        if (adena > 0)
            player.Inventory!.Add(ShopTrade.AdenaItemId, (int)adena);
        return (kit, session, player);
    }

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

    [Fact]
    public async Task SkillTransferCleanse_refuses_while_holy_pomander_remains_in_bag()
    {
        var (kit, session, player) = await CardinalAtTrainerAsync();
        Assert.Null(await kit.World.TryGiveItemAsync(session, 15307, 1, default));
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