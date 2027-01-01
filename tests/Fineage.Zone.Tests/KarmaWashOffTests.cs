using Fineage.Game;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Rewards;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis karma wash-off on gained exp (<c>Player.updateKarmaLoss</c> / <c>Formulas.calculateKarmaLost</c>).</summary>
public sealed class KarmaWashOffTests
{
    const int MobId = 9_510_495;
    internal const long MobExpForTest = 1200;
    internal const int MobSpForTest = 10;
    const long MobExp = MobExpForTest;
    const int MobSp = MobSpForTest;

    static KarmaLossCatalog KarmaLoss => KarmaLossCatalog.LoadDefault();

    internal static int LostForTest(int karma, long exp, int level) =>
        Lost(karma, exp, level);

    static int Lost(int karma, long exp, int level) =>
        ZoneWorld.CalculateKarmaLost(karma, exp, KarmaLoss.ModifierForLevel(level));

    static SpawnCatalog MobMap(int mobLevel = 24) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["karma"] = new("karma", true,
            [
                new SpawnNpcDefinition(MobId, 95000 + 99, "KarmaMob", NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 200,
                    1f, 1f, 60, 0, "", "Monster",
                    Level: mobLevel, Exp: MobExp, Sp: MobSp,
                    AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    internal static async Task<(NetTestKit Kit, ZoneEntity Mob, ZoneEntity Player)> SetupPlayerMobAsync(
        int mobLevel = 24, int playerLevel = 1)
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, MobMap(mobLevel), "karma",
            karmaLoss: KarmaLoss);
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        var (_, player) = await kit.EnterAsync();
        player.Level = playerLevel;
        player.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(playerLevel);
        return (kit, mob, player);
    }

    static async Task<(NetTestKit Kit, ZoneEntity Killer, ZoneEntity Victim)> DeathPairAsync(int victimLevel = 20) =>
        await PvpPkDeathKit.PairAsync(victimLevel);

    [Fact]
    public void Karma_loss_table_loads_mobius_ct0_rows()
    {
        var loaded = KarmaLossCatalog.Parse(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "data", KarmaLossCatalog.FileName)));
        Assert.Equal(0.772184315, loaded.ModifierForLevel(1), 9);
        Assert.Equal(5.124704707, loaded.ModifierForLevel(20), 9);
        Assert.Equal(1d, loaded.ModifierForLevel(81));
    }

    [Fact]
    public async Task Real_mob_kill_at_level_1_loses_exact_ct0_karma()
    {
        var (kit, mob, player) = await SetupPlayerMobAsync(mobLevel: 24, playerLevel: 1);
        player.Karma = 5000;
        mob.DamageBy[player.ObjectId] = 500;

        kit.World.ApplyQuestKillReward(player, mob);

        // Mobius decreaseKarma runs after super.addExp (current level row), not the pre-kill level.
        long killExp = KillRewardFormula.CalculateExpAndSp(1, 24, MobExp, MobSp, 500, 500).Exp;
        Assert.Equal(MobExp, killExp);
        int expected = Lost(5000, killExp, player.Level);
        Assert.Equal(expected, 5000 - player.Karma);
        Assert.True(player.Level > 1);
    }

    [Fact]
    public async Task Real_mob_kill_at_level_20_loses_exact_ct0_karma()
    {
        var (kit, mob, player) = await SetupPlayerMobAsync(mobLevel: 24, playerLevel: 20);
        player.Karma = 5000;
        mob.DamageBy[player.ObjectId] = 500;

        kit.World.ApplyQuestKillReward(player, mob);

        int expected = Lost(5000, MobExp, player.Level);
        Assert.Equal(expected, 5000 - player.Karma);
    }

    [Fact]
    public async Task Level_up_kill_uses_new_level_modifier()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, MobMap(), "karma", karmaLoss: KarmaLoss);
        var (_, player) = await kit.EnterAsync();
        var table = kit.Game.Classes!.Experience;
        player.Level = 1;
        player.Exp = table.ExpToBeLevel(1);
        player.Karma = 8000;
        long gain = table.ExpToBeLevel(2) - table.ExpToBeLevel(1);

        kit.World.ApplyQuestExp(player, gain, 0);

        Assert.Equal(2, player.Level);
        Assert.Equal(8000 - Lost(8000, gain, 2), player.Karma);
    }

    [Fact]
    public async Task Mob_below_exp_threshold_does_not_change_karma()
    {
        var (kit, mob, player) = await SetupPlayerMobAsync(mobLevel: 1, playerLevel: 50);
        player.Karma = 720;
        mob.DamageBy[player.ObjectId] = 1000;

        var rec = kit.Record();
        kit.World.ApplyQuestKillReward(player, mob);

        Assert.Equal(720, player.Karma);
        Assert.DoesNotContain(rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)),
            c => c[1] is SystemMessageMsg m && m.Id == ZoneWorld.KarmaChangedMessageId);
    }

    [Fact]
    public async Task Cursed_weapon_blocks_karma_wash_off()
    {
        var (kit, mob, player) = await SetupPlayerMobAsync();
        Assert.Null(await kit.World.TryGiveItemAsync(player.Session!, OlympiadProtocol.Zariche, 1, default));
        kit.World.RunOnWorldThread(() => kit.World.ActivateCursedWeapon(player, OlympiadProtocol.Zariche));
        Assert.True(kit.World.WieldsCursedWeapon(player));
        player.Karma = 720;
        mob.DamageBy[player.ObjectId] = 500;

        kit.World.ApplyQuestKillReward(player, mob);

        Assert.Equal(720, player.Karma);
    }

    [Fact]
    public async Task Pvp_area_blocks_karma_wash_off()
    {
        const int arenaX = -87920, arenaY = 142220, arenaZ = -2000;
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, MobMap(), "karma", karmaLoss: KarmaLoss);
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        var (_, player) = await kit.EnterAsync(x: arenaX, y: arenaY, z: arenaZ);
        Assert.True(kit.World.InPvpArea(player));
        player.Karma = 720;
        mob.DamageBy[player.ObjectId] = 500;

        kit.World.ApplyQuestKillReward(player, mob);

        Assert.Equal(720, player.Karma);
    }

    [Fact]
    public async Task Party_kill_burns_karma_per_member_share_only()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, MobMap(24), "karma", karmaLoss: KarmaLoss);
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        var (_, a) = await kit.EnterAsync();
        var (_, b) = await kit.EnterAsync(x: NetTestKit.ElfX + 40);
        a.Level = 20;
        a.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(20);
        b.Level = 20;
        b.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(20);
        a.Karma = 4000;
        b.Karma = 4000;
        kit.World.FormQuestParty(a, b);
        mob.DamageBy[a.ObjectId] = 500;
        mob.DamageBy[b.ObjectId] = 500;

        kit.World.ApplyQuestKillReward(a, mob);

        long aGain = a.Exp - kit.Game.Classes.Experience.ExpToBeLevel(20);
        long bGain = b.Exp - kit.Game.Classes.Experience.ExpToBeLevel(20);
        Assert.Equal(4000 - Lost(4000, aGain, 20), a.Karma);
        Assert.Equal(4000 - Lost(4000, bGain, 20), b.Karma);
        Assert.True(aGain > 0 && bGain > 0);
    }

    [Fact]
    public async Task Max_level_player_with_full_exp_bar_still_burns_karma()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, MobMap(), "karma", karmaLoss: KarmaLoss);
        var (_, player) = await kit.EnterAsync();
        var table = kit.Game.Classes!.Experience;
        int max = table.MaxLevel;
        player.Level = max;
        player.Exp = table.ExpToBeLevel(max);
        player.Karma = 720;

        kit.World.ApplyQuestExp(player, MobExp, 0);

        int expected = 720 - Lost(720, MobExp, max);
        Assert.Equal(expected, player.Karma);
        Assert.True(expected < 720);
        Assert.Equal(max, player.Level);
        Assert.Equal(table.ExpToBeLevel(max), player.Exp);
    }

    [Fact]
    public async Task Mob_kill_emits_karma_sysmsg_1282_via_fanout()
    {
        var (kit, mob, player) = await SetupPlayerMobAsync();
        player.Karma = 500;
        mob.DamageBy[player.ObjectId] = 500;
        var rec = kit.Record();
        kit.World.ApplyQuestKillReward(player, mob);
        Assert.Contains(rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)),
            c => c[1] is SystemMessageMsg m && m.Id == ZoneWorld.KarmaChangedMessageId);
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task Quest_reward_publish_path_sends_user_info_and_washes_karma()
    {
        const int QuestId = 998;
        const int RoxxyIndex = 0;
        const int BitzIndex = 1;
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer actor = await bench.EnterAsync("pkquest", "PkQuest");
        var roxxy = TalkingIsland.Villagers[RoxxyIndex];
        var bitz = TalkingIsland.Villagers[BitzIndex];
        actor.MoveTo(roxxy.X, roxxy.Y, roxxy.Z);
        Assert.Null(await actor.QuestEvent(roxxy.ObjectId, QuestId, ""));
        Assert.Null(await actor.QuestEvent(roxxy.ObjectId, QuestId, "accept"));
        Assert.Null(await actor.QuestEvent(bitz.ObjectId, QuestId, "heard"));
        Assert.Null(await actor.QuestEvent(roxxy.ObjectId, QuestId, ""));

        const int karmaBefore = 5000;
        actor.Player.Karma = karmaBefore;
        long expBefore = actor.Player.Exp;
        bench.Rec.Calls.Clear();
        Assert.Null(await actor.QuestEvent(roxxy.ObjectId, QuestId, "reward"));

        long rewardExp = actor.Player.Exp - expBefore;
        Assert.True(rewardExp > 0);
        int expected = karmaBefore - Lost(karmaBefore, rewardExp, actor.Player.Level);
        Assert.Equal(expected, actor.Player.Karma);
        var userInfos = bench.Rec.Of(nameof(IWorldEventPublisher.FanoutUserInfo));
        Assert.Single(userInfos);
        Assert.Equal(expected, ((UserInfoMsg)userInfos[0][1]).Karma);
        Assert.Contains(bench.Rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)),
            c => c[1] is SystemMessageMsg m && m.Id == ZoneWorld.KarmaChangedMessageId);
    }

    const int BlessedScrollOfResurrection = 3936;

    static int GrantScroll(NetTestKit kit, ZoneEntity player, int itemId)
    {
        lock (kit.World)
        {
            var item = player.Inventory!.Add(itemId, 1);
            player.Inventory.DiscardChanges();
            return item.ObjectId;
        }
    }

    static async Task<(NetTestKit Kit, ZoneSession ReviverSession, ZoneEntity Reviver, ZoneSession DeadSession, ZoneEntity Dead,
        ZoneSession WatcherSession, ZoneEntity Watcher, NetBridgeRecorder Rec, long PostDeathExp)> BlessedPkCorpseAsync(
        int karmaBeforeDeath)
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            karmaLoss: KarmaLoss);
        var rec = AttachRecorder(kit);

        var mob = kit.World.FirstAttackableNpc()!;
        var (reviverSession, reviver) = await kit.EnterAsync(classId: 10, level: 40, x: mob.X, y: mob.Y, z: mob.Z);
        var (deadSession, dead) = await kit.EnterAsync(classId: 0, x: mob.X + 20, y: mob.Y, z: mob.Z);
        var (watcherSession, watcher) = await kit.EnterAsync(classId: 0, x: mob.X + 300, y: mob.Y, z: mob.Z);

        var table = kit.Game.Classes!.Experience;
        const int level = 40;
        long floor = table.ExpToBeLevel(level);
        long bar = table.ExpToBeLevel(level + 1) - floor;
        dead.Level = level;
        dead.Exp = floor + bar / 2;
        dead.Karma = karmaBeforeDeath;
        kit.World.KillPlayerByNpcOnStep(dead, mob);
        long postDeathExp = dead.Exp;

        int scroll = GrantScroll(kit, reviver, BlessedScrollOfResurrection);
        reviverSession.SelectedTargetId = dead.ObjectId;
        Assert.Null(await kit.World.TryUseItemAsync(reviverSession, scroll, CancellationToken.None));
        await kit.World.CompleteCastNowAsync(reviverSession);
        Assert.True(dead.ReviveRequested);
        return (kit, reviverSession, reviver, deadSession, dead, watcherSession, watcher, rec, postDeathExp);
    }

    static NetBridgeRecorder AttachRecorder(NetTestKit kit)
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        return rec;
    }

    static List<object?[]> UserInfoFanouts(NetBridgeRecorder rec, int objectId) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutUserInfo))
            .Where(c => c[0] is IReadOnlyList<int> ids && ids.Contains(objectId)).ToList();

    static List<object?[]> CharInfoFanouts(NetBridgeRecorder rec, int objectId) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutCharInfo))
            .Where(c => c.Length >= 2 && (int)c[1]! == objectId).ToList();

    static int KarmaBeforeDeathThatWashesToZero(long resurrectionGained, int level)
    {
        var table = GameData.LoadDefault().Classes!.Experience;
        long floor = table.ExpToBeLevel(level);
        long bar = table.ExpToBeLevel(level + 1) - floor;
        long expAtDeath = floor + bar / 2;
        var deathPenalty = PlayerDeathConsequenceRules.ComputeDeathExpLoss(
            expAtDeath, level, DeathRuleCatalog.LoadDefault(), table);

        for (int k = 200; k <= 500_000; k++)
        {
            int kad = Math.Max(0, k - Lost(k, deathPenalty.Lost, level));
            if (kad <= 0)
                continue;
            int after = kad - Lost(kad, resurrectionGained, level);
            if (after == 0)
                return k;
        }

        throw new InvalidOperationException(
            $"no karma wash-off to zero for resurrectionGained={resurrectionGained} level={level}");
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task Resurrection_exp_restore_partial_karma_sends_one_user_info()
    {
        var (kit, _, _, deadSession, dead, _, _, rec, postDeathExp) = await BlessedPkCorpseAsync(karmaBeforeDeath: 5000);
        int karmaAfterDeath = dead.Karma;
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryReviveAsync(
            deadSession, DeathProtocol.AcceptSkillResurrection, CancellationToken.None));

        long gained = dead.Exp - postDeathExp;
        int expectedKarma = karmaAfterDeath - Lost(karmaAfterDeath, gained, dead.Level);
        Assert.True(expectedKarma > 0);
        Assert.Equal(expectedKarma, dead.Karma);

        var userInfos = UserInfoFanouts(rec, dead.ObjectId);
        Assert.Single(userInfos);
        Assert.Equal(expectedKarma, ((UserInfoMsg)userInfos[0][1]!).Karma);
        Assert.Empty(CharInfoFanouts(rec, dead.ObjectId));
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task Resurrection_exp_restore_to_karma_zero_sends_one_user_info_and_char_info()
    {
        var (_, _, _, _, deadProbe, _, _, _, postProbe) = await BlessedPkCorpseAsync(karmaBeforeDeath: 5000);
        long resurrectionGained = PlayerDeathConsequenceRules.ComputeResurrectionExpGain(
            deadProbe.ExpBeforeDeath, postProbe, deadProbe.RevivePower);
        Assert.True(resurrectionGained > 0);
        int karmaBefore = KarmaBeforeDeathThatWashesToZero(resurrectionGained, deadProbe.Level);

        var (kit, _, _, deadSession, dead, _, _, rec, postDeathExp) = await BlessedPkCorpseAsync(karmaBefore);
        long gainedOnAccept = PlayerDeathConsequenceRules.ComputeResurrectionExpGain(
            dead.ExpBeforeDeath, postDeathExp, dead.RevivePower);
        Assert.Equal(resurrectionGained, gainedOnAccept);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryReviveAsync(
            deadSession, DeathProtocol.AcceptSkillResurrection, CancellationToken.None));
        Assert.Equal(0, dead.Karma);

        Assert.Single(UserInfoFanouts(rec, dead.ObjectId));
        Assert.Equal(0, ((UserInfoMsg)UserInfoFanouts(rec, dead.ObjectId)[0][1]!).Karma);
        Assert.Single(CharInfoFanouts(rec, dead.ObjectId));
    }

    [Fact]
    public async Task Death_karma_at_level_1_follows_acis_update_karma_loss_without_wash_sysmsg()
    {
        var (kit, killer, victim) = await DeathPairAsync(victimLevel: 1);
        const int karmaBefore = 199;
        victim.Karma = karmaBefore;
        var rec = kit.Record();
        kit.World.KillPlayerByNpcOnStep(victim, killer);

        if (victim.ExpBeforeDeath > victim.Exp)
        {
            Assert.Equal(
                Lost(karmaBefore, victim.ExpBeforeDeath - victim.Exp, victim.Level),
                karmaBefore - victim.Karma);
        }
        else
            Assert.Equal(karmaBefore, victim.Karma);
        Assert.DoesNotContain(rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)),
            c => c[1] is SystemMessageMsg m && m.Id == ZoneWorld.KarmaChangedMessageId);
    }

    [Fact]
    public async Task Death_karma_at_level_20_follows_acis_update_karma_loss()
    {
        var (kit, killer, victim) = await DeathPairAsync(victimLevel: 20);
        victim.Karma = 1000;
        const int karmaBefore = 1000;
        kit.World.KillPlayerByNpcOnStep(victim, killer);
        Assert.True(victim.Karma < karmaBefore);
    }

    [Fact]
    public async Task Karma_persists_after_mob_wash_and_relog()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, MobMap(), "karma", karmaLoss: KarmaLoss);
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        var who = kit.Create(classId: 54, race: 4);
        var (session, player) = await kit.EnterAsync(who);
        player.Karma = 720;
        mob.DamageBy[player.ObjectId] = 500;
        kit.World.ApplyQuestKillReward(player, mob);
        int after = player.Karma;
        Assert.True(after < 720);

        var kit2 = new NetTestKit(LoadTestCombatSettings.Disabled, MobMap(), "karma", store: kit.Store,
            karmaLoss: KarmaLoss);
        var (_, again) = await kit2.EnterAsync(who);
        Assert.Equal(after, again.Karma);
    }

    static class PvpPkDeathKit
    {
        const int X = 49000, Y = 50000, Z = -3000;

        internal static async Task<(NetTestKit Kit, ZoneEntity Killer, ZoneEntity Victim)> PairAsync(int victimLevel = 20)
        {
            var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
                karmaLoss: KarmaLoss);
            var (_, killer) = await kit.EnterAsync(classId: 0, race: 0, x: X, y: Y, z: Z);
            var (_, victim) = await kit.EnterAsync(classId: 0, race: 0, x: X + 30, y: Y, z: Z);
            victim.Level = victimLevel;
            victim.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(victimLevel);
            return (kit, killer, victim);
        }
    }
}