using System.Net.Security;
using System.Net.Sockets;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Accounts;
using Fineage.Net.Contract;
using Fineage.Net.Client;
using Fineage.Net.Host;
using Fineage.Zone.Geo;
using Fineage.Zone.Interest;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;

namespace Fineage.Zone;

public static class ZoneAcceptance
{
    public static async Task RunAsync()
    {
        // Mint handoffs in-process via Fineage.Accounts — Zone must not reference Fineage.Login.
        var store = MemoryAccountStore.InMemory();
        var handoff = new ZoneTicketStore(store, ZoneIdentity.Resolve());
        var now = Fineage.Zone.Time.SystemZoneTime.Instance.UtcNow;
        var fighter = SeedHandoff(store, handoff, now, characterId: 1, "selftest", "HumanOne", HumanClasses.Fighter, HumanClasses.RaceHuman);
        var mystic = SeedHandoff(store, handoff, now, characterId: 2, "selftest2", "HumanTwo", HumanClasses.Mystic, HumanClasses.RaceHuman);

        var deployment = FineageEnvironment.Resolve();
        string? dataDir = GameData.FindDataDirectory(AppContext.BaseDirectory)
            ?? GameData.FindDataDirectory(Directory.GetCurrentDirectory());
        if (dataDir == null)
            throw new InvalidOperationException("data directory not found; cannot load admin allowlist");
        ZoneAdminPolicy adminPolicy = ZoneAdminPolicy.LoadFromEnvironment(deployment, dataDir, adminEnvText: "0");
        var world = new ZoneWorld(
            LoadTestCombatSettings.FromEnvironment(),
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy,
            aoi: new SingleCellAoi(),
            accounts: store,
            includeEnabledMaps: false,
            activeMapId: SpawnCatalog.SmokeMapId,
            geo: GeoEngine.Empty,
            ledgerJournal: new MemoryLedgerJournal());
        await using (var zone = ZoneHost.StartNet(handoff, world, store))
        {
            await PlayAsync(zone.Port, fighter.Account, fighter.Token, fighter.CharacterId, fighter.CharacterName)
                .ConfigureAwait(false);
            await PlayAsync(zone.Port, mystic.Account, mystic.Token, mystic.CharacterId, mystic.CharacterName)
                .ConfigureAwait(false);
        }
    }

    static HandoffTicket SeedHandoff(
        MemoryAccountStore store,
        IHandoffStore handoff,
        DateTimeOffset now,
        int characterId,
        string account,
        string name,
        int classId,
        int race)
    {
        if (store.TryAddAccount(account, "hash", "salt", 10_000, null) != AddAccountStatus.Created)
            throw new InvalidOperationException($"selftest account {account} could not be created");
        if (store.TryAddCharacter(
                account,
                name,
                classId,
                race,
                HumanClasses.SexMale,
                out var created,
                createdAt: now,
                now: now) != CreateCharacterStatus.Ok
            || created == null)
            throw new InvalidOperationException($"selftest character {name} could not be created");
        _ = characterId;
        return handoff.Issue(created, now);
    }

    public static void Write(TextWriter output) => output.WriteLine("selftest OK");

