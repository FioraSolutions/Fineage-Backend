using Fineage.Accounts;
using Fineage.Net.Contract;
using Fineage.Zone.Combat;
using Fineage.Zone.Net;
using Fineage.Zone.Npcs;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius NPC cast speed: <c>baseMAtkSpd</c> 333 through <c>FuncMAtkSpeed</c> (WIT bonus), sent on EntitySpawn / NpcInfo.
/// </summary>
public sealed class NpcCastSpeedTests
{
    static readonly NpcCatalog Catalog = NpcCatalog.LoadDefault();

    [Fact]
    public void Gremlin_template_folded_cast_speed_matches_mobius_wit_20()
    {
        var gremlin = Catalog.Get(20001);
        Assert.Equal(ZoneCombat.DefaultNpcCastSpd, gremlin.CastSpeed);
    }

    [Fact]
    public void Merchant_template_carries_non_zero_cast_speed()
    {
        var silvia = Catalog.Get(30003);
        Assert.Equal(ZoneCombat.DefaultNpcCastSpd, silvia.CastSpeed);
    }

    [Fact]
    public void Npc_presence_spawn_serializes_mAtkSpd_on_EntitySpawn()
    {
        var entity = new ZoneEntity
        {
            ObjectId = 60474,
            Kind = ZoneEntityKind.Npc,
            Name = "Gremlin",
            NpcId = 20001,
            MaxHp = 100,
            CurHp = 100,
            PAtkSpd = Catalog.Get(20001).AttackSpeed,
            MAtkSpd = Catalog.Get(20001).CastSpeed
        };
        var spawn = NetEnterWorldProjector.BuildNpcSpawn(entity, new EntityId(60474, 1));
        Assert.Equal(ZoneCombat.DefaultNpcCastSpd, spawn.MAtkSpd);

        var roundTrip = NetCodec.DecodeEntitySpawn(NetCodec.EncodeEntitySpawn(spawn));
        Assert.Equal(ZoneCombat.DefaultNpcCastSpd, roundTrip.MAtkSpd);
    }

    [Fact]
    public void CaptureNpcPresence_falls_back_to_default_when_entity_cast_speed_unset()
    {
        var entity = new ZoneEntity
        {
            ObjectId = 1,
            Kind = ZoneEntityKind.Npc,
            Name = "Door",
            NpcId = 0,
            MaxHp = 1,
            CurHp = 1
        };
        var capture = NetEnterWorldProjector.CaptureNpcPresence(entity, new EntityId(1, 0));
        Assert.Equal(ZoneCombat.DefaultNpcCastSpd, capture.MAtkSpd);
    }
}