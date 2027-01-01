using Fineage.Accounts;
using Fineage.Game;
using Fineage.Protocol;

// aCis 382: Config.loadPlayers(), PvpFlagTaskManager, Formulas.calculateKarmaGain/Lost, L2PcInstance.updateKarmaLoss.

namespace Fineage.Zone.World;

/// <summary>
/// Interlude PvP flag + karma/PK, matched against pinned aCis Interlude C6 (382 stable):
/// <c>Player.updatePvPStatus</c>, <c>onKillUpdatePvPKarma</c>, <c>updateKarmaLoss</c>, <c>Playable.checkIfPvP</c>,
/// <c>Formulas.calculateKarmaGain</c> / <c>calculateKarmaLost</c>, <c>PvpFlagTaskManager</c>.
/// Timings from <see cref="AcisPvpKarmaDefaults"/>.
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>aCis <c>Config.PVP_NORMAL_TIME</c> (<c>PvPVsNormalTime</c> default 15000 ms).</summary>
    public const int PvpNormalTimeMs = AcisPvpKarmaDefaults.PvpNormalTimeMs;

    /// <summary>aCis <c>Config.PVP_PVP_TIME</c> (<c>PvPVsPvPTime</c> default 30000 ms).</summary>
    public const int PvpVsPvpTimeMs = AcisPvpKarmaDefaults.PvpVsPvpTimeMs;

    /// <summary>aCis <c>PvpFlagTaskManager</c>: blink when <c>timeLeft - 5000</c> ms remain.</summary>
    public const int PvpBlinkMs = AcisPvpKarmaDefaults.PvpBlinkMs;

    /// <summary>aCis <c>Formulas.calculateKarmaLost</c> divisor (15; no <c>rateXp</c>).</summary>
    public const int KarmaLostDivisor = AcisPvpKarmaDefaults.KarmaLostDivisor;

    /// <summary>Mobius CT0 <c>SystemMessageId.YOUR_KARMA_HAS_BEEN_CHANGED_TO_S1</c>.</summary>
    public const int KarmaChangedMessageId = 1282;

    /// <summary>Wire value of the nameplate flag: 0 white, 1 purple, 2 purple blinking.</summary>
    internal static byte PvpFlagWire(ZoneEntity e) =>
        !e.PvpFlagged ? (byte)0 : e.PvpFlagBlink ? (byte)2 : (byte)1;

    /// <summary>Arena or a running siege (Mobius <c>ZoneId.PVP</c>): no flag, no karma, no PvP/PK counters.</summary>
    internal bool InPvpArea(ZoneEntity e) =>
        Pvp.Contains(e.X, e.Y, e.Z) || InActiveSiegePvp(e.X, e.Y, e.Z);

    /// <summary>Arena only (PVP zone that is not a siege): no exp loss and no item drop on a player kill.</summary>
    bool InArenaOnly(ZoneEntity e) =>
        Pvp.Contains(e.X, e.Y, e.Z) && !InActiveSiegePvp(e.X, e.Y, e.Z);

    /// <summary>
    /// L2J <c>Player.updatePvPStatus(Creature target)</c>: any aggressive act (swing, offensive cast — hit or miss)
    /// on a karma-0 player flags the attacker, unless both stand in a PVP zone. Hitting an already-flagged player
    /// flags you too (shorter <see cref="PvpVsPvpTimeMs"/>); hitting a karma player never flags.
    /// </summary>
    void UpdatePvPStatus(ZoneEntity attacker, ZoneEntity target, long now)
    {
        // Mobius updatePvPStatus: fighters of the same duel never flag each other.
        if (SameDuel(attacker, target))
            return;
        // Mobius Creature.doAttack guards the flag with `if (player.getSummon() != target)`: swinging at your
        // own pet/servitor (Ctrl forced attack) is not PvP. The credit rule above already collapses both
        // sides to the owner for a summon target; keeping the explicit gate documents it for the skill paths
        // that call this with the raw target.
        if (target.Summon != null && target.Summon.OwnerObjectId == attacker.ObjectId)
            return;
        if (attacker.Kind != ZoneEntityKind.Player || target.Kind != ZoneEntityKind.Player)
            return;
        if (ReferenceEquals(attacker, target) || target.Karma > 0)
            return;
        if (InPvpArea(attacker) && InPvpArea(target))
            return;

        RaisePvpFlag(attacker, now, CheckIfPvP(attacker, target) ? PvpVsPvpTimeMs : PvpNormalTimeMs);
    }

    /// <summary>
    /// Mobius <c>setPvpFlagLasts(now + time)</c> + <c>startPvPFlag</c>: raise or refresh the purple name. The end is
    /// overwritten (not extended), and a refresh past the blink window turns blinking off again.
    /// </summary>
    void RaisePvpFlag(ZoneEntity attacker, long now, int durationMs)
    {
        if (attacker.Kind != ZoneEntityKind.Player)
            return;

        attacker.PvpFlagUntilMs = now + Math.Max(0, durationMs);
        bool changed = false;
        if (!attacker.PvpFlagged)
        {
            attacker.PvpFlagged = true;
            changed = true;
            ZoneLog.Info($"[pvp] flag on object={attacker.ObjectId} until={attacker.PvpFlagUntilMs}");
        }
        if (attacker.PvpFlagBlink && attacker.PvpFlagUntilMs - now > PvpBlinkMs)
        {
            attacker.PvpFlagBlink = false;
            changed = true;
        }
        if (changed)
            BroadcastPvpAppearance(attacker);
    }

    /// <summary>L2J <c>checkIfPvP</c>: both players karma-free and the target already flagged.</summary>
    static bool CheckIfPvP(ZoneEntity attacker, ZoneEntity target) =>
        attacker.Karma == 0 && target.Karma == 0 && target.PvpFlagged;

    /// <summary>
    /// L2J <c>onKillUpdatePvPKarma</c> (no duel / clan war): kills inside a PVP zone count nothing; a flagged victim
    /// is a PvP kill; a karma victim gives nothing (<c>AwardPKKillPVPPoint=false</c>); a white victim is a PK.
    /// <paramref name="victimWasFlagged"/> is the flag the victim carried when it died (death clears it).
    /// </summary>
    void OnKillUpdatePvPKarma(ZoneEntity killer, ZoneEntity victim, bool victimWasFlagged)
    {
        if (killer.Kind != ZoneEntityKind.Player || victim.Kind != ZoneEntityKind.Player)
            return;
        if (ReferenceEquals(killer, victim))
            return;
        if (InPvpArea(killer) || InPvpArea(victim))
            return;

        // Mobius: a kill between clans at mutual war (no academy members) is a PvP kill, never a PK.
        if (AtMutualWar(killer, victim))
        {
            killer.PvpKills++;
            PersistKarmaPk(killer);
            ApplyWarKillReputation(killer, victim);
            ZoneLog.Info($"[pvp] war-kill killer={killer.ObjectId} victim={victim.ObjectId} pvp={killer.PvpKills}");
            BroadcastPvpAppearance(killer);
            RecordCursedKill(killer);
            return;
        }

        if (victimWasFlagged && killer.Karma == 0 && victim.Karma == 0)
        {
            killer.PvpKills++;
            PersistKarmaPk(killer);
            ZoneLog.Info($"[pvp] pvp-kill killer={killer.ObjectId} victim={victim.ObjectId} pvp={killer.PvpKills}");
            BroadcastPvpAppearance(killer);
            RecordCursedKill(killer);
            return;
        }

        if (victim.Karma > 0 || victimWasFlagged)
            return;

        // aCis L2PcInstance.onKillUpdatePvPKarma: increment pkKills for a player victim, then calculateKarmaGain(pkKills, isSummon).
        killer.PkKills++;
        int gain = CalculateKarmaGain(killer.PkKills, isSummon: false);
        killer.Karma = killer.Karma > int.MaxValue - gain ? int.MaxValue : killer.Karma + gain;
        PersistKarmaPk(killer);
        ZoneLog.Info(
            $"[pvp] pk killer={killer.ObjectId} victim={victim.ObjectId} karma={killer.Karma} pk={killer.PkKills}");
        BroadcastPvpAppearance(killer);
        RecordCursedKill(killer);
    }

    /// <summary>
    /// aCis 382 <c>Formulas.calculateKarmaGain</c> (<c>ref/acis-382-stable/Formulas.java</c>).
    /// <paramref name="pkCount"/> is the PK counter after increment on this kill.
    /// </summary>
    internal static int CalculateKarmaGain(int pkCount, bool isSummon) =>
        AcisKarmaPvpOracle.KarmaGain(pkCount, isSummon);

    /// <summary>
    /// aCis <c>Formulas.calculateKarmaLost</c> at <paramref name="level"/> — <c>(int)(exp / karmaMods[level] / 15)</c>, capped at held karma.
    /// </summary>
    internal int CalculateKarmaLost(int karma, long exp, int level) =>
        CalculateKarmaLost(karma, exp, _karmaLoss.ModifierForLevel(level));

    /// <summary>Test and parity helper with an explicit level modifier.</summary>
    internal static int CalculateKarmaLost(int karma, long exp, double levelModifier)
    {
        if (karma <= 0 || exp <= 0)
            return 0;
        if (levelModifier <= 0)
            return 0;
        double lost = Math.Abs(exp) / levelModifier / KarmaLostDivisor;
        return Math.Clamp((int)lost, 0, Math.Max(0, karma));
    }

    /// <summary>aCis <c>Player.updateKarmaLoss(lostExp)</c> on death-penalty XP (not Mobius ×¾ retention).</summary>
    internal void ApplyKarmaLossFromDeathPenalty(ZoneEntity player, long lostExp)
    {
        if (player.Kind != ZoneEntityKind.Player || player.Karma <= 0 || lostExp <= 0)
            return;
        if (WieldsCursedWeapon(player))
            return;

        int lost = CalculateKarmaLost(player.Karma, lostExp, player.Level);
        if (lost <= 0)
            return;

        player.Karma = Math.Max(0, player.Karma - lost);
    }

    /// <summary>
    /// aCis <c>PlayerStat.addExp</c> → <c>updateKarmaLoss</c>: uses the player's current level row.
    /// Called for every <c>exp &gt; 0</c> where Mobius <c>super.addExp</c> would return true (including max-level full bar).
    /// </summary>
    void DecreaseKarmaByGainedExp(ZoneEntity player, long gainedExp)
    {
        if (player.Kind != ZoneEntityKind.Player || player.Karma <= 0 || gainedExp <= 0)
            return;
        if (WieldsCursedWeapon(player) || InPvpArea(player))
            return;

        int lost = CalculateKarmaLost(player.Karma, gainedExp, player.Level);
        if (lost <= 0)
            return;

        player.Karma = Math.Max(0, player.Karma - lost);
        PersistKarmaPk(player);
        ZoneLog.Info($"[pvp] karma -{lost} object={player.ObjectId} karma={player.Karma}");

        if (player.Session != null)
        {
            string karmaText = player.Karma.ToString(System.Globalization.CultureInfo.InvariantCulture);
            SelfLine(
                player.Session,
                KarmaChangedMessageId,
                $"Your karma has been changed to {karmaText}.",
                karmaText);
        }

        BroadcastKarma(player);
    }

    /// <summary>Mobius <c>broadcastKarma</c>: RelationChanged with updated karma, no CharInfo on partial loss.</summary>
    void BroadcastKarma(ZoneEntity player)
    {
        if (NetBridge == null || player.Kind != ZoneEntityKind.Player)
            return;

        foreach (int id in player.Knownlist)
        {
            if (!_byId.TryGetValue(id, out var viewer) || viewer.Session == null || viewer.Kind != ZoneEntityKind.Player)
                continue;
            SendRelation(player, viewer);
        }

        if (SummonOf(player) is { } summon)
        {
            foreach (int id in summon.Knownlist)
            {
                if (!_byId.TryGetValue(id, out var viewer) || viewer.Session == null || viewer.Kind != ZoneEntityKind.Player)
                    continue;
                SendRelation(summon, viewer);
            }
        }
    }

    /// <summary>aCis <c>PvpFlagTaskManager</c>: blink for the last 5 s, then drop the flag and repaint the nameplate.</summary>
    void TickPvpFlags(long now)
    {
        foreach (var player in Players())
        {
            if (!player.PvpFlagged || player.PvpFlagUntilMs <= 0)
                continue;
            if (player.PvpFlagUntilMs <= now)
            {
                player.PvpFlagged = false;
                player.PvpFlagBlink = false;
                player.PvpFlagUntilMs = 0;
                ZoneLog.Info($"[pvp] flag clear object={player.ObjectId}");
                BroadcastPvpAppearance(player);
                continue;
            }
            if (!player.PvpFlagBlink && player.PvpFlagUntilMs - now <= PvpBlinkMs)
            {
                player.PvpFlagBlink = true;
                BroadcastPvpAppearance(player);
            }
        }
    }

    /// <summary>Self UserInfo + knownlist CharInfo so purple/red nameplates update for peers.</summary>
    void BroadcastPvpAppearance(ZoneEntity player)
    {
        BroadcastUserInfo(player);
    }

    void PersistKarmaPk(ZoneEntity player)
    {
        if (player.Session == null)
            return;
        _persist.SaveKarmaPk(
            player.Session,
            player.Karma,
            player.PkKills,
            player.PvpKills);
    }

    /// <summary>
    /// L2J <c>isAutoAttackable</c> between two players, in the pinned Mobius CT_0 order
    /// (<c>Player.java:8344-8470</c>): duel, party, then — for two different clans of a running siege — the siege
    /// sides, then mutual war, then the arena-only PVP pair, then same clan / same alliance, then the siege PVP
    /// zone, and finally the PvP flag / karma fallback.
    /// <para>
    /// The siege branch is the reason a plain click on a siege ally only selects it: same-side defenders are never
    /// auto-attackable, and two attackers only after the castle's first mid victory. A Ctrl attack on such an ally is
    /// answered by <see cref="SiegeFriendRefused"/> with SysMsg 2158.
    /// </para>
    /// </summary>
    bool PlayerAutoAttackable(ZoneEntity attacker, ZoneEntity target)
    {
        if (ReferenceEquals(attacker, target))
            return false;
        // Mobius Player.isAutoAttackable: the other side of a running duel is hostile without Ctrl.
        if (DuelFoes(attacker, target))
            return true;
        // Party checks run before the Olympiad and every clan/siege rule. NOTE: Mobius also runs them before the
        // arena and siege bits, so a party mate is never auto-attackable even in a siege.
        if (SameParty(attacker.ObjectId, target.ObjectId))
            return false;
        int attackerClan = attacker.ClanId;
        int targetClan = target.ClanId;
        if (attackerClan > 0 && targetClan > 0 && attackerClan != targetClan)
        {
            if (SiegeSideAutoAttackable(attacker, target) is { } siegeSide)
                return siegeSide;
            if (AtMutualWar(attacker, target))
                return true;
        }
        // Mobius: an arena (PVP zone but not a siege) makes clan mates hostile unless they are in the same party.
        if (InArenaOnly(attacker) && InArenaOnly(target))
            return true;
        if (attackerClan > 0 && attackerClan == targetClan)
            return false;
        int targetAlly = targetClan > 0 ? AllyOfClan(targetClan) : 0;
        if (targetAlly != 0 && targetAlly == AllyOfClan(attackerClan))
            return false;
        // Mobius: both inside a siege PVP zone and different sides → hostile without Ctrl.
        if (InActiveSiegePvp(attacker.X, attacker.Y, attacker.Z) && InActiveSiegePvp(target.X, target.Y, target.Z))
            return true;
        if (target.PvpFlagged || target.Karma > 0)
            return true;
        return target.InstanceId != 0 || (InPvpArea(attacker) && InPvpArea(target));
    }

    /// <summary>
    /// Mobius <c>Player.isAutoAttackable</c> siege pair. Returns null when the two clans are not both registered on
    /// the running siege that covers the target, so the caller falls through to the war rule.
    /// </summary>
    bool? SiegeSideAutoAttackable(ZoneEntity attacker, ZoneEntity target)
    {
        // Mobius: SiegeManager.getSiege(getX(), getY(), getZ()) — the running siege at the target's own position.
        int positionCastle = ActiveSiegeCastle(target.X, target.Y, target.Z);
        if (positionCastle <= 0)
            return null;
        int attackerSide = SiegeSide(attacker.ClanId, positionCastle);
        int targetSide = SiegeSide(target.ClanId, positionCastle);
        if (attackerSide == 0 || targetSide == 0)
            return null;
        if (attackerSide == SiegeProtocol.StateDefender && targetSide == SiegeProtocol.StateDefender)
            return false;
        if (attackerSide == SiegeProtocol.StateAttacker && targetSide == SiegeProtocol.StateAttacker)
        {
            // Mobius reads the mid-victory flag from CastleManager.getCastleById(_siegeSide) — the target's registration.
            int sideCastle = RegisteredSiegeSide(target.ClanId);
            var castle = sideCastle > 0 ? _siege.ReadBoard.Find(sideCastle) : null;
            return castle != null && castle.FirstMidVictory;
        }
        return null;
    }

    /// <summary>
    /// L2J <c>useMagic</c> / <c>onForcedAttack</c>: a hostile act on a player that is not auto-attackable (white,
    /// or a party mate) needs Ctrl. Without it the request is answered with ActionFailed only.
    /// </summary>
    bool NeedsForce(ZoneEntity attacker, ZoneEntity target)
    {
        // Another player's summon is judged as its owner (Mobius Summon.isAutoAttackable → owner).
        if (target.Summon != null && OwnerOf(target) is { } owner && !ReferenceEquals(owner, attacker))
            target = owner;
        return attacker.Kind == ZoneEntityKind.Player && target.Kind == ZoneEntityKind.Player &&
            !PlayerAutoAttackable(attacker, target);
    }

    /// <summary>Test hook: apply PvP status as if <paramref name="attacker"/> damaged <paramref name="target"/>.</summary>
    internal void UpdatePvPStatusOnHit(ZoneEntity attacker, ZoneEntity target)
    {
        using (_affinity.Step())
            UpdatePvPStatus(attacker, target, NowUnixMs());
    }

    /// <summary>Test hook: run kill karma/PK rules.</summary>
    internal void UpdatePvPKarmaOnKill(ZoneEntity killer, ZoneEntity victim)
    {
        using (_affinity.Step())
            OnKillUpdatePvPKarma(killer, victim, victim.PvpFlagged);
    }
}
