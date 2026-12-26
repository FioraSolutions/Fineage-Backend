using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.Chat;
using Fineage.Zone.Persistence;
using Fineage.Zone.Punishment;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius CT0 Interlude chat gates: configurable shout/trade levels, party/clan/alliance membership,
/// equipped cursed weapon, and jail (issue #1463).
/// </summary>
[Trait("Category", "Integration")]
public sealed class NetChatRestrictionsTests
{
    static readonly DateTimeOffset T0 = new(2026, 11, 16, 0, 0, 0, TimeSpan.Zero);
    static CancellationToken Ct => CancellationToken.None;
    static readonly ZoneAdminPolicy KukAdmin = ZoneTestAdminPolicy.FromGrants(["KuK"]);

    static (NetTestKit Kit, NetBridgeRecorder Rec) Scene(ChatSettings? chat = null)
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, chatSettings: chat);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        return (kit, rec);
    }

    static SystemMessageMsg SysTo(NetBridgeRecorder rec, ZoneEntity who) =>
        Assert.IsType<SystemMessageMsg>(rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Single(a => ((IReadOnlyList<int>)a[0]!).Contains(who.ObjectId))[1]!);

    [Fact]
    public async Task Default_config_lets_level_1_use_shout_and_trade()
    {
        var (kit, rec) = Scene();
        var (s, speaker) = await kit.EnterAsync(level: 1);
        var (_, far) = await kit.EnterAsync(x: NetTestKit.ElfX + 6000, y: NetTestKit.ElfY, level: 1);

        rec.Calls.Clear();
        Assert.Null(await kit.World.TrySayAsync(s, "help", ChatProtocol.Shout, T0, Ct));
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutCreatureSay)));

        rec.Calls.Clear();
        Assert.Null(await kit.World.TrySayAsync(s, "WTS", ChatProtocol.Trade, T0.AddSeconds(2), Ct));
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutCreatureSay)));
        _ = far;
        _ = speaker;
    }

    [Fact]
    public async Task Configured_min_level_blocks_shout_and_trade()
    {
        var gates = new ChatSettings { ShoutMinLevel = 20, TradeMinLevel = 15 };
        var (kit, rec) = Scene(gates);
        var (low, lowEntity) = await kit.EnterAsync(level: 10);

        rec.Calls.Clear();
        Assert.Null(await kit.World.TrySayAsync(low, "nope", ChatProtocol.Shout, T0, Ct));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutCreatureSay)));
        Assert.Equal("Players can Shout after Lv. 20.", SysTo(rec, lowEntity).Text);

        rec.Calls.Clear();
        Assert.Null(await kit.World.TrySayAsync(low, "nope", ChatProtocol.Trade, T0.AddSeconds(2), Ct));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutCreatureSay)));
        Assert.Equal("Players can use Trade chat after Lv. 15.", SysTo(rec, lowEntity).Text);
    }

    [Fact]
    public async Task Party_clan_alliance_require_membership_with_mobius_refusal_text()
    {
        var (kit, rec) = Scene();
        var (s, speaker) = await kit.EnterAsync(level: 20);
        var (mate, mateEntity) = await kit.EnterAsync(x: 50_000, y: 0, level: 20);

        rec.Calls.Clear();
        Assert.Null(await kit.World.TrySayAsync(s, "solo", ChatProtocol.Party, T0, Ct));
        Assert.Equal("You are not in a party.", SysTo(rec, speaker).Text);

        rec.Calls.Clear();
        Assert.Null(await kit.World.TrySayAsync(s, "solo", ChatProtocol.Clan, T0.AddSeconds(2), Ct));
        Assert.Equal("You are not in a clan.", SysTo(rec, speaker).Text);

        rec.Calls.Clear();
        Assert.Null(await kit.World.TrySayAsync(s, "solo", ChatProtocol.Alliance, T0.AddSeconds(4), Ct));
        Assert.Equal("You are not in an alliance.", SysTo(rec, speaker).Text);

        kit.World.FormQuestParty(speaker, mateEntity);
        rec.Calls.Clear();
        Assert.Null(await kit.World.TrySayAsync(s, "go", ChatProtocol.Party, T0.AddSeconds(6), Ct));
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutCreatureSay)));

        Assert.Null(await kit.World.TryClanCreateAsync(s, new ClanCreateRequestMsg { Name = "Chatters" }, kit.Now, Ct));
        Assert.Null(await kit.World.TryClanInviteAsync(s, new ClanInviteRequestMsg { TargetObjectId = mateEntity.ObjectId }, kit.Now, Ct));
        Assert.Null(await kit.World.TryClanAnswerAsync(mate,
            new ClanAnswerJoinRequestMsg { RequestorObjectId = speaker.ObjectId, Response = 1 }, kit.Now, Ct));
        rec.Calls.Clear();
        Assert.Null(await kit.World.TrySayAsync(s, "clan", ChatProtocol.Clan, T0.AddSeconds(8), Ct));
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutCreatureSay)));
        _ = mate;
    }

    [Fact]
    public async Task Cursed_blade_in_inventory_only_does_not_block_shout_or_trade()
    {
        var (kit, rec) = Scene();
        var (s, speaker) = await kit.EnterAsync(level: 40);
        speaker.Inventory!.Add(OlympiadProtocol.Zariche, 1);
        Assert.False(kit.World.WieldsCursedWeapon(speaker));
        await kit.EnterAsync(x: NetTestKit.ElfX + 100, y: NetTestKit.ElfY, level: 40);

        rec.Calls.Clear();
        Assert.Null(await kit.World.TrySayAsync(s, "WTS", ChatProtocol.Trade, T0, Ct));
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutCreatureSay)));

        rec.Calls.Clear();
        Assert.Null(await kit.World.TrySayAsync(s, "help", ChatProtocol.Shout, T0.AddSeconds(2), Ct));
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutCreatureSay)));
    }

    [Fact]
    public async Task Equipped_cursed_weapon_blocks_shout_and_trade_with_system_message_2085()
    {
        var (kit, rec) = Scene();
        var (s, speaker) = await kit.EnterAsync(level: 76);
        speaker.Inventory!.Add(OlympiadProtocol.Zariche, 1);
        kit.World.RunOnWorldThread(() => kit.World.ActivateCursedWeapon(speaker, OlympiadProtocol.Zariche));
        Assert.True(kit.World.WieldsCursedWeapon(speaker));

        rec.Calls.Clear();
        DateTimeOffset now = T0;
        Assert.Null(await kit.World.TrySayAsync(s, "WTS blade", ChatProtocol.Trade, now, Ct));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutCreatureSay)));
        Assert.Equal(ChatProtocol.CursedWeaponShoutTradeBlocked, SysTo(rec, speaker).Id);
        Assert.Equal(
            "Shout and trade chatting cannot be used while possessing a cursed weapon.",
            SysTo(rec, speaker).Text);

        rec.Calls.Clear();
        Assert.Null(await kit.World.TrySayAsync(s, "help!", ChatProtocol.Shout, now.AddSeconds(2), Ct));
        Assert.Equal(ChatProtocol.CursedWeaponShoutTradeBlocked, SysTo(rec, speaker).Id);
    }

    [Fact]
    public async Task Jail_blocks_tell_shout_trade_and_hero_with_mobius_say2_message()
    {
        var manager = new PunishmentManager(
            new Fineage.Zone.Persistence.StoredPunishmentStore(WorldStateStore.FromDocuments()),
            JailZoneCatalog.LoadDefault(),
            GmAuditLog.ForStateDirectory(Path.Combine(Path.GetTempPath(), "fineage-chat-jail-" + Guid.NewGuid().ToString("N"))));
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, punishments: manager);
        var gm = await bench.EnterAsync(account: "KuK", name: "KuK");
        var target = await bench.EnterAsync(name: "Jailed", level: 40);
        var peer = await bench.EnterAsync(name: "Peer", level: 40);

        Assert.Null(await gm.BypassAsync(0, $"admin_jail {target.Player.Name} 30"));
        Assert.True(PlayerZoneChecks.IsPlayerJailed(bench.World, target.ObjectId));
        target.Player.Hero = true;

        DateTimeOffset now = bench.Now();
        foreach (int type in new[] { ChatProtocol.Tell, ChatProtocol.Shout, ChatProtocol.Trade, ChatProtocol.Hero })
        {
            bench.Rec.Calls.Clear();
            now = now.AddSeconds(2);
            Assert.Null(await bench.World.TrySayAsync(target.Session, "x", type, now, Ct, peer.Player.Name));
            Assert.Empty(bench.Rec.Of(nameof(IWorldEventPublisher.FanoutCreatureSay)));
            var msg = SysTo(bench.Rec, target.Player);
            Assert.Equal(ChatProtocol.JailOutsideChatText, msg.Text);
        }
    }

    [Fact]
    public async Task Jail_party_clan_chat_uses_chatting_prohibited()
    {
        var manager = new PunishmentManager(
            new Fineage.Zone.Persistence.StoredPunishmentStore(WorldStateStore.FromDocuments()),
            JailZoneCatalog.LoadDefault(),
            GmAuditLog.ForStateDirectory(Path.Combine(Path.GetTempPath(), "fineage-chat-jail2-" + Guid.NewGuid().ToString("N"))));
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, punishments: manager);
        var gm = await bench.EnterAsync(account: "KuK", name: "KuK");
        var target = await bench.EnterAsync(name: "Jailed", level: 40);
        var mate = await bench.EnterAsync(name: "Mate", level: 40);
        bench.World.FormQuestParty(target.Player, mate.Player);

        Assert.Null(await gm.BypassAsync(0, $"admin_jail {target.Player.Name} 30"));

        bench.Rec.Calls.Clear();
        Assert.Null(await bench.World.TrySayAsync(target.Session, "party", ChatProtocol.Party, bench.Now(), Ct));
        Assert.Equal(ChatProtocol.ChattingProhibited, SysTo(bench.Rec, target.Player).Id);
    }
}