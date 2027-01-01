// Pinned excerpt: aCis Interlude C6 L2AttackableAI.thinkAttack() MAGE/HEALER/ARCHER flee when dist <= 60 + combinedCollision.
// Source lineage: net.sf.l2j.gameserver.ai.L2AttackableAI (aCis 382-stable equivalent).

// FLEE CHECK — Archers: flee when Rnd.get(4) <= 1; MAGE/HEALER fall through and always flee.
if (dist <= (60 + combinedCollision))
{
	switch (npc.getAiType())
	{
		case ARCHER:
			if (Rnd.get(4) > 1)
				break;
		case HEALER:
		case MAGE:
			// ... move 300 units away from target (or back to leader when minion far from leader) ...
			return;
	}
}