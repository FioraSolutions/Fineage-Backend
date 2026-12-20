using Fineage.Game.Services;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Scroll of Resurrection (Mobius item 737 → skill 2014) and Blessed Scroll of Resurrection (3936 → 2049).
/// <para>
/// Both are <c>handler="ItemSkills"</c> items whose skill is a <c>PC_BODY</c> cast of the <c>Resurrection</c> effect.
/// Mobius casts them with <c>useMagic</c>, so the scroll is destroyed when the cast starts and the corpse is asked
/// through <c>reviveRequest</c> at hit time — not revived on the spot. Before this path existed the items had no row in
/// <c>data/item-skills.json</c>, so <c>TryUseItem</c> fell through to the equip branch and answered
/// "You cannot equip that item." (issue #1190).
/// </para>
/// </summary>
public sealed class ResurrectionScrollTests
{
    const int ScrollOfResurrection = 737;
    const int BlessedScrollOfResurrection = 3936;
    const int PetResurrectScroll = 6387;

    static NetBridgeRecorder Recorder(NetTestKit kit)
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        return rec;
    }

    static int Grant(NetTestKit kit, ZoneEntity player, int itemId, int count = 1)
    {
        lock (kit.World)
        {
            var item = player.Inventory!.Add(itemId, count);
            player.Inventory.DiscardChanges();
            return item.ObjectId;
        }
    }

    /// <summary>Two characters on one map with the victim dead, which is the state a player meets in game.</summary>
    static async Task<(NetTestKit Kit, ZoneSession ReviverSession, ZoneEntity Reviver, ZoneSession DeadSession,
        ZoneEntity Dead)> DeadPairAsync()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        var mob = kit.World.FirstAttackableNpc()!;
        var (reviverSession, reviver) = await kit.EnterAsync(classId: 10, level: 40,
            x: mob.X, y: mob.Y, z: mob.Z);
        var (deadSession, dead) = await kit.EnterAsync(classId: 0, level: 20,
            x: mob.X + 20, y: mob.Y, z: mob.Z);

        var table = kit.Game.Classes!.Experience;
        long start = table.ExpToBeLevel(20);
        long bar = table.ExpToBeLevel(21) - start;
        dead.Level = 20;
        dead.Exp = start + bar / 2;
        kit.World.KillPlayerByNpcForTest(dead, mob);
        Assert.True(dead.Dead);
        return (kit, reviverSession, reviver, deadSession, dead);
    }

    [Fact]
    public void Catalog_carries_the_resurrection_scrolls_from_the_mobius_data()
    {
        var catalog = ItemSkillCatalog.LoadDefault();

        Assert.True(catalog.TryGet(ScrollOfResurrection, out var plain));
        var plainEffect = Assert.Single(plain.Effects);
        Assert.Equal("resurrection", plainEffect.Kind);
        Assert.Equal(2014, plainEffect.SkillId);
        Assert.Equal(400, plainEffect.CastRange);
        Assert.Equal(15_000, TestCatalogs.Game.Skills.Require(plainEffect.SkillId).HitTimeMsAt(1)); // hit time: the skills.json template
        Assert.Equal(0, plainEffect.Power); // plain scroll restores no exp

        Assert.True(catalog.TryGet(BlessedScrollOfResurrection, out var blessed));
        var blessedEffect = Assert.Single(blessed.Effects);
        Assert.Equal("resurrection", blessedEffect.Kind);
        Assert.Equal(2049, blessedEffect.SkillId);
        Assert.Equal(3_000, TestCatalogs.Game.Skills.Require(blessedEffect.SkillId).HitTimeMsAt(1));
        Assert.Equal(100, blessedEffect.Power); // blessed scroll restores all exp
    }

    [Fact]
    public async Task Using_the_scroll_on_a_corpse_casts_and_consumes_instead_of_equipping()
    {
        var (kit, reviverSession, reviver, _, dead) = await DeadPairAsync();
        var rec = Recorder(kit);
        int scroll = Grant(kit, reviver, ScrollOfResurrection, count: 2);
        reviverSession.SelectedTargetId = dead.ObjectId;
        int before = reviver.Inventory!.CountOf(ScrollOfResurrection);

        Assert.Null(await kit.World.TryUseItemAsync(reviverSession, scroll, CancellationToken.None));

        // Issue #1190: the use used to answer "not_equippable" and never reach the cast.
        Assert.Equal(before - 1, reviver.Inventory.CountOf(ScrollOfResurrection));
        var cast = Assert.IsType<MagicSkillUseMsg>(
            rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse))[^1][1]);
        Assert.Equal(2014, cast.SkillId);
        Assert.Equal(dead.ObjectId, cast.TargetObjectId);
        Assert.Equal(15_000, cast.HitTimeMs);
        // The offer lands at hit time, so nothing has been proposed yet.
        Assert.False(dead.ReviveRequested);
        Assert.True(dead.Dead);
    }

    [Fact]
    public async Task The_offer_arrives_at_hit_time_and_the_corpse_answers_it()
    {
        var (kit, reviverSession, reviver, deadSession, dead) = await DeadPairAsync();
        var rec = Recorder(kit);
        int scroll = Grant(kit, reviver, BlessedScrollOfResurrection);
        reviverSession.SelectedTargetId = dead.ObjectId;

        Assert.Null(await kit.World.TryUseItemAsync(reviverSession, scroll, CancellationToken.None));
        Assert.False(dead.ReviveRequested);

        await kit.World.CompleteCastForTestAsync(reviverSession);

        Assert.True(dead.ReviveRequested);
        Assert.Equal(100d, dead.RevivePower, 3);
        var offer = Assert.IsType<SystemMessageMsg>(
            rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))[^1][1]);
        Assert.Equal(ZoneWorld.SysMsgResurrectionOffer, offer.Id);

        long postDeathExp = dead.Exp;
        Assert.Null(await kit.World.TryReviveAsync(
            deadSession, DeathProtocol.AcceptSkillResurrection, CancellationToken.None));
        Assert.False(dead.Dead);
        // Blessed scroll: power 100 puts back every point lost to the death penalty.
        Assert.Equal(dead.ExpBeforeDeath > postDeathExp ? postDeathExp : dead.Exp, dead.Exp);
        Assert.Equal(0, dead.ExpBeforeDeath);
    }

    [Fact]
    public async Task A_scroll_on_a_live_target_is_refused_and_not_consumed()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting");
        var mob = kit.World.FirstAttackableNpc()!;
        var (reviverSession, reviver) = await kit.EnterAsync(classId: 10, level: 40,
            x: mob.X, y: mob.Y, z: mob.Z);
        var (_, other) = await kit.EnterAsync(classId: 0, level: 20, x: mob.X + 20, y: mob.Y, z: mob.Z);
        int scroll = Grant(kit, reviver, ScrollOfResurrection);
        reviverSession.SelectedTargetId = other.ObjectId;
        int before = reviver.Inventory!.CountOf(ScrollOfResurrection);

        Assert.Null(await kit.World.TryUseItemAsync(reviverSession, scroll, CancellationToken.None));

        Assert.False(other.ReviveRequested);
        Assert.Equal(before, reviver.Inventory.CountOf(ScrollOfResurrection));
        Assert.Equal(0, reviver.CastingUntilMs);
    }

    [Fact]
    public async Task A_scroll_out_of_cast_range_is_refused_and_not_consumed()
    {
        var (kit, reviverSession, reviver, _, dead) = await DeadPairAsync();
        int scroll = Grant(kit, reviver, ScrollOfResurrection);
        reviverSession.SelectedTargetId = dead.ObjectId;
        int before = reviver.Inventory!.CountOf(ScrollOfResurrection);
        // Mobius 2014 castRange is 400; park the reviver well outside it.
        reviver.X = dead.X + 5_000;
        reviver.Y = dead.Y + 5_000;

        Assert.Equal(SkillProtocol.Range,
            await kit.World.TryUseItemAsync(reviverSession, scroll, CancellationToken.None));

        Assert.False(dead.ReviveRequested);
        Assert.Equal(before, reviver.Inventory.CountOf(ScrollOfResurrection));
    }

    [Fact]
    public async Task The_pet_scroll_still_reaches_the_pet_path()
    {
        // 6387 → 2179 carries <target npcType="Pet"/>; the shared resurrection branch must not offer it to a player
        // corpse, which would send a resurrection ConfirmDlg to a pet that never asked.
        var (kit, reviverSession, reviver, _, dead) = await DeadPairAsync();
        int scroll = Grant(kit, reviver, PetResurrectScroll);
        reviverSession.SelectedTargetId = dead.ObjectId;
        int before = reviver.Inventory!.CountOf(PetResurrectScroll);

        Assert.Null(await kit.World.TryUseItemAsync(reviverSession, scroll, CancellationToken.None));

        Assert.False(dead.ReviveRequested);
        Assert.Equal(before, reviver.Inventory.CountOf(PetResurrectScroll));
    }

    [Fact]
    public void Every_generated_resurrection_row_names_a_skill_with_a_hit_time()
    {
        // A row without castRange / hitTime would cast instantly, which no Mobius resurrection scroll does.
        var catalog = ItemSkillCatalog.LoadDefault();
        var rows = new[] { ScrollOfResurrection, BlessedScrollOfResurrection, PetResurrectScroll };
        foreach (int itemId in rows)
        {
            Assert.True(catalog.TryGet(itemId, out var use), $"item {itemId} missing from item-skills.json");
            var effect = Assert.Single(use.Effects);
            Assert.Equal("resurrection", effect.Kind);
            Assert.True(effect.SkillId > 0, $"item {itemId} resurrection row has no skill id");
            Assert.True(TestCatalogs.Game.Skills.Require(effect.SkillId).HitTimeMsAt(1) > 0, $"item {itemId} resurrection skill has no hit time in skills.json");
            Assert.True(effect.CastRange > 0, $"item {itemId} resurrection row has no cast range");
        }
    }
}
