using Fineage.Accounts;
using Fineage.Game;
using Fineage.Protocol;

namespace Fineage.Zone.World;

/// <summary>
/// Interlude PvP flag + karma/PK, matched against L2J Mobius CT_0 Interlude: <c>Player.updatePvPStatus</c>,
/// <c>Player.onKillUpdatePvPKarma</c>, <c>Player.increasePkKillsAndKarma</c>, <c>Playable.checkIfPvP</c>,
/// <c>Formulas.calculateKarmaGain</c> / <c>calculateKarmaLost</c>, <c>PlayerStat.addExp</c> and
/// <c>PvpFlagTaskManager</c> (purple, blinking for the last 20 s). Flag lasts <see cref="PvpNormalTimeMs"/> vs white / <see cref="PvpVsPvpTimeMs"/> vs already-flagged.
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>pvp.properties <c>PvPVsNormalTime</c> default (ms).</summary>
    public const int PvpNormalTimeMs = 120_000;

    /// <summary>pvp.properties <c>PvPVsPvPTime</c> default (ms).</summary>
    public const int PvpVsPvpTimeMs = 60_000;

    /// <summary>Mobius PvPFlagTask: <c>updatePvPFlag(2)</c> once the flag has less than this left.</summary>
    public const int PvpBlinkMs = 20_000;

    /// <summary>Mobius <c>Formulas.calculateKarmaLost</c> divisor.</summary>
    public const int KarmaLostDivisor = 30;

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

        int gain = CalculateKarmaGain(killer.PkKills, isSummon: false);
        killer.Karma = killer.Karma > int.MaxValue - gain ? int.MaxValue : killer.Karma + gain;
        killer.PkKills++;
        PersistKarmaPk(killer);
        ZoneLog.Info(
            $"[pvp] pk killer={killer.ObjectId} victim={victim.ObjectId} karma={killer.Karma} pk={killer.PkKills}");
        BroadcastPvpAppearance(killer);
        RecordCursedKill(killer);
    }

    /// <summary>
    /// Mobius CT_0 <c>Formulas.calculateKarmaGain</c> (retail table; <paramref name="pkCount"/> is the count before
    /// this kill): 720 for the first PK, +360 per PK up to 99, slower to 179, then a flat 43200.
    /// </summary>
    internal static int CalculateKarmaGain(int pkCount, bool isSummon)
    {
        if (isSummon)
        {
            int summon = (int)((((pkCount * 0.375) + 1) * 60) * 4) - 150;
            return Math.Min(10800, summon);
        }
        if (pkCount < 99)
            return (int)((((pkCount * 0.5) + 1) * 60) * 12);
        if (pkCount < 180)
            return (int)((((pkCount * 0.125) + 37.75) * 60) * 12);
        return 43200;
    }

    /// <summary>
    /// Mobius CT0 <c>Formulas.calculateKarmaLost</c> at <paramref name="level"/>:
    /// <c>(int)((abs(exp / rate) / karmaLossMod) / 30)</c>, capped at the karma held.
    /// </summary>
    internal int CalculateKarmaLost(int karma, long exp, int level, float rateXp) =>
        CalculateKarmaLost(karma, exp, level, _karmaLoss.ModifierForLevel(level), rateXp);

    /// <summary>Test and parity helper with an explicit level modifier.</summary>
    internal static int CalculateKarmaLost(int karma, long exp, int level, double levelModifier, float rateXp)
    {
        if (karma <= 0 || exp <= 0)
            return 0;
        float rate = rateXp > 0 ? rateXp : 1f;
        double lost = (Math.Abs(exp) / rate) / levelModifier / KarmaLostDivisor;
        return (int)Math.Clamp(Math.Floor(lost), 0, Math.Max(0, karma));
    }

    /// <summary>
    /// Mobius <c>Player.doDie</c> karma tempfix: a karma player that dies keeps 3/4 of it (under 200 → 0).
    /// </summary>
    internal static int KarmaAfterDeath(int karma) => karma <= 0 ? 0 : karma < 200 ? 0 : karma - (karma / 4);

    /// <summary>
    /// Mobius <c>PlayerStat.decreaseKarma</c> after <c>super.addExp</c>: uses the player's current level row.
    /// Call only when gained exp was actually applied to the character.
    /// </summary>
    void DecreaseKarmaByGainedExp(ZoneEntity player, long gainedExp)
    {
        if (player.Kind != ZoneEntityKind.Player || player.Karma <= 0 || gainedExp <= 0)
            return;
        if (WieldsCursedWeapon(player) || InPvpArea(player))
            return;

        int lost = CalculateKarmaLost(player.Karma, gainedExp, player.Level, (float)_rates.RateXp);
        if (lost <= 0)
            return;

        player.Karma -= lost;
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
        if (player.Karma == 0)
            FanoutCharInfoPeers(player);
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

    /// <summary>Death / curse karma updates (no SysMsg 1282): RelationChanged and optional peer CharInfo at 0.</summary>
    void NotifyKarmaChangedFromDeath(ZoneEntity player)
    {
        BroadcastKarma(player);
        if (player.Session != null)
            SelfUserInfo(player);
        if (player.Karma == 0)
            FanoutCharInfoPeers(player);
    }

    /// <summary>Mobius PvPFlagTask: blink for the last 20 s, then drop the flag and repaint the nameplate.</summary>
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
