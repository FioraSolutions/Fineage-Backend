using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>CT0 Interlude has no transfer skills: AcquireSkillType is USUAL / FISHING / PLEDGE only.</summary>
public sealed class AcquireSkillTypeTests
{
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public async Task Unknown_acquire_skill_type_is_refused(int skillType)
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, _) = await kit.EnterAsync();
        Assert.Equal("bad_request", await kit.World.TryAcquireSkillAsync(session, 1013, 1, skillType, informing: false, default));
        Assert.Equal("bad_request", await kit.World.TryAcquireSkillAsync(session, 1013, 1, skillType, informing: true, default));
    }

    [Fact]
    public void Transfer_tree_data_file_is_gone()
    {
        string root = AppContext.BaseDirectory;
        Assert.False(File.Exists(Path.Combine(root, "data", "skill-transfer-trees.json")));
    }
}
