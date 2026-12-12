using Fineage.Game.Services;
using Xunit;
namespace Fineage.Game.Tests;

public sealed class NpcScriptRegistryTests
{
    [Fact]
    public void LoadDefault_knows_html_script_names()
    {
        var r = NpcScriptRegistry.LoadDefault();
        Assert.True(r.Knows("FirstClassTransferTalk"));
        Assert.False(r.Knows("TotallyFakeScript"));
    }

    [Fact]
    public void HealerTrainer_lists_its_npc_ids_in_the_registry_data()
    {
        // #1249/#1251: the healer ids live only in data/npc-scripts.json (HealerTrainer npcIds);
        // the zone reads them from there, never from a C# id list.
        var r = NpcScriptRegistry.LoadDefault();
        Assert.True(r.TryGet("HealerTrainer", out var entry));
        Assert.Equal("healer_trainer", entry.Pipeline);
        Assert.Contains(30032, entry.NpcIds);
        Assert.Contains(30116, entry.NpcIds);
        Assert.Equal(42, entry.NpcIds.Count);
        Assert.True(r.HandlesNpc("HealerTrainer", 30032));
        Assert.False(r.HandlesNpc("HealerTrainer", 30010));
        Assert.True(r.TryScriptForNpc(30032, out var owner));
        Assert.Equal("HealerTrainer", owner.Id);
        Assert.False(r.TryScriptForNpc(30010, out _));
    }
}
