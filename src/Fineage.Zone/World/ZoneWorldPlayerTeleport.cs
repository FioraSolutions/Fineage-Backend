using Fineage.Game.Skills;
using Fineage.Protocol;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    readonly object _teleportSpawnTrackLock = new();
    readonly List<ZoneEntity> _clientTeleportPendingPlayers = [];
    readonly List<ZoneEntity> _spawnProtectedPlayers = [];

    /// <summary>aCis <c>L2PcInstance.isSpawnProtected()</c> and <c>isTeleporting()</c> harm gate.</summary>
    internal bool IsPlayerSpawnShielded(ZoneEntity entity)
    {
        if (entity.Kind != ZoneEntityKind.Player)
            return false;
        long now = NowUnixMs();
        return entity.ClientTeleportPending || entity.SpawnProtectedUntilMs > now;
    }

    internal bool BlocksIncomingPlayableHarm(ZoneEntity target) =>
        target.Invulnerable || IsPlayerSpawnShielded(target);

    /// <summary>Refuse code when the player initiated an action while <see cref="ZoneEntity.ClientTeleportPending"/>.</summary>
    internal string? RefuseIfClientTeleportPending(ZoneEntity player)
    {
        if (player.Kind != ZoneEntityKind.Player || !player.ClientTeleportPending)
            return null;
        return ActionProtocol.TeleportPending;
    }

    internal string? RefuseClientTeleportPendingForSession(ZoneSession session)
    {
        if (!_byId.TryGetValue(session.ObjectId, out var player))
            return null;
        return RefuseIfClientTeleportPending(player);
    }

    bool ShouldDeferPlayerClientTeleport(ZoneEntity entity, bool netTeleport) =>
        entity.Kind == ZoneEntityKind.Player
        && entity.Session is { InWorld: true, AwaitClientAppearingAfterTeleport: true }
        && netTeleport
        && NetBridge != null
        && !_admin.IsGmAccount(entity);

    internal void BeginClientTeleportPending(ZoneEntity player)
    {
        long now = NowUnixMs();
        lock (_teleportSpawnTrackLock)
        {
            player.ClientTeleportPending = true;
            player.ClientTeleportPendingUntilMs = now + ZonePlayerSpawnSettings.ClientTeleportPendingTimeoutMs;
            if (!_clientTeleportPendingPlayers.Contains(player))
                _clientTeleportPendingPlayers.Add(player);
        }
    }

    internal void DiscardClientTeleportPending(ZoneEntity player)
    {
        lock (_teleportSpawnTrackLock)
            DiscardClientTeleportPendingLocked(player);
    }

    void DiscardClientTeleportPendingLocked(ZoneEntity player)
    {
        player.ClientTeleportPending = false;
        player.ClientTeleportPendingUntilMs = 0;
        _clientTeleportPendingPlayers.Remove(player);
    }

    /// <summary>Death/detach: drop tracking lists without aCis spawn-protection chat lines.</summary>
    internal void DiscardPlayerTeleportSpawnShieldTracking(ZoneEntity player)
    {
        lock (_teleportSpawnTrackLock)
        {
            DiscardClientTeleportPendingLocked(player);
            player.SpawnProtectedUntilMs = 0;
            _spawnProtectedPlayers.Remove(player);
        }
    }

    void TickClientTeleportPending(long now)
    {
        var completePending = new List<ZoneEntity>();
        var expireSpawn = new List<ZoneEntity>();
        lock (_teleportSpawnTrackLock)
        {
            if (_clientTeleportPendingPlayers.Count == 0 && _spawnProtectedPlayers.Count == 0)
                return;

            for (int i = _clientTeleportPendingPlayers.Count - 1; i >= 0; i--)
            {
                ZoneEntity player = _clientTeleportPendingPlayers[i];
                if (!player.ClientTeleportPending || player.Session is not { InWorld: true })
                {
                    _clientTeleportPendingPlayers.RemoveAt(i);
                    continue;
                }

                if (player.ClientTeleportPendingUntilMs > now)
                    continue;
                completePending.Add(player);
            }

            for (int i = _spawnProtectedPlayers.Count - 1; i >= 0; i--)
            {
                ZoneEntity player = _spawnProtectedPlayers[i];
                if (player.SpawnProtectedUntilMs <= 0)
                {
                    _spawnProtectedPlayers.RemoveAt(i);
                    continue;
                }

                if (player.SpawnProtectedUntilMs <= now)
                    expireSpawn.Add(player);
            }
        }

        foreach (ZoneEntity player in completePending)
        {
            ZoneLog.Warn(
                $"client teleport pending timeout object={player.ObjectId} completing onTeleported without Appearing");
            CompletePlayerTeleport(player, "timeout");
        }

        foreach (ZoneEntity player in expireSpawn)
            ClearSpawnProtection(player, timedOut: true);
    }

    /// <summary>
    /// aCis <c>Appearing.runImpl</c> → <c>Player.onTeleported()</c> when <c>isTeleporting()</c>.
    /// Also used for detached-client immediate completion and the 15 s fallback.
    /// </summary>
    internal void CompletePlayerTeleportIfPending(ZoneEntity player, string reason)
    {
        if (!player.ClientTeleportPending)
            return;
        CompletePlayerTeleport(player, reason);
    }

    void CompletePlayerTeleport(ZoneEntity player, string reason)
    {
        if (player.Kind != ZoneEntityKind.Player)
            return;
        DiscardClientTeleportPending(player);

        if (!player.Dead && _playerSpawnProtectionSeconds > 0)
            GrantSpawnProtection(player);

        if (player.Session is not null && !_admin.IsGmAccount(player))
            StopAllToggleSkills(player);

        SummonFollowOnPlayerTeleported(player);
        _ = reason;
    }

    void GrantSpawnProtection(ZoneEntity player)
    {
        long now = NowUnixMs();
        lock (_teleportSpawnTrackLock)
        {
            player.SpawnProtectedUntilMs = now + _playerSpawnProtectionSeconds * 1000L;
            if (!_spawnProtectedPlayers.Contains(player))
                _spawnProtectedPlayers.Add(player);
        }

        SelfUserInfo(player);
    }

    void ClearSpawnProtection(ZoneEntity player, bool timedOut, bool acted = false)
    {
        lock (_teleportSpawnTrackLock)
        {
            if (player.SpawnProtectedUntilMs <= 0)
                return;
            player.SpawnProtectedUntilMs = 0;
            _spawnProtectedPlayers.Remove(player);
        }

        if (player.Session is not null)
        {
            if (acted)
                SelfLine(player.Session, 0, "As you acted, you are no longer under spawn protection.");
            else if (timedOut)
                SelfLine(player.Session, 0, "The spawn protection has ended.");
            SelfUserInfo(player);
        }
    }

    internal void ClearSpawnProtectionOnPlayerAction(ZoneEntity player)
    {
        if (player.SpawnProtectedUntilMs <= 0)
            return;
        ClearSpawnProtection(player, timedOut: false, acted: true);
    }

    /// <summary>aCis <c>L2PcInstance.stopAllToggles()</c> on teleport (non-GM).</summary>
    internal void StopAllToggleSkills(ZoneEntity player)
    {
        if (player.Session is not { } session)
            return;
        for (int i = player.Abnormals.Count - 1; i >= 0; i--)
        {
            int skillId = player.Abnormals[i].Id;
            SkillDefinition? template = _game.Skills.Find(skillId);
            if (template == null || !IsToggleSkill(template))
                continue;
            DeactivateToggle(session, player, skillId, template, "teleport", sendAbort: true);
        }
    }

    /// <summary>aCis <c>Player.onTeleported</c> pet / summon reposition at owner XYZ (not spawn offset).</summary>
    void SummonFollowOnPlayerTeleported(ZoneEntity owner)
    {
        if (SummonOf(owner) is not { } summon || summon.Dead)
            return;
        var st = summon.Summon!;
        st.TargetId = 0;
        st.PendingSkillId = 0;
        st.MoveOrder = false;
        st.Following = false;
        SetMoveActive(summon, false);
        summon.MovePath.Clear();
        summon.InstanceId = owner.InstanceId;
        summon.X = owner.X;
        summon.Y = owner.Y;
        summon.Z = owner.Z;
        _aoi.Move(summon.ObjectId, summon.X, summon.Y);
        st.Following = st.StartFollow;
        RefreshNpcWatchers(summon);
        BroadcastNpcMove(summon, summon.X, summon.Y, summon.Z);
    }
}