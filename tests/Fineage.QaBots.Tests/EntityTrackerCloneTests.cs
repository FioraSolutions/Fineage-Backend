using Fineage.LoadTest.Bot;
using Fineage.Net.Contract;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class EntityTrackerCloneTests
{
    [Fact]
    public void Tracker_clone_reflects_kill_count_and_self_exp()
    {
        var log = new BotObservationLog(0);
        var at = DateTimeOffset.UtcNow;
        log.Record(
            NetOpcode.EntitySpawn,
            NetCodec.EncodeEntitySpawn(new EntitySpawnMsg
            {
                EntityValue = 6,
                EntityGeneration = 1,
                Kind = EntityKindNet.Player,
                IsSelf = true,
                MaxHp = 100,
                CurHp = 100
            }),
            at);
        log.Record(
            NetOpcode.UserInfo,
            NetCodec.EncodeUserInfo(new UserInfoNetMsg { EntityValue = 6, Exp = 1000, Sp = 50, Level = 10 }),
            at);
        log.Record(
            NetOpcode.EntityDie,
            NetCodec.EncodeEntityDie(new EntityDieMsg
            {
                EntityValue = 99,
                EntityGeneration = 1,
                KillerObjectId = 6
            }),
            at.AddMilliseconds(1));
        log.Record(
            NetOpcode.UserInfo,
            NetCodec.EncodeUserInfo(new UserInfoNetMsg { EntityValue = 6, Exp = 1029, Sp = 51, Level = 10 }),
            at.AddMilliseconds(2));

        var snap = log.Tracker;
        Assert.Equal(1, snap.KillsBySelf);
        Assert.Equal(1029, snap.SelfExp);
        Assert.Equal(51, snap.SelfSp);
    }
}