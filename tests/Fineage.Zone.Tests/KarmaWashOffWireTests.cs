using Fineage.Game;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Rewards;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Fineage.Testing;
using Xunit;

namespace Fineage.Zone.Tests;

[Trait("Category", "Integration")]
[Collection(nameof(NetLoopbackWireCollection))]
public sealed class KarmaWashOffWireTests
{
    const int X = 49000, Y = 50000, Z = -3000;
    const int MobObjectId = 9_510_495;
    const long MobExp = 1200;
    const int MobSp = 10;

    static CancellationToken Ct => CancellationToken.None;

    static KarmaLossCatalog KarmaLoss => KarmaLossCatalog.LoadDefault();

    static SpawnCatalog KarmaMobMap() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["karma"] = new("karma", true,
            [
                new SpawnNpcDefinition(MobObjectId, 95000 + 99, "KarmaMob", X + 60, Y, Z, 0, true, 200,
                    1f, 1f, 60, 0, "", "Monster",
                    Level: 40, Exp: MobExp, Sp: MobSp,
                    AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    static List<EntitySpawnMsg> SpawnsOf(IEnumerable<PacketEnvelope> frames, NetMoveVisibilityRig.Player who) =>
        frames.Where(f => f.Opcode == NetOpcode.EntitySpawn)
            .Select(f => NetCodec.DecodeEntitySpawn(f.Payload))
            .Where(s => s.EntityValue == who.EntityValue)
            .ToList();

    static List<RelationChangedNetMsg> RelationsFor(IEnumerable<PacketEnvelope> frames, int objectId) =>
        frames.Where(f => f.Opcode == NetOpcode.RelationChanged)
            .Select(f => NetCodec.DecodeRelationChanged(f.Payload))
            .Where(r => r.ObjectId == objectId)
            .ToList();

    static List<UserInfoNetMsg> UserInfos(IEnumerable<PacketEnvelope> frames) =>
        frames.Where(f => f.Opcode == NetOpcode.UserInfo).Select(f => NetCodec.DecodeUserInfo(f.Payload)).ToList();

    static int Lost(int karma, long exp, int level) =>
        ZoneWorld.CalculateKarmaLost(karma, exp, KarmaLoss.ModifierForLevel(level));

    static Task SendForcedAttackAsync(NetMoveVisibilityRig.Player who, NetMoveVisibilityRig.Player target)
    {
        async Task Send()
        {
            await who.Net.SendAsync(NetOpcode.AttackRequest,
                NetCodec.EncodeAttackRequest(new AttackRequestNetMsg { TargetObjectId = target.ObjectId, Forced = true }), Ct);
            await who.DrainAsync();
            await who.Net.SendAsync(NetOpcode.AttackRequest,
                NetCodec.EncodeAttackRequest(new AttackRequestNetMsg { TargetObjectId = target.ObjectId, Forced = true }), Ct);
            await who.DrainAsync();
        }

        return Send();
    }

    static async Task<(NetMoveVisibilityRig Rig, NetMoveVisibilityRig.Player A, NetMoveVisibilityRig.Player B,
        NetMoveVisibilityRig.Player Watcher)> TrioAsync()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        var a = await rig.JoinAsync(X, Y, Z);
        var b = await rig.JoinAsync(X + 30, Y, Z);
        var w = await rig.JoinAsync(X + 300, Y, Z);
        await a.DrainAsync();
        await b.DrainAsync();
        await w.DrainAsync();
        b.Entity.MaxHp = b.Entity.CurHp = 100_000;
        return (rig, a, b, w);
    }

    static async Task FightUntilAsync(NetMoveVisibilityRig rig, NetMoveVisibilityRig.Player a, NetMoveVisibilityRig.Player b, Func<bool> done)
    {
        await SendForcedAttackAsync(a, b);
        for (int i = 0; i < 40 && !done(); i++)
            await rig.AdvanceAsync(500);
    }

    [Fact]
    public async Task Partial_karma_loss_via_kill_reward_updates_relation_without_entity_spawn()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct, KarmaMobMap(), "karma");
        await using var _ = rig;
        var pk = await rig.JoinAsync(X, Y, Z);
        var watcher = await rig.JoinAsync(X + 300, Y, Z);
        await pk.DrainAsync();
        await watcher.DrainAsync();
        var mob = rig.World.FindNpcByTemplate(95000 + 99);
        Assert.NotNull(mob);

        var table = TestCatalogs.Game.Classes!.Experience;
        const int stableLevel = 40;
        pk.Entity.Level = stableLevel;
        pk.Entity.Exp = table.ExpToBeLevel(stableLevel);
        await pk.DrainAsync();

        pk.Entity.Karma = 500;
        mob.DamageBy[pk.ObjectId] = 500;
        long killExp = KillRewardFormula.CalculateExpAndSp(
            stableLevel, mob.Level, MobExp, MobSp, 500, 500).Exp;
        Assert.Equal(MobExp, killExp);
        rig.World.ApplyQuestKillReward(pk.Entity, mob);
        int expected = 500 - Lost(500, killExp, pk.Entity.Level);

        var watcherFrames = await watcher.DrainAsync();
        Assert.Equal(expected, pk.Entity.Karma);
        Assert.Empty(SpawnsOf(watcherFrames, pk));

        var relation = RelationsFor(watcherFrames, pk.ObjectId).LastOrDefault();
        Assert.NotNull(relation);
        Assert.Equal(expected, relation!.Karma);

        var selfFrames = await pk.DrainAsync();
        Assert.Contains(selfFrames, f => f.Opcode == NetOpcode.SystemMessage &&
            NetCodec.DecodeSystemMessage(f.Payload).Id == ZoneWorld.KarmaChangedMessageId);
        Assert.Single(UserInfos(selfFrames));
        Assert.Equal(expected, UserInfos(selfFrames)[0].Karma);
    }

