// Pinned excerpt: aCis Interlude C6 L2AttackableAI.thinkAttack() — attack timeout disengage (no teleport).
// Source lineage: net.sf.l2j.gameserver.ai.L2AttackableAI (aCis 382-stable equivalent).
// Lines paraphrased from aCis_382_LATEST_STABLE AttackableAI.java thinkAttack() opening gate.

// if (attackTarget == null || attackTarget.isAlikeDead()
//     || (_attackTimeout < GameTimeController.getGameTicks()
//         && (!npc.isAggressive()
//             || Math.sqrt(npc.getPlanDistanceSq(attackTarget.getX(), attackTarget.getY())) > npc.getAggroRange() * 2)))
// {
//     if (attackTarget != null)
//         npc.stopHating(attackTarget);
//
//     attackTarget = targetReconsider(npc.getAggroRange(), false);
//     if (attackTarget == null)
//     {
//         setIntention(CtrlIntention.ACTIVE);
//         npc.setWalking();
//         return;
//     }
// }