    static async Task PlayAsync(int port, string account, string token, int characterId, string name)
    {
        // Failed zone auth closes the TCP session (SEC-6); prove rejection on a throwaway connection, then play on a fresh one.
        await AssertBadHandoffRejectedAsync(port, account).ConfigureAwait(false);

        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port).ConfigureAwait(false);
        NetTlsSpkiPins pins = NetTlsSpkiPins.LoadFromConfigured();
        await using SslStream ssl = await NetTlsClient.ConnectAsync(
            client,
            targetHost: "localhost",
            pins,
            CancellationToken.None).ConfigureAwait(false);
        await using var conn = new NetClientConnection(client, ssl, inboxCapacity: 256);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Task read = conn.RunReadLoopAsync(cts.Token);
        try
        {
            var link = new NetLink(conn);

            await link.SendAsync(NetOpcode.Hello, NetCodec.EncodeHello(new HelloMsg { ClientName = "selftest" }));
            await link.ExpectAsync(NetOpcode.HelloAck, cts.Token);

            await link.SendAsync(NetOpcode.ZoneAuth, NetCodec.EncodeZoneAuth(new ZoneAuthMsg { Account = account, Token = token }));
            var auth = NetCodec.DecodeZoneAuthResult(await link.ExpectPayloadAsync(NetOpcode.ZoneAuthResult, cts.Token));
            Require(auth.Ok, $"handoff token must be accepted: {auth.Code} {auth.Message}");

            await link.SendAsync(NetOpcode.EnterWorld, NetCodec.EncodeEnterWorld(new EnterWorldMsg()));
            var order = new List<ushort>();
            UserInfoNetMsg? user = null;
            ItemListNetMsg? items = null;
            var npcs = new List<NpcSpawnNetMsg>();
            SystemMessageNetMsg? welcome = null;
            EntitySpawnMsg? spawned = null;

            // Net enter burst: self sheets, ShortCutInit, then the welcome line, then the knownlist spawns.
            // The knownlist has no end marker, so the burst closes once a quiet window passes after the welcome.
            using var burst = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
            while (true)
            {
                PacketEnvelope? envelope;
                try
                {
                    if (welcome != null)
                        burst.CancelAfter(TimeSpan.FromMilliseconds(350));
                    envelope = await link.NextAsync(burst.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (welcome != null && ex is OperationCanceledException)
                {
                    break;
                }
                order.Add(envelope.Opcode);
                switch (envelope.Opcode)
                {
                    case NetOpcode.UserInfo:
                        user = NetCodec.DecodeUserInfo(envelope.Payload);
                        break;
                    case NetOpcode.ItemList:
                        items = NetCodec.DecodeItemList(envelope.Payload);
                        break;
                    case NetOpcode.SkillList:
                        break;
                    case NetOpcode.EntitySpawn:
                        var spawn = NetCodec.DecodeEntitySpawn(envelope.Payload);
                        if (spawn.IsSelf)
                            spawned = spawn;
                        else if (spawn.Kind == EntityKindNet.Npc)
                            npcs.AddRange(Unpack(spawn));
                        break;
                    case NetOpcode.SystemMessage:
                        welcome ??= NetCodec.DecodeSystemMessage(envelope.Payload);
                        break;
                }
            }

            Require(user != null && items != null && spawned != null, "enter burst must carry UserInfo, ItemList and the self spawn");
            Require(order.IndexOf(NetOpcode.UserInfo) < order.IndexOf(NetOpcode.ItemList), "UserInfo precedes ItemList");
            Require(order.IndexOf(NetOpcode.ItemList) < order.IndexOf(NetOpcode.SkillList), "ItemList precedes SkillList");
            var self = spawned!;
            var selfUser = user!;
            Require(self.Name == name && selfUser.Name == name, $"self mismatch spawn={self.Name} user={selfUser.Name}");
            Require(selfUser.X == self.X && selfUser.Y == self.Y && selfUser.Z == self.Z, "UserInfo position must match the spawn");
            Require(npcs.Count > 0, "enter must stream the visible NPCs");
            Require(npcs.Any(n => string.Equals(n.Name, "Gremlin", StringComparison.OrdinalIgnoreCase)),
                "enter knownlist must include a Gremlin (#138 smoke)");
            Require(welcome!.Id == 1 && welcome.Params.Length == 1 && welcome.Params[0] == name,
                $"welcome id={welcome.Id} text={welcome.Text}");

            // Official Interlude create weapons: Squire's Sword, Apprentice's Wand,
            // Training Gloves (orc), Guild Member's Club (dwarf).
            int[] starterWeapons = [2369, 6, 2368, 2370];
            var weapon = items!.Items.FirstOrDefault(item => starterWeapons.Contains(item.ItemId) && item.EquippedSlot == 7);
            Require(weapon != null, "starter weapon must be equipped in the right hand");
            int weaponId = weapon!.ItemId;
            Require(selfUser.Paperdoll.Length == InventoryMessages.PaperdollSlotCount && selfUser.Paperdoll[7].ItemId == weaponId,
                "UserInfo paperdoll must show the equipped weapon");

            var nearest = TalkingIsland.Gremlins[0];
            int destX = nearest.X, destY = nearest.Y, destZ = nearest.Z;
            if (!MoveLimits.WithinStep(self.X, self.Y, destX, destY))
            {
                destX = self.X + 10;
                destY = self.Y;
                destZ = self.Z;
            }

            await link.SendAsync(NetOpcode.MoveInput, NetCodec.EncodeMoveInput(new MoveInputMsg
            {
                DestX = destX,
                DestY = destY,
                DestZ = destZ
            }));
            // Gremlins random-walk on the same opcode. The first MoveState in the inbox is often theirs.
            MoveStateMsg ack;
            while (true)
            {
                ack = NetCodec.DecodeMoveState((await link.ExpectNextAsync(NetOpcode.MoveState, cts.Token).ConfigureAwait(false)).Payload);
                if (ack.EntityValue == self.EntityValue)
                    break;
            }
            Require(ack.DestX == destX && ack.DestY == destY,
                $"move ack mismatch want={destX},{destY} got={ack.DestX},{ack.DestY}");
        }
        finally
        {
            try { await cts.CancelAsync(); } catch { /* ignore */ }
            try { await read.ConfigureAwait(false); } catch { /* shutdown */ }
        }
    }

    static async Task AssertBadHandoffRejectedAsync(int port, string account)
    {
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port).ConfigureAwait(false);
        NetTlsSpkiPins pins = NetTlsSpkiPins.LoadFromConfigured();
        await using SslStream ssl = await NetTlsClient.ConnectAsync(
            client,
            targetHost: "localhost",
            pins,
            CancellationToken.None).ConfigureAwait(false);
        await using var conn = new NetClientConnection(client, ssl, inboxCapacity: 256);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Task read = conn.RunReadLoopAsync(cts.Token);
        try
        {
            var link = new NetLink(conn);
            await link.SendAsync(NetOpcode.Hello, NetCodec.EncodeHello(new HelloMsg { ClientName = "selftest" }));
            await link.ExpectAsync(NetOpcode.HelloAck, cts.Token);
            await link.SendAsync(
                NetOpcode.ZoneAuth,
                NetCodec.EncodeZoneAuth(new ZoneAuthMsg { Account = account, Token = "not-a-token" }));
            var rejected = NetCodec.DecodeZoneAuthResult(
                await link.ExpectPayloadAsync(NetOpcode.ZoneAuthResult, cts.Token).ConfigureAwait(false));
            Require(!rejected.Ok, "a bad token must not authenticate");
        }
        finally
        {
            try { await cts.CancelAsync(); } catch { /* ignore */ }
            try { await read.ConfigureAwait(false); } catch { /* shutdown */ }
        }
    }

