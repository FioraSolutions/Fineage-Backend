using Fineage.LoadTest.Bot;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class SelfDeathCounterTests
{
    [Fact]
    public void Mob_death_does_not_increment_self_death_counter()
    {
        var log = new BotObservationLog(0);
        ulong self = 0x1000;
        SeedSelf(log, self);
        log.Record(
            NetOpcode.EntityDie,
            NetCodec.EncodeEntityDie(new EntityDieMsg
            {
                EntityValue = 9999,
                EntityGeneration = 1,
                KillerObjectId = (int)self,
            }),
            DateTimeOffset.UtcNow);

        Assert.Equal(1, log.Tracker.DeathsSeen);
        Assert.Equal(0, log.Tracker.SelfDeaths);
        Assert.Equal(1, log.Tracker.KillsBySelf);
    }

    [Fact]
    public void Self_death_increments_only_self_death_counter()
    {
        var log = new BotObservationLog(0);
        ulong self = 0x1000;
        SeedSelf(log, self);
        log.Record(
            NetOpcode.EntityDie,
            NetCodec.EncodeEntityDie(new EntityDieMsg
            {
                EntityValue = self,
                EntityGeneration = 1,
                KillerObjectId = 42,
            }),
            DateTimeOffset.UtcNow);

        Assert.Equal(1, log.Tracker.DeathsSeen);
        Assert.Equal(1, log.Tracker.SelfDeaths);
        Assert.Equal(0, log.Tracker.KillsBySelf);
    }

    static void SeedSelf(BotObservationLog log, ulong self) =>
        log.Record(
            NetOpcode.EntitySpawn,
            NetCodec.EncodeEntitySpawn(new EntitySpawnMsg
            {
                EntityValue = self,
                EntityGeneration = 1,
                IsSelf = true,
                Kind = EntityKindNet.Player,
                MaxHp = 100,
                CurHp = 100,
            }),
            DateTimeOffset.UtcNow);
}