using System.Reflection;
using System.Text.RegularExpressions;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class ProtocolStateGateTests
{
    [Fact]
    public void Every_login_dispatcher_opcode_has_an_explicit_state_policy()
    {
        var dispatched = LoadDispatchedOpcodes(
            Path.Combine(RepoRoot(), "src/Fineage.Login/Net/NetLoginServer.Handle.cs"));
        var policy = LoginProtocolOpcodePolicy.Admissions.Keys.ToHashSet();
        AssertOpcodesCovered("Login", dispatched, policy);
    }

    [Fact]
    public void Every_zone_dispatcher_opcode_has_an_explicit_state_policy()
    {
        var dispatched = LoadDispatchedOpcodes(
            Path.Combine(RepoRoot(), "src/Fineage.Zone/Net/NetZoneServer.Handle.cs"));
        var policy = ZoneProtocolOpcodePolicy.Admissions.Keys.ToHashSet();
        AssertOpcodesCovered("Zone", dispatched, policy);
    }

    [Fact]
    public void Login_Auth_is_allowed_only_after_Hello_in_Connected_state()
    {
        var ctx = new ProtocolAdmissionContext(ProtocolSessionState.Connected, HelloCompleted: true);
        Assert.True(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Login, NetOpcode.Auth, in ctx, out _, out _));

        ctx = new ProtocolAdmissionContext(ProtocolSessionState.Connected, HelloCompleted: false);
        Assert.False(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Login, NetOpcode.Auth, in ctx, out var code, out _));
        Assert.Equal("protocol_state", code);

        ctx = new ProtocolAdmissionContext(ProtocolSessionState.Authenticated, HelloCompleted: true);
        Assert.False(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Login, NetOpcode.Auth, in ctx, out code, out _));
        Assert.Equal("protocol_state", code);
    }

    [Fact]
    public void Zone_EnterWorld_requires_CharacterSelected_and_in_world_opcodes_require_InWorld()
    {
        var ctx = new ProtocolAdmissionContext(ProtocolSessionState.Connected, HelloCompleted: true);
        Assert.False(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, NetOpcode.EnterWorld, in ctx, out var code, out _));
        Assert.Equal("protocol_state", code);

        ctx = new ProtocolAdmissionContext(ProtocolSessionState.CharacterSelected, HelloCompleted: true);
        Assert.True(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, NetOpcode.EnterWorld, in ctx, out _, out _));

        Assert.False(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, NetOpcode.MoveInput, in ctx, out code, out _));
        Assert.Equal("protocol_state", code);

        ctx = new ProtocolAdmissionContext(ProtocolSessionState.InWorld, HelloCompleted: true);
        Assert.True(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, NetOpcode.MoveInput, in ctx, out _, out _));
        Assert.True(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, NetOpcode.Appearing, in ctx, out _, out _));
    }

    [Fact]
    public void Zone_Ping_is_allowed_in_lobby_and_in_world()
    {
        var lobby = new ProtocolAdmissionContext(ProtocolSessionState.Authenticated, HelloCompleted: true);
        Assert.True(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, NetOpcode.Ping, in lobby, out _, out _));

        var selected = new ProtocolAdmissionContext(ProtocolSessionState.CharacterSelected, HelloCompleted: true);
        Assert.True(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, NetOpcode.Ping, in selected, out _, out _));

        var connected = new ProtocolAdmissionContext(ProtocolSessionState.Connected, HelloCompleted: true);
        Assert.False(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, NetOpcode.Ping, in connected, out var code, out _));
        Assert.Equal("protocol_state", code);
    }

    [Fact]
    public void Zone_Ping_is_allowed_before_auth_when_health_probe_is_negotiated()
    {
        var probe = new ProtocolAdmissionContext(
            ProtocolSessionState.Connected,
            HelloCompleted: true,
            ZoneHealthProbe: true);
        Assert.True(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, NetOpcode.Ping, in probe, out _, out _));
    }

    [Fact]
    public void Zone_health_probe_rejects_auth_and_other_opcodes_before_disconnect()
    {
        var probe = new ProtocolAdmissionContext(
            ProtocolSessionState.Connected,
            HelloCompleted: true,
            ZoneHealthProbe: true);
        Assert.False(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, NetOpcode.ZoneAuth, in probe, out var code, out _));
        Assert.Equal("health_probe_only", code);
    }

    [Fact]
    public void Unknown_opcode_is_not_admitted()
    {
        var ctx = new ProtocolAdmissionContext(ProtocolSessionState.InWorld, HelloCompleted: true);
        Assert.False(ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, 0x0FFE, in ctx, out var code, out var message));
        Assert.Equal("unknown_opcode", code);
        Assert.Contains("0x0FFE", message);
    }

    [Fact]
    public void Session_state_transitions_are_atomic()
    {
        var holder = new ProtocolSessionStateHolder();
        Assert.True(holder.TryTransition(ProtocolSessionState.Connected, ProtocolSessionState.Authenticated));
        Assert.Equal(ProtocolSessionState.Authenticated, holder.Current);
        Assert.False(holder.TryTransition(ProtocolSessionState.Connected, ProtocolSessionState.CharacterSelected));
        Assert.Equal(ProtocolSessionState.Authenticated, holder.Current);
        Assert.True(holder.TryTransition(ProtocolSessionState.Authenticated, ProtocolSessionState.CharacterSelected));
    }

    static void AssertOpcodesCovered(string endpoint, IReadOnlySet<ushort> dispatched, HashSet<ushort> policy)
    {
        var missing = dispatched.Where(op => !policy.Contains(op)).Select(NetOpcodeTable.Format).OrderBy(s => s).ToArray();
        Assert.True(missing.Length == 0, $"{endpoint} dispatcher opcodes missing from policy: {string.Join(", ", missing)}");

        var extra = policy.Where(op => !dispatched.Contains(op)).Select(NetOpcodeTable.Format).OrderBy(s => s).ToArray();
        Assert.True(extra.Length == 0, $"{endpoint} policy lists opcodes not dispatched: {string.Join(", ", extra)}");
    }

    static HashSet<ushort> LoadDispatchedOpcodes(string handlePath)
    {
        string text = File.ReadAllText(handlePath);
        var names = Regex.Matches(text, @"case NetOpcode\.(\w+):").Select(m => m.Groups[1].Value).Distinct().ToList();
        var fields = typeof(NetOpcode)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f is { IsLiteral: true, FieldType: var t } && t == typeof(ushort))
            .ToDictionary(f => f.Name, f => (ushort)f.GetRawConstantValue()!);

        var set = new HashSet<ushort>();
        foreach (string name in names)
        {
            Assert.True(fields.TryGetValue(name, out ushort value), $"NetOpcode.{name} is not a defined constant");
            set.Add(value);
        }

        return set;
    }

    static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir, "src", "Fineage.Net.Host")))
                return dir;
            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Could not locate repository root from test output directory.");
    }

}