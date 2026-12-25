using Fineage.Game.Quests;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Q362 Bard's Mandolin (#1393): generated quest HTML keeps the Mobius page suffix on <c>quest_event:</c>
/// links; the shared bypass normalizer must accept that wire and start the quest.
/// </summary>
public sealed class BardSwanQuestBypassTests
{
    const int BardSwanNpcId = 30957;
    const int QuestId = 362;
    const string HelpLink = "quest_event:362:30957-02.htm";
    const string MobiusScriptLink = "Script Q00362_BardsMandolin 30957-02.htm";

    static Func<DateTimeOffset> FixedClock => () => DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);

    [Fact]
    public async Task Bard_Swan_help_link_accepts_quest_via_bypass()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: FixedClock);
        BenchPlayer actor = await bench.EnterAsync("bidlo", "Bidlo", level: 80);
        var swan = bench.World.SpawnFolkNpc(BardSwanNpcId, actor.Player.X + 10, actor.Player.Y, actor.Player.Z);

        Assert.Null(await actor.QuestEvent(swan.ObjectId, QuestId, ""));
        string html = LastNpcHtml(bench).Html;
        Assert.Contains("Her flute playing is sublime", html, StringComparison.Ordinal);
        Assert.Contains(HelpLink, html, StringComparison.Ordinal);

        Assert.Null(await actor.BypassAsync(swan.ObjectId, HelpLink));
        var progress = actor.Player.Quests.Find(QuestId);
        Assert.NotNull(progress);
        Assert.Equal(1, progress!.Cond);
        Assert.Equal(QuestPhase.Started, progress.Phase);
    }

    [Fact]
    public async Task Bard_Swan_Mobius_script_bypass_wire_also_accepts_quest()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: FixedClock);
        BenchPlayer actor = await bench.EnterAsync("bidlo2", "Bidlo2", level: 80);
        var swan = bench.World.SpawnFolkNpc(BardSwanNpcId, actor.Player.X + 10, actor.Player.Y, actor.Player.Z);

        Assert.Null(await actor.QuestEvent(swan.ObjectId, QuestId, ""));
        Assert.Null(await actor.BypassAsync(swan.ObjectId, MobiusScriptLink));

        var progress = actor.Player.Quests.Find(QuestId);
        Assert.NotNull(progress);
        Assert.Equal(1, progress!.Cond);
    }

    [Fact]
    public async Task Forged_quest_bypass_is_still_refused()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: FixedClock);
        BenchPlayer actor = await bench.EnterAsync("forger", "Forger", level: 80);
        var swan = bench.World.SpawnFolkNpc(BardSwanNpcId, actor.Player.X + 10, actor.Player.Y, actor.Player.Z);

        Assert.Equal(NpcHtmlProtocol.HtmlAction, await actor.BypassAsync(swan.ObjectId, HelpLink));
        Assert.Null(actor.Player.Quests.Find(QuestId));

        Assert.Null(await actor.QuestEvent(swan.ObjectId, QuestId, ""));
        Assert.Equal(QuestProtocol.State, await actor.QuestEvent(swan.ObjectId, QuestId, "30957-99"));
        Assert.Null(actor.Player.Quests.Find(QuestId));
    }

    static NpcHtmlMsg LastNpcHtml(WorldBench bench) =>
        Assert.IsType<NpcHtmlMsg>(bench.Rec.Of(nameof(IWorldEventPublisher.FanoutNpcHtml)).Last()[1]);
}