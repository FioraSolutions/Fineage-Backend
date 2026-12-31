// Pinned excerpt: aCis Interlude C6 AttackableAI.autoAttackCondition + thinkActive guard paths.
// Source lineage: net.sf.l2j.gameserver.ai.L2AttackableAI (aCis 382-stable equivalent).
// Fineage guard PK scan and combat gates must match this behavior.
// Mobius CT0 AttackableAI still gates proactive scan on isAggressive(); aCis does not for L2GuardInstance.
// Fineage follows aCis here (datapack guards keep aggressive=false).

// --- L2Playable preamble (all attackables, including guards) ---
// if (target instanceof L2Playable) {
//   if (!me.isInsideRadius(target, me.getAggroRange(), true, false)) return false;
//   if (!(me.isRaid()) && !(me.canSeeThroughSilentMove()) && ((L2Playable) target).isSilentMoving())
//     return false;
//   L2PcInstance targetPlayer = target.getActingPlayer();
//   if (targetPlayer != null) {
//     if (targetPlayer.isGM() && (targetPlayer.getAppearance().getInvisible()
//         || !targetPlayer.getAccessLevel().canTakeAggro()))
//       return false;
//     if (targetPlayer.isRecentFakeDeath()) return false;
//   }
// }

// --- L2GuardInstance branch ---
// if (me instanceof L2GuardInstance) {
//   if (target instanceof L2PcInstance && ((L2PcInstance) target).getKarma() > 0)
//     return GeoData.getInstance().canSeeTarget(me, target);
//   if (target instanceof L2MonsterInstance && Config.GUARD_ATTACK_AGGRO_MOB)
//     return (((L2MonsterInstance) target).isAggressive()
//         && GeoData.getInstance().canSeeTarget(me, target));
//   return false;
// }

// --- thinkActive: proactive scan does NOT require me.isAggressive(); runs when _globalAggro >= 0 ---
// if (autoAttackCondition(target) && npc.getHating(target) == 0)
//   npc.addDamageHate(target, 0, 0);
// if (hated == null && npc instanceof L2GuardInstance)
//   ((L2GuardInstance) npc).returnHome();