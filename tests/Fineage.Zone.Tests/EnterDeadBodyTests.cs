using Fineage.Accounts;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1991: a character that was killed and logged out came back standing at full bars. Mobius <c>EnterWorld</c> sets
/// <c>isDead</c> when the restored HP is under 0.5 and then sends <c>Die</c> — the corpse spawn plus that frame are
/// what keep the death on the next login.
/// </summary>
[Trait("Category", "Integration")]
public sealed class EnterDeadBodyTests
{
    /// <summary>
    /// Login through the real path: the character is created and entered, then killed and logged out, which is what
    /// writes hp = 0 to the store. Relogging re-reads exactly that row.
    /// </summary>
    static async Task<(NetTestKit Kit, NetTestKit.Character Who)> CharacterWhoLoggedOutDead()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var who = kit.Create();
        var (session, entity) = await kit.EnterAsync(who);
        Assert.Null(await kit.World.TryAdminKillPlayerAsync(session, CancellationToken.None));
        Assert.True(entity.Dead);
        await kit.World.LeaveAsync(session, CancellationToken.None);
        Assert.Equal(0, kit.Store.FindById(who.Account, who.CharacterId)!.Hp);
        return (kit, who);
    }

    [Fact]
    public async Task Entering_with_stored_zero_hp_inserts_a_corpse_that_does_not_regenerate()
    {
        var (kit, who) = await CharacterWhoLoggedOutDead();

        var (_, back) = await kit.EnterAsync(who);

        Assert.True(back.Dead);
        Assert.Equal(0, back.CurHp);
        Assert.False(back.Running);

        // Regen is gated on the dead flag (Mobius PlayerStatus.doRegeneration), so the corpse must not heal itself.
        kit.Now = kit.Now.AddMinutes(1);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.Equal(0, back.CurHp);
    }

    [Fact]
    public async Task Entering_with_stored_zero_hp_sends_the_die_frame_after_the_enter_frames()
    {
        var (kit, who) = await CharacterWhoLoggedOutDead();
        var (session, back) = await kit.EnterAsync(who);
        var self = EntityId.FromObjectId(back.ObjectId, 1);
        var handler = Handler(kit);

        var frames = EnterEncoder.EncodeAndDispatch(handler.CommitEnterSnapshot(session, self, back));
        // Frame 0 is the entrant's own spawn; every other self spawn after it is a knownlist creature.
        Assert.Equal(NetOpcode.EntitySpawn, frames[0].Opcode);
        var die = Assert.Single(frames, f => f.Opcode == NetOpcode.EntityDie);
        var dieIndex = frames.IndexOf(die);
        Assert.True(dieIndex > 0, "Die must follow the spawn it corrects");

        var decoded = NetCodec.DecodeEntityDie(die.Payload);
        Assert.Equal(self.Value, decoded.EntityValue);
        Assert.Equal((uint)self.Generation, decoded.EntityGeneration);
        Assert.Equal(0, decoded.KillerObjectId);

        // The spawn itself already says corpse, so a peer that never gets the Die frame still sees a body on the floor.
        Assert.True(NetCodec.DecodeEntitySpawn(frames[0].Payload).Dead);
    }

    [Fact]
    public async Task Entering_alive_sends_no_die_frame()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, alive) = await kit.EnterAsync();
        var self = EntityId.FromObjectId(alive.ObjectId, 1);

        var frames = EnterEncoder.EncodeAndDispatch(Handler(kit).CommitEnterSnapshot(session, self, alive));

        Assert.DoesNotContain(frames, f => f.Opcode == NetOpcode.EntityDie);
        Assert.False(NetCodec.DecodeEntitySpawn(frames[0].Payload).Dead);
    }

    [Fact]
    public async Task Corpse_is_spawned_dead_to_peers_already_in_the_world()
    {
        var (kit, who) = await CharacterWhoLoggedOutDead();
        var (_, witness) = await kit.EnterAsync();
        var (session, back) = await kit.EnterAsync(who);
        var self = EntityId.FromObjectId(back.ObjectId, 1);

        var frames = EnterEncoder.EncodeAndDispatch(Handler(kit).CommitEnterSnapshot(session, self, back));

        var peerSpawn = Assert.Single(frames, f => f.PeerObjectId == witness.ObjectId && f.Opcode == NetOpcode.EntitySpawn);
        Assert.True(NetCodec.DecodeEntitySpawn(peerSpawn.Payload).Dead);
        Assert.DoesNotContain(frames, f => f.PeerObjectId == witness.ObjectId && f.Opcode == NetOpcode.EntityDie);
    }

    static SessionLifecyclePacketHandler Handler(NetTestKit kit)
    {
        var handoff = ZoneHandoffTestKit.HandoffStore(kit.Store, kit.World);
        var lobby = ZoneCharacterLobby.Create(kit.World, kit.Store, handoff, TimeProvider.System);
        return new SessionLifecyclePacketHandler(
        handoff,
        kit.Store,
        lobby,
        kit.World,
        new EntityIdMap(),
        new NetPresenceHub(),
        () => kit.Now,
        _ => 0,
        (_, _, _, _) => Task.CompletedTask,
        _ => 0,
        ZoneTestAuth.Policy(),
        WorldStatePunishments.Gate(kit.Store));
    }
}
