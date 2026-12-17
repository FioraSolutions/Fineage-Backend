using Fineage.Game.Economy;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class TransferSkillCertificateTests
{
    const int PomanderCardinal = 15307;
    const int PomanderEvaSaint = 15308;
    const int PomanderShillienSaint = 15309;

    const int RechargeCardinal = 1013;
    const int RechargeCardinalLevel = 32;
    const int SkillEvaSaint = 1018;
    const int SkillEvaSaintLevel = 3;
    const int SkillShillienSaint = 1020;
    const int SkillShillienSaintLevel = 27;

    [Theory]
    [InlineData(16, PomanderCardinal, RechargeCardinal, RechargeCardinalLevel)]
    [InlineData(30, PomanderEvaSaint, SkillEvaSaint, SkillEvaSaintLevel)]
    [InlineData(43, PomanderShillienSaint, SkillShillienSaint, SkillShillienSaintLevel)]
    [InlineData(0, PomanderCardinal, RechargeCardinal, RechargeCardinalLevel)]
    public async Task Second_class_and_non_healer_cannot_acquire_transfer_via_protocol_or_pomander(
        int classId, int pomander, int skillId, int skillLevel)
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        player.ClassId = classId;
        player.Level = 76;
        player.KnownSkills.Clear();
        player.LearnedSkills.Clear();

        Assert.Null(await kit.World.TryGiveItemAsync(session, pomander, 1, default));
        var stack = player.Inventory!.Items.First(i => i.ItemId == pomander);

        Assert.Equal("bad_request", await kit.World.TryAcquireSkillAsync(
            session, skillId, skillLevel, ZoneWorld.AcquireSkillTypeTransfer, informing: false, default));
        Assert.False(player.KnownSkills.ContainsKey(skillId));

        var rec = kit.Record();
        Assert.Null(await kit.World.TryUseItemAsync(session, stack.ObjectId, default));
        Assert.False(player.KnownSkills.ContainsKey(skillId));
        Assert.Equal(1, player.Inventory.CountOf(pomander));
        var sys = Assert.IsType<SystemMessageMsg>(rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Single()[1]);
        Assert.Equal(129, sys.Id);
    }

    [Theory]
    [InlineData(TransferSkills.CardinalClassId, PomanderCardinal, RechargeCardinal, RechargeCardinalLevel)]
    [InlineData(TransferSkills.EvaSaintClassId, PomanderEvaSaint, SkillEvaSaint, SkillEvaSaintLevel)]
    [InlineData(TransferSkills.ShillienSaintClassId, PomanderShillienSaint, SkillShillienSaint, SkillShillienSaintLevel)]
    public async Task Third_class_healer_acquires_transfer_via_protocol_and_pomander(
        int classId, int pomander, int skillId, int skillLevel)
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        player.ClassId = classId;
        player.Level = 76;
        player.KnownSkills.Clear();
        player.LearnedSkills.Clear();

        Assert.Null(await kit.World.TryGiveItemAsync(session, pomander, 1, default));
        Assert.Null(await kit.World.TryAcquireSkillAsync(
            session, skillId, skillLevel, ZoneWorld.AcquireSkillTypeTransfer, informing: false, default));

        Assert.Equal(skillLevel, player.KnownSkills[skillId]);
        Assert.Equal(0, player.Inventory!.CountOf(pomander));

        player.KnownSkills.Clear();
        player.LearnedSkills.Clear();
        Assert.Null(await kit.World.TryGiveItemAsync(session, pomander, 1, default));
        var stack = player.Inventory.Items.First(i => i.ItemId == pomander);
        Assert.Null(await kit.World.TryUseItemAsync(session, stack.ObjectId, default));
        Assert.Equal(skillLevel, player.KnownSkills[skillId]);
        Assert.Equal(0, player.Inventory.CountOf(pomander));
    }

    [Fact]
    public async Task Pomander_use_with_no_transfer_skill_left_refuses_with_sysmsg_129()
    {
        const int CardinalClass = TransferSkills.CardinalClassId;

        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        player.ClassId = CardinalClass;
        player.Level = 76;
        int treeClassId = TransferSkills.ResolveTreeClassId(kit.Game.Classes, player.ClassId);
        var tree = kit.Game.TransferSkillTrees.FindClass(treeClassId);
        Assert.NotNull(tree);
        foreach (var row in tree.Skills)
        {
            player.LearnedSkills[row.SkillId] = row.Level;
            player.KnownSkills[row.SkillId] = row.Level;
        }

        Assert.Null(await kit.World.TryGiveItemAsync(session, PomanderCardinal, 1, default));
        var pomander = player.Inventory!.Items.First(i => i.ItemId == PomanderCardinal);
        var rec = kit.Record();
        Assert.Null(await kit.World.TryUseItemAsync(session, pomander.ObjectId, default));
        var sys = Assert.IsType<SystemMessageMsg>(rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Single()[1]);
        Assert.Equal(129, sys.Id);
        Assert.Equal(1, player.Inventory.CountOf(PomanderCardinal));
    }
}