    /// <summary>A single spawn envelope carries one entity; NPC batches are only a test-side convenience.</summary>
    static IEnumerable<NpcSpawnNetMsg> Unpack(EntitySpawnMsg spawn)
    {
        yield return new NpcSpawnNetMsg
        {
            EntityValue = spawn.EntityValue,
            Name = spawn.Name,
            X = spawn.X,
            Y = spawn.Y,
            Z = spawn.Z
        };
    }

    static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    sealed class NpcSpawnNetMsg
    {
        public ulong EntityValue { get; init; }
        public string Name { get; init; } = "";
        public int X { get; init; }
        public int Y { get; init; }
        public int Z { get; init; }
    }

    /// <summary>Request/response client with a monotonic sequence.</summary>
    sealed class NetLink(NetClientConnection conn)
    {
        uint _sequence;

        public Task SendAsync(ushort opcode, byte[] payload) =>
            conn.SendAsync(opcode, payload, unchecked(++_sequence), CancellationToken.None);

        public async Task<PacketEnvelope> NextAsync(CancellationToken ct = default) =>
            await conn.Inbox.ReadAsync(ct).ConfigureAwait(false);

        public async Task<PacketEnvelope> ExpectAsync(ushort expected, CancellationToken ct = default)
        {
            PacketEnvelope envelope = await NextAsync(ct).ConfigureAwait(false);
            Require(envelope.Opcode == expected,
                $"expected opcode 0x{expected:X4}, got 0x{envelope.Opcode:X4}");
            return envelope;
        }

        /// <summary>
        /// Waits for <paramref name="expected"/>, skipping unrelated fanout. The server pushes presence and
        /// status frames that have nothing to do with the request being asserted, and their timing is load
        /// dependent, so a strict next-frame match turns those into flakes.
        /// </summary>
        public async Task<PacketEnvelope> ExpectNextAsync(ushort expected, CancellationToken ct = default)
        {
            while (true)
            {
                PacketEnvelope envelope = await NextAsync(ct).ConfigureAwait(false);
                if (envelope.Opcode == expected)
                    return envelope;

                // Decode only a real Reject. The message argument of Require would run for every skipped
                // fanout frame, and those payloads are not reject text.
                if (envelope.Opcode == NetOpcode.Reject)
                {
                    string code = NetCodec.DecodeReject(envelope.Payload).Code;
                    Require(false, $"unexpected reject while waiting for 0x{expected:X4}: {code}");
                }
            }
        }

        public async Task<byte[]> ExpectPayloadAsync(ushort expected, CancellationToken ct = default) =>
            (await ExpectAsync(expected, ct).ConfigureAwait(false)).Payload;

        public async Task<string> ExpectCodeAsync(ushort expected) =>
            NetCodec.DecodeReject((await ExpectPayloadAsync(expected).ConfigureAwait(false))).Code;
    }
}
