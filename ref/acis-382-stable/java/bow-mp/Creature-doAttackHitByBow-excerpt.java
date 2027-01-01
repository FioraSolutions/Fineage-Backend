// Pinned excerpt: aCis_382_LATEST_STABLE Creature.doAttackHitByBow — one arrow per shot at swing start.
// Source: aCis_gameserver/java/net/sf/l2j/gameserver/model/actor/Creature.java (~744-754)
// L2Attackable extends Creature; NPC bow attacks do not pay MP (only reuse timing in the BOW branch above).

	private boolean doAttackHitByBow(Attack attack, Creature target, int sAtk, Weapon weapon)
	{
		int damage1 = 0;
		byte shld1 = 0;
		boolean crit1 = false;

		// Calculate if hit is missed or not
		boolean miss1 = Formulas.calcHitMiss(this, target);

		// Consume arrows
		reduceArrowCount();