    [Fact]
    public async Task Karma_zero_via_kill_reward_sends_single_user_info_and_white_char_info()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct, KarmaMobMap(), "karma");
        await using var _ = rig;
        var pk = await rig.JoinAsync(X, Y, Z);
        var watcher = await rig.JoinAsync(X + 300, Y, Z);
        await pk.DrainAsync();
        await watcher.DrainAsync();
        var mob = rig.World.FindNpcByTemplate(95000 + 99);
        Assert.NotNull(mob);

        var table = TestCatalogs.Game.Classes!.Experience;
        const int stableLevel = 40;
        pk.Entity.Level = stableLevel;
        pk.Entity.Exp = table.ExpToBeLevel(stableLevel);
        await pk.DrainAsync();

        long killExp = KillRewardFormula.CalculateExpAndSp(
            stableLevel, mob.Level, MobExp, MobSp, 500, 500).Exp;
        Assert.Equal(MobExp, killExp);
        double mod = KarmaLoss.ModifierForLevel(stableLevel);
        int karma = ZoneWorld.CalculateKarmaLost(10_000, killExp, mod);
        pk.Entity.Karma = karma;
        mob.DamageBy[pk.ObjectId] = 500;
        rig.World.ApplyQuestKillReward(pk.Entity, mob);

        Assert.Equal(0, pk.Entity.Karma);
        Assert.False(pk.Entity.PvpFlagged);

        var selfFrames = await pk.DrainAsync();
        var msg = selfFrames.Where(f => f.Opcode == NetOpcode.SystemMessage)
            .Select(f => NetCodec.DecodeSystemMessage(f.Payload))
            .Last(m => m.Id == ZoneWorld.KarmaChangedMessageId);
        Assert.Equal("0", msg.Params![0]);
        Assert.Single(UserInfos(selfFrames));

        var watcherFrames = await watcher.DrainAsync();
        Assert.Single(SpawnsOf(watcherFrames, pk));
        var spawn = SpawnsOf(watcherFrames, pk)[0];
        Assert.Equal(0, spawn.Karma);
        Assert.Equal(0, spawn.PvpFlag);
    }

    [Fact]
    public async Task Flagged_player_without_karma_death_sends_one_user_info_and_one_char_info()
    {
        var (rig, killer, victim, watcher) = await TrioAsync();
        await using var _ = rig;
        victim.Entity.PvpFlagged = true;
        victim.Entity.PvpFlagUntilMs = rig.NowMs + ZoneWorld.PvpNormalTimeMs;
        victim.Entity.Karma = 0;
        victim.Entity.CurHp = 1;
        await victim.DrainAsync();
        await watcher.DrainAsync();

        await FightUntilAsync(rig, killer, victim, () => victim.Entity.Dead);

        Assert.False(victim.Entity.PvpFlagged);
        var selfFrames = await victim.DrainAsync();
        var selfInfos = UserInfos(selfFrames);
        Assert.NotEmpty(selfInfos);
        Assert.Equal(0, selfInfos.Last().PvpFlag);

        var watcherFrames = await watcher.DrainAsync();
        var spawns = SpawnsOf(watcherFrames, victim);
        Assert.NotEmpty(spawns);
        Assert.Equal(0, spawns.Last().PvpFlag);
    }

    [Fact]
    public async Task Flagged_player_with_karma_death_clears_flag_and_updates_karma_packets()
    {
        var (rig, killer, victim, watcher) = await TrioAsync();
        await using var _ = rig;
        victim.Entity.PvpFlagged = true;
        victim.Entity.PvpFlagUntilMs = rig.NowMs + ZoneWorld.PvpNormalTimeMs;
        const int karmaBefore = 5000;
        victim.Entity.Karma = karmaBefore;
        victim.Entity.CurHp = 1;
        await victim.DrainAsync();
        await watcher.DrainAsync();

        await FightUntilAsync(rig, killer, victim, () => victim.Entity.Dead);

        Assert.False(victim.Entity.PvpFlagged);
        // Default rig levels skip death exp at Lucky ≤9; karma is unchanged while the flag still clears on death.
        Assert.Equal(karmaBefore, victim.Entity.Karma);

        var selfFrames = await victim.DrainAsync();
        Assert.Single(UserInfos(selfFrames));
        var self = UserInfos(selfFrames)[0];
        Assert.Equal(karmaBefore, self.Karma);
        Assert.Equal(0, self.PvpFlag);

        var watcherFrames = await watcher.DrainAsync();
        Assert.Single(SpawnsOf(watcherFrames, victim));
        var spawn = SpawnsOf(watcherFrames, victim)[0];
        Assert.Equal(karmaBefore, spawn.Karma);
        Assert.Equal(0, spawn.PvpFlag);
    }
}