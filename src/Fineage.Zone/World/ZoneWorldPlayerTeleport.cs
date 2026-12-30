using Fineage.Game.Skills;
using Fineage.Protocol;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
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

    bool ShouldDeferPlayerClientTeleport(ZoneEntity entity, bool netTeleport) =>
        entity.Kind == ZoneEntityKind.Player
        && entity.Session is { InWorld: true }
        && netTeleport
        && NetBridge != null;

    internal void BeginClientTeleportPending(ZoneEntity player)
    {
        long now = NowUnixMs();
        player.ClientTeleportPending = true;
        player.ClientTeleportPendingUntilMs = now + ZonePlayerSpawnSettings.ClientTeleportPendingTimeoutMs;
    }

    internal void DiscardClientTeleportPending(ZoneEntity player)
    {
        player.ClientTeleportPending = false;
        player.ClientTeleportPendingUntilMs = 0;
    }

    void TickClientTeleportPending(long now)
    {
        foreach (var player in Players().ToList())
        {
            if (player.SpawnProtectedUntilMs > 0 && player.SpawnProtectedUntilMs <= now)
                ClearSpawnProtection(player, timedOut: true);
            if (!player.ClientTeleportPending)
                continue;
            if (player.ClientTeleportPendingUntilMs > now)
                continue;
            ZoneLog.Warn(
                $"client teleport pending timeout object={player.ObjectId} completing onTeleported without Appearing");
            CompletePlayerTeleport(player, "timeout");
        }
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

        if (!player.Dead && ZonePlayerSpawnSettings.SpawnProtectionSeconds > 0)
            GrantSpawnProtection(player);

        if (player.Session is not null && !_admin.IsGmAccount(player))
            StopAllToggleSkills(player);

        SummonFollowOnPlayerTeleported(player);
        _ = reason;
    }

    void GrantSpawnProtection(ZoneEntity player)
    {
        long now = NowUnixMs();
        player.SpawnProtectedUntilMs = now + ZonePlayerSpawnSettings.SpawnProtectionSeconds * 1000L;
        SelfUserInfo(player);
    }

    void ClearSpawnProtection(ZoneEntity player, bool timedOut, bool acted = false)
    {
        if (player.SpawnProtectedUntilMs <= 0)
            return;
        player.SpawnProtectedUntilMs = 0;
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