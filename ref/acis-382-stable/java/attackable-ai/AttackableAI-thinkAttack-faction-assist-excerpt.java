// Pinned excerpt: aCis Interlude C6 L2AttackableAI.thinkAttack() faction assist loop.
// Source lineage: net.sf.l2j.gameserver.ai.L2AttackableAI (aCis 382-stable equivalent).

// final String[] actorClans = npc.getClans();
// if (actorClans != null)
// {
//     for (L2Npc called : npc.getKnownList().getKnownTypeInRadius(L2Npc.class, npc.getClanRange()))
//     {
//         if (!Util.contains(actorClans, called.getClans()))
//             continue;
//         if (Util.contains(called.getIgnoredIds(), npc.getNpcId()))
//             continue;
//
//         if (called.hasAI()
//             && GeoData.getInstance().canSeeTarget(npc, called)
//             && npc.getAttackByList().contains(attackTarget)
//             && (called.getAI()._intention == CtrlIntention.IDLE
//                 || called.getAI()._intention == CtrlIntention.ACTIVE))
//         {
//             if (attackTarget instanceof L2Playable)
//             {
//                 // ON_FACTION_CALL quests or default aggro=1
//             }
//             else if (called instanceof L2Attackable && called.getAI()._intention != CtrlIntention.ATTACK)
//             {
//                 ((L2Attackable) called).addDamageHate(attackTarget, 0, npc.getHating(attackTarget));
//                 called.getAI().setIntention(CtrlIntention.ATTACK, attackTarget);
//             }
//         }
//     }
// }