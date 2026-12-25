using Fineage.Net.Contract;
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Net.Tests;

/// <summary>SEC-9 security review regression tests (#1342).</summary>
public sealed class ProtocolStateGateSecurityTests
{
    [Fact]
    public void ZoneAuth_is_allowed_after_Hello_in_Connected_Authenticated_and_CharacterSelected()
    {
        var afterHello = new ProtocolAdmissionContext(ProtocolSessionState.Connected, HelloCompleted: true);
        Assert.True(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, NetOpcode.ZoneAuth, in afterHello, out _, out _));

        var beforeHello = new ProtocolAdmissionContext(ProtocolSessionState.Connected, HelloCompleted: false);
        Assert.False(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, NetOpcode.ZoneAuth, in beforeHello, out var code, out _));
        Assert.Equal("protocol_state", code);

        var authenticated = new ProtocolAdmissionContext(ProtocolSessionState.Authenticated, HelloCompleted: true);
        Assert.True(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, NetOpcode.ZoneAuth, in authenticated, out _, out _));

        var selected = new ProtocolAdmissionContext(ProtocolSessionState.CharacterSelected, HelloCompleted: true);
        Assert.True(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, NetOpcode.ZoneAuth, in selected, out _, out _));
    }

    [Theory]
    [InlineData(ProtocolSessionState.EnteringWorld)]
    [InlineData(ProtocolSessionState.LeavingWorld)]
    public void In_world_opcodes_are_blocked_while_enter_or_restart_transitions(ProtocolSessionState state)
    {
        var ctx = new ProtocolAdmissionContext(state, HelloCompleted: true);
        Assert.False(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, NetOpcode.MoveInput, in ctx, out var code, out _));
        Assert.Equal("protocol_state", code);
        Assert.False(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, NetOpcode.RequestRestart, in ctx, out code, out _));
        Assert.Equal("protocol_state", code);
    }

    [Fact]
    public void Opcode_state_matrix_matches_explicit_policies_for_zone_lifecycle()
    {
        var cases = new (ushort Opcode, ProtocolSessionState State, bool Hello, bool Allowed)[]
        {
            (NetOpcode.Hello, ProtocolSessionState.Connected, false, true),
            (NetOpcode.Hello, ProtocolSessionState.Connected, true, false),
            (NetOpcode.ZoneAuth, ProtocolSessionState.Connected, true, true),
            (NetOpcode.ZoneAuth, ProtocolSessionState.Authenticated, true, true),
            (NetOpcode.ZoneAuth, ProtocolSessionState.CharacterSelected, true, true),
            (NetOpcode.ListCharacters, ProtocolSessionState.Connected, true, false),
            (NetOpcode.ListCharacters, ProtocolSessionState.Authenticated, true, true),
            (NetOpcode.SelectCharacter, ProtocolSessionState.Authenticated, true, true),
            (NetOpcode.SelectCharacter, ProtocolSessionState.CharacterSelected, true, true),
            (NetOpcode.EnterWorld, ProtocolSessionState.CharacterSelected, true, true),
            (NetOpcode.EnterWorld, ProtocolSessionState.Connected, true, false),
            (NetOpcode.RequestRestart, ProtocolSessionState.InWorld, true, true),
            (NetOpcode.RequestRestart, ProtocolSessionState.CharacterSelected, true, false),
            (NetOpcode.MoveInput, ProtocolSessionState.InWorld, true, true),
            (NetOpcode.MoveInput, ProtocolSessionState.EnteringWorld, true, false),
        };

        foreach (var (opcode, state, hello, allowed) in cases)
        {
            var ctx = new ProtocolAdmissionContext(state, hello);
            bool admit = ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, opcode, in ctx, out _, out _);
            Assert.Equal(allowed, admit);
        }
    }

    [Fact]
    public void TryTransition_is_exclusive_under_parallel_callers()
    {
        var holder = new ProtocolSessionStateHolder();
        int winners = 0;
        Parallel.For(
            0,
            128,
            _ =>
            {
                if (holder.TryTransition(ProtocolSessionState.Connected, ProtocolSessionState.Authenticated))
                    Interlocked.Increment(ref winners);
            });

        Assert.Equal(1, winners);
        Assert.Equal(ProtocolSessionState.Authenticated, holder.Current);
    }

    [Fact]
    public void HelloCompleted_is_observed_atomically_with_state()
    {
        var holder = new ProtocolSessionStateHolder();
        holder.MarkHelloCompleted();
        Assert.True(holder.TryTransition(ProtocolSessionState.Connected, ProtocolSessionState.CharacterSelected));
        ProtocolSessionSnapshot snap = holder.Snapshot();
        Assert.Equal(ProtocolSessionState.CharacterSelected, snap.State);
        Assert.True(snap.HelloCompleted);
    }
}