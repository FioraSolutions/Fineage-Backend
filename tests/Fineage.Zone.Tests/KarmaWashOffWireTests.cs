using Fineage.Game;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.World;
using Fineage.Testing;
using Xunit;

namespace Fineage.Zone.Tests;

[Trait("Category", "Integration")]
[Collection(nameof(NetLoopbackWireCollection))]
public sealed class KarmaWashOffWireTests
{
    const int X = 49000, Y = 50000, Z = -3000;

    static CancellationToken Ct => CancellationToken.None;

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
        ZoneWorld.CalculateKarmaLost(
            karma,
            exp,
            level,
            KarmaLossCatalog.MobiusCt0Interlude.ModifierForLevel(level),
            1f);

    [Fact]
    public async Task Partial_karma_loss_updates_relation_and_message_without_entity_spawn()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var pk = await rig.JoinAsync(X, Y, Z);
        var watcher = await rig.JoinAsync(X + 300, Y, Z);
        await pk.DrainAsync();
        await watcher.DrainAsync();

        var table = TestCatalogs.Game.Classes!.Experience;
        const int stableLevel = 40;
        pk.Entity.Level = stableLevel;
        pk.Entity.Exp = table.ExpToBeLevel(stableLevel);
        await pk.DrainAsync();

        pk.Entity.Karma = 500;
        const long gain = 800;
        rig.World.ApplyQuestExp(pk.Entity, gain, 0);
        int expected = 500 - Lost(500, gain, pk.Entity.Level);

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
    public async Task Karma_zero_sends_message_1282_with_zero_single_user_info_and_white_name_without_pvp_flag()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var pk = await rig.JoinAsync(X, Y, Z);
        var watcher = await rig.JoinAsync(X + 300, Y, Z);
        await pk.DrainAsync();
        await watcher.DrainAsync();

        var table = TestCatalogs.Game.Classes!.Experience;
        const int stableLevel = 40;
        pk.Entity.Level = stableLevel;
        pk.Entity.Exp = table.ExpToBeLevel(stableLevel);
        await pk.DrainAsync();

        const long gain = 1200;
        double mod = KarmaLossCatalog.MobiusCt0Interlude.ModifierForLevel(stableLevel);
        int karma = ZoneWorld.CalculateKarmaLost(10_000, gain, stableLevel, mod, 1f);
        pk.Entity.Karma = karma;
        rig.World.ApplyQuestExp(pk.Entity, gain, 0);

        Assert.Equal(0, pk.Entity.Karma);
        Assert.False(pk.Entity.PvpFlagged);

        var selfFrames = await pk.DrainAsync();
        var msg = selfFrames.Where(f => f.Opcode == NetOpcode.SystemMessage)
            .Select(f => NetCodec.DecodeSystemMessage(f.Payload))
            .Last(m => m.Id == ZoneWorld.KarmaChangedMessageId);
        Assert.Equal("0", msg.Params![0]);
        Assert.Single(UserInfos(selfFrames));

        var watcherFrames = await watcher.DrainAsync();
        var spawn = SpawnsOf(watcherFrames, pk).Last();
        Assert.Equal(0, spawn.Karma);
        Assert.Equal(0, spawn.PvpFlag);
    }
}