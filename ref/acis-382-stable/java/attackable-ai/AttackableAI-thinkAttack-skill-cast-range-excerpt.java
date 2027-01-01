// Pinned excerpt: aCis Interlude C6 L2AttackableAI.thinkAttack() attack-skill cast range selection + cast().
// Source lineage: net.sf.l2j.gameserver.ai.L2AttackableAI (aCis 382-stable equivalent).

// -------------------------------------------------------------------------------
// General attack skill - short range is checked, then long range.
defaultList = _skillrender.getShortRangeSkills();
if (!defaultList.isEmpty() && dist <= 150)
{
	final L2Skill skill = defaultList.get(Rnd.get(defaultList.size()));
	if (cast(skill, dist, skill.getCastRange()))
		return;
}
else
{
	defaultList = _skillrender.getLongRangeSkills();
	if (!defaultList.isEmpty() && dist > 150)
	{
		final L2Skill skill = defaultList.get(Rnd.get(defaultList.size()));
		if (cast(skill, dist, skill.getCastRange()))
			return;
	}
}

// cast(): hostile single-target damage paths require distance <= range (plus canSeeTarget).
if (GeoData.getInstance().canSeeTarget(caster, attackTarget) && !canAOE(sk) && !attackTarget.isDead() && distance <= range)
{
	clientStopMoving(null);
	caster.doCast(sk);
	return true;
}