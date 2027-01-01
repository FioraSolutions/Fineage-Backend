using Fineage.Accounts;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.Chat;
using Fineage.Zone.World;
using NetHelloAck = Fineage.Net.Contract.HelloAckMsg;

namespace Fineage.Zone.Net;

sealed partial class SessionLifecyclePacketHandler
{
    public async Task OnEnterAsync(
        NetConnection conn, ZoneSession zoneSession, EntityId self, PacketEnvelope envelope, CancellationToken ct)
    {
        ZoneEnterFailure.Clear(zoneSession);
        RequireHello(conn);
        if (!conn.SessionState.TryTransition(ProtocolSessionState.CharacterSelected, ProtocolSessionState.EnteringWorld))
        {
            await ProtocolSessionViolation.RejectAndDisconnectAsync(
                conn,
                _reject,
                "protocol_state",
                "Enter world is not allowed in the current session state.",
                ct).ConfigureAwait(false);
            return;
        }

        var enter = NetCodec.DecodeEnterWorld(envelope.Payload);
        _world.ApplyPlayerLanguage(zoneSession, enter.Language);

        var snapshot = await _world.EnterWithSnapshotAsync(
                zoneSession,
                entity => CommitEnter(zoneSession, self, entity),
                ct,
                projectOffTick: entity => ProjectSelf(zoneSession, self, entity))
            .ConfigureAwait(false);
        if (snapshot == null || !zoneSession.InWorld)
        {
            if (snapshot != null && !zoneSession.InWorld
                && zoneSession.EnterFailureKind == EnterFailureKind.None)
            {
                ZoneEnterFailure.SetOwnershipLost(
                    zoneSession,
                    $"enter completed projection but character {zoneSession.ObjectId} is no longer in world");
            }

            await HandleEnterRefusedAsync(conn, zoneSession, ct).ConfigureAwait(false);
            return;
        }

        zoneSession.AwaitClientAppearingAfterTeleport = true;

        if (!conn.SessionState.TryTransition(ProtocolSessionState.EnteringWorld, ProtocolSessionState.InWorld))
        {
            await ProtocolSessionViolation.RejectAndDisconnectAsync(
                conn,
                _reject,
                "protocol_state",
                "Enter world completed in an unexpected session state.",
                ct).ConfigureAwait(false);
            return;
        }

        var burst = await EnterEncoder.EncodeAndDispatchAsync(snapshot, ct).ConfigureAwait(false);

        Console.WriteLine($"[ZONE] enter ok account={zoneSession.Account} char={zoneSession.ObjectId} name={zoneSession.Name} obj={zoneSession.ObjectId}");
        await NetFrame.SendAsync(conn, _presence, burst, ct).ConfigureAwait(false);
        // Quest marks and journal effects fan out through the world, so they follow the burst instead of overtaking it.
        await _world.OnSimulationAsync(zoneSession, "enter-tutorial", () =>
        {
            _world.NetEnterWorldTutorial(zoneSession);
            return 0;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Self frames from a player that is not in the world yet. Runs off the simulation thread.
    /// UserInfo is built from the entity, not from a directory lookup.
    /// </summary>
    void ProjectSelf(ZoneSession zoneSession, EntityId self, ZoneEntity entity, bool dangerArea = false)
    {
        if (entity.WireGeneration == 0)
        {
            if (self.Generation == 0)
                throw new InvalidOperationException(
                    $"enter object={entity.ObjectId} has no wire generation (zone auth BeginLife missing)");
            entity.WireGeneration = self.Generation;
        }

        using var _ = EnterMetrics.MeasureSelfProjection();
        _world.SyncEnterStrifeGearSkills(entity);
        long nowMs = _clock().ToUnixTimeMilliseconds();
        int pAtkSpd = _playerSpawnPAtkSpd(entity);
        int mAtkSpd = _playerSpawnMAtkSpd(entity);
        var packets = NetEnterWorldProjector.FromEntityCore(entity, self, nowMs, pAtkSpd, mAtkSpd);
        var selfSlots = new List<EnterSelfSlot>();
        if (_world.TryBuildEnterPledgeSkillList(zoneSession, out var pledgeSkills))
            selfSlots.Add(new EnterSelfSlot(NetOpcode.PledgeSkillList, pledgeSkills));
        selfSlots.AddRange(
        [
            new EnterSelfSlot(NetOpcode.EntitySpawn, packets.Spawn),
            new EnterSelfSlot(NetOpcode.PlayerStats, packets.Stats),
            new EnterSelfSlot(NetOpcode.ClientSetTime, _world.BuildClientSetTimeNet(nowMs)),
            new EnterSelfSlot(NetOpcode.UserInfo, _world.BuildUserInfo(entity)),
            new EnterSelfSlot(NetOpcode.FriendList, _world.BuildEnterFriendListNet(zoneSession, entity))
        ]);
        var items = zoneSession.PendingEnterSelfPrepare?.Items;
        selfSlots.Add(items != null
            ? new EnterSelfSlot(NetOpcode.ItemList, items)
            : new EnterSelfSlot(NetOpcode.ItemList, entity.Inventory!));
        selfSlots.Add(new EnterSelfSlot(NetOpcode.SkillList, EnterSkillCapture.From(entity, nowMs)));
        selfSlots.Add(new EnterSelfSlot(NetOpcode.ShortCutInit, _world.BuildShortcutInit(entity)));
        foreach (var macroPacket in BuildEnterMacroList(entity))
            selfSlots.Add(new EnterSelfSlot(NetOpcode.MacroList, macroPacket));
        selfSlots.Add(new EnterSelfSlot(NetOpcode.ExStorageMaxCount, _world.BuildEnterExStorageMaxCount(entity)));
        if (_world.TryBuildPlayerActionStateNet(entity, out var actionState))
            selfSlots.Add(new EnterSelfSlot(NetOpcode.PlayerActionState, actionState));
        if (_world.TryBuildNetAbnormalStatus(entity, out var abnormals))
            selfSlots.Add(new EnterSelfSlot(NetOpcode.AbnormalStatusUpdate, abnormals));
        if (entity.Inventory != null)
            selfSlots.Add(new EnterSelfSlot(NetOpcode.EtcStatusUpdate, ZoneWorld.EtcStatusOf(entity, dangerArea)));
        selfSlots.Add(new EnterSelfSlot(NetOpcode.QuestList, _world.NetQuestList(entity)));
        if (_world.TryBuildNetClanSnapshot(zoneSession, out var clanStatus, out var clanMembers))
        {
            selfSlots.Add(new EnterSelfSlot(NetOpcode.PledgeStatus, clanStatus));
            selfSlots.Add(new EnterSelfSlot(NetOpcode.PledgeMemberList, clanMembers));
        }

        var welcome = _world.Localize(zoneSession, SayRules.Welcome(zoneSession.Name));
        selfSlots.Add(new EnterSelfSlot(NetOpcode.SystemMessage, new SystemMessageNetMsg
        {
            Id = welcome.Id,
            Text = welcome.Text,
            Params = welcome.Params ?? []
        }));
        AddEnterDeadFrame(entity, selfSlots, self);

        zoneSession.PendingEnterProjection = new EnterProjection
        {
            Slots = selfSlots,
            Remote = NetEnterWorldProjector.BuildRemoteSpawn(entity, self, pAtkSpd, mAtkSpd),
            Body = BodyFingerprint.Of(entity, dangerArea, _world.EnterFriendCount(zoneSession, entity))
        };
    }

    /// <summary>
    /// Mobius <c>EnterWorld</c>: <c>if (player.isAlikeDead()) player.sendPacket(new Die(player))</c>, sent after the
    /// enter frames and before anything else. The entrant is spawned as a corpse (see
    /// <c>ZoneWorld.EnterDeadBody</c>), and this frame is what opens the restart window on its client. Restart
    /// buttons are the siege ones Mobius writes for a dead player, so they go on the same frame.
    /// </summary>
    void AddEnterDeadFrame(ZoneEntity entity, List<EnterSelfSlot> selfSlots, EntityId self)
    {
        if (!entity.Dead)
            return;
        selfSlots.Add(new EnterSelfSlot(NetOpcode.EntityDie, new EntityDieMsg
        {
            EntityValue = self.Value,
            EntityGeneration = self.Generation,
            KillerObjectId = 0,
            RestartFlags = _world.RestartFlagsForEntity(entity)
        }));
    }

    /// <summary>
    /// On the simulation thread: knownlist snapshot plus the self frames already built off-tick.
    /// Rebuilds those frames only when admission changed the body they were built from.
    /// </summary>
    EnterSnapshot CommitEnter(ZoneSession zoneSession, EntityId self, ZoneEntity entity)
    {
        using var _ = EnterMetrics.MeasurePlan();
        var projected = zoneSession.PendingEnterProjection;
        bool danger = _world.InDangerArea(entity);
        bool matches = projected != null
            && projected.Body == BodyFingerprint.Of(entity, danger, _world.EnterFriendCount(zoneSession, entity));
        if (!matches)
            ProjectSelf(zoneSession, self, entity, danger);
        projected = zoneSession.PendingEnterProjection
            ?? throw new InvalidOperationException(
                $"enter object={zoneSession.ObjectId} has no self projection");

        IReadOnlyList<KnownPresenceSlot> known;
        int knownPlayers;
        List<PeerFanoutSlot> peerFanout;
        using (EnterMetrics.MeasureKnownSnapshot())
            (known, peerFanout) = SnapshotKnownPresence(zoneSession, entity);

        knownPlayers = known.Count(row => row is { GroundItem: false, Kind: EntityKindNet.Player });

        IReadOnlyList<PresenceWireSlot> selfFollowUps;
        using (EnterMetrics.MeasureKnownSnapshot())
            selfFollowUps = NetEnterWorldProjector.PlanPresenceFollowUps(entity, self, _world);

        return new EnterSnapshot
        {
            SessionObjectId = zoneSession.ObjectId,
            Self = projected.Slots,
            SelfRemoteSpawn = projected.Remote,
            SelfRemoteFollowUps = selfFollowUps,
            Known = known,
            PeerFanout = peerFanout,
            KnownEntityCount = known.Count,
            KnownPlayerCount = knownPlayers
        };
    }

    (List<KnownPresenceSlot> Known, List<PeerFanoutSlot> Peers) SnapshotKnownPresence(ZoneSession zoneSession, ZoneEntity entity)
    {
        var known = _world.SnapshotKnownEntities(zoneSession);
        var rows = new List<KnownPresenceSlot>(known.Count);
        var peers = new List<PeerFanoutSlot>();
        foreach (var other in known)
        {
            var otherId = EntityWireRefs.FromEntity(other);
            if (other.Kind == ZoneEntityKind.GroundItem)
            {
                rows.Add(new KnownPresenceSlot
                {
                    SourceObjectId = other.ObjectId,
                    GroundItem = true,
                    Drop = new DropItemNetMsg
                    {
                        DropperObjectId = 0,
                        EntityValue = otherId.Value,
                        EntityGeneration = otherId.Generation,
                        ItemId = other.GroundItemId,
                        X = other.X,
                        Y = other.Y,
                        Z = other.Z,
                        Stackable = other.GroundStackable,
                        Count = other.GroundCount
                    }
                });
                continue;
            }

            var followUps = NetEnterWorldProjector.PlanPresenceFollowUps(other, otherId, _world);
            byte[]? relation = _world.SpawnRelationFrame(other, entity);
            if (other.Kind == ZoneEntityKind.Npc)
            {
                rows.Add(new KnownPresenceSlot
                {
                    SourceObjectId = other.ObjectId,
                    Kind = EntityKindNet.Npc,
                    Npc = NetEnterWorldProjector.CaptureNpcPresence(other, otherId),
                    FollowUps = followUps,
                    RelationToEntrant = relation
                });
                continue;
            }

            var remote = NetEnterWorldProjector.BuildPresenceSpawn(other, otherId, _playerSpawnPAtkSpd(other), _playerSpawnMAtkSpd(other));
            rows.Add(new KnownPresenceSlot
            {
                SourceObjectId = other.ObjectId,
                Kind = remote.Kind,
                Spawn = remote,
                FollowUps = followUps,
                RelationToEntrant = relation
            });

            if (other.Kind == ZoneEntityKind.Player)
                peers.Add(new PeerFanoutSlot(other.ObjectId, _world.SpawnRelationFrame(entity, other)));
        }

        return (rows, peers);
    }

    /// <summary>False when the world leave or character save failed.</summary>
    public async Task<bool> LeaveAsync(ZoneSession zoneSession, EntityId self, int registeredObjectId, NetConnection conn)
    {
        List<int>? peers = null;
        bool leaveSaved = false;
        try
        {
            try
            {
                peers = await _world.LeaveAsync(
                    zoneSession,
                    _ =>
                    {
                        peers = _world.SnapshotKnownPlayers(zoneSession).ConvertAll(peer => peer.ObjectId);
                        return peers;
                    },
                    CancellationToken.None).ConfigureAwait(false);
                leaveSaved = true;
            }
            catch (Exception ex)
            {
                ZoneLog.Error(
                    $"leave failed session={zoneSession.WireSessionId} account={zoneSession.Account} char={zoneSession.ObjectId}: {ex}");
            }

            try
            {
                if (peers != null && self.Value != 0)
                {
                    var despawn = NetCodec.EncodeEntityDespawn(new EntityDespawnMsg
                    {
                        EntityValue = self.Value,
                        EntityGeneration = self.Generation
                    });
                    // Detaching runs one player at a time (restart / server unload), so a peer from the snapshot taken
                    // before the leave may already be gone: that recipient has no live socket and is skipped, instead of
                    // reporting "presence send is missing a connection handle" for an unload that worked as designed.
                    foreach (int peer in peers)
                        await _presence.TrySendToLiveAsync(peer, NetOpcode.EntityDespawn, despawn, CancellationToken.None)
                            .ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                ZoneLog.Warn(
                    $"leave despawn failed session={zoneSession.WireSessionId} account={zoneSession.Account} char={zoneSession.ObjectId}: {ex}");
            }

            return leaveSaved;
        }
        finally
        {
            if (registeredObjectId != 0)
                _presence.Unregister(registeredObjectId, conn);
        }
    }

    internal EnterSnapshot CommitEnterSnapshot(ZoneSession zoneSession, EntityId self, ZoneEntity entity)
    {
        ProjectSelf(zoneSession, self, entity);
        return CommitEnter(zoneSession, self, entity);
    }

    async Task HandleEnterRefusedAsync(NetConnection conn, ZoneSession zoneSession, CancellationToken ct)
    {
        string log = zoneSession.EnterRefusal ?? "Could not enter world.";
        string client = ZoneEnterFailure.ClientMessage(zoneSession);
        Console.Error.WriteLine(
            $"[ZONE] enter rejected enter_failed account={zoneSession.Account} char={zoneSession.ObjectId} name={zoneSession.Name} kind={zoneSession.EnterFailureKind}: {log}");

        if (ZoneEnterFailure.DisconnectSocket(zoneSession))
        {
            await ProtocolSessionViolation.RejectAndDisconnectAsync(conn, _reject, "enter_failed", client, ct)
                .ConfigureAwait(false);
            return;
        }

        if (!conn.SessionState.TryTransition(ProtocolSessionState.EnteringWorld, ProtocolSessionState.CharacterSelected))
        {
            await ProtocolSessionViolation.RejectAndDisconnectAsync(
                conn,
                _reject,
                "protocol_state",
                "Enter world failed and the session state could not be restored.",
                ct).ConfigureAwait(false);
            return;
        }

        await _reject(conn, "enter_failed", client, ct).ConfigureAwait(false);
    }

    static void RequireHello(NetConnection conn)
    {
        if (!conn.HelloCompleted)
            throw new InvalidOperationException("hello_required");
    }

    internal static ShortCutInitNetMsg ToNetShortcutInit(ShortCutInitMsg init)
    {
        var src = init.Shortcuts ?? [];
        var rows = new ShortCutNetMsg[src.Length];
        for (int i = 0; i < src.Length; i++)
            rows[i] = ShortcutActionPacketHandler.ToNet(src[i]);
        return new ShortCutInitNetMsg { Shortcuts = rows };
    }

    /// <summary>Mobius MacroList.sendUpdate: one empty packet or one packet per macro.</summary>
    static List<MacroListNetMsg> BuildEnterMacroList(ZoneEntity entity)
    {
        var all = entity.Macros.Values.OrderBy(m => m.Id).ToList();
        if (all.Count == 0)
        {
            return
            [
                new MacroListNetMsg
                {
                    Revision = entity.MacroRevision,
                    Count = 0,
                    HasMacro = false
                }
            ];
        }

        var packets = new List<MacroListNetMsg>(all.Count);
        foreach (var m in all)
            packets.Add(ToNetMacroList(entity.MacroRevision, all.Count, m));
        return packets;
    }

    internal static MacroListNetMsg ToNetMacroList(MacroListMsg msg) =>
        msg.Macro == null
            ? new MacroListNetMsg { Revision = msg.Revision, Count = msg.Count, HasMacro = false }
            : ToNetMacroList(msg.Revision, msg.Count, msg.Macro);

    static MacroListNetMsg ToNetMacroList(int revision, int count, Fineage.Protocol.MacroEntryMsg m) =>
        new()
        {
            Revision = revision,
            Count = count,
            HasMacro = true,
            MacroId = m.Id,
            Name = m.Name ?? "",
            Descr = m.Descr ?? "",
            Acronym = m.Acronym ?? "",
            Icon = m.Icon,
            Commands = (m.Commands ?? []).Select(c => new MacroCmdNet
            {
                Entry = c.Entry,
                Type = c.Type,
                D1 = c.D1,
                D2 = c.D2,
                Cmd = c.Cmd ?? ""
            }).ToArray()
        };

    static MacroListNetMsg ToNetMacroList(int revision, int count, Fineage.Accounts.StoredMacro m) =>
        new()
        {
            Revision = revision,
            Count = count,
            HasMacro = true,
            MacroId = m.Id,
            Name = m.Name ?? "",
            Descr = m.Descr ?? "",
            Acronym = m.Acronym ?? "",
            Icon = m.Icon,
            Commands = (m.Commands ?? []).Select(c => new MacroCmdNet
            {
                Entry = c.Entry,
                Type = c.Type,
                D1 = c.D1,
                D2 = c.D2,
                Cmd = c.Cmd ?? ""
            }).ToArray()
        };

    internal static AbnormalStatusUpdateNetMsg ToNetAbnormal(AbnormalStatusUpdateMsg update)
    {
        var src = update.Effects ?? [];
        var rows = new AbnormalEffectNet[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            var e = src[i];
            rows[i] = new AbnormalEffectNet
            {
                Id = e.Id,
                Value = e.Value,
                DurationSeconds = e.DurationSeconds,
                Slot = e.Slot ?? "",
                Visual = e.Visual ?? ""
            };
        }

        return new AbnormalStatusUpdateNetMsg { ObjectId = update.ObjectId, Effects = rows };
    }
}