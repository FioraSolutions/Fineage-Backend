// Pinned excerpt: aCis 382 LATEST STABLE — skill reuse scaling at cast begin.
// Full class: aCis_gameserver/java/net/sf/l2j/gameserver/model/actor/L2Character.java
// Spirit-shot reuse interaction after effect: L2SkillDrain.java / handlers (setChargedShot(..., isStaticReuse())).

// Init the reuse time of the skill
int reuseDelay = skill.getReuseDelay();

if (!skill.isStaticReuse())
{
	reuseDelay *= calcStat(skill.isMagic() ? Stats.MAGIC_REUSE_RATE : Stats.P_REUSE, 1, null, null);
	reuseDelay *= 333.0 / (skill.isMagic() ? getMAtkSpd() : getPAtkSpd());
}

boolean skillMastery = Formulas.calcSkillMastery(this, skill);

if (reuseDelay > 30000 && !skillMastery)
	addTimeStamp(skill, reuseDelay);

if (reuseDelay > 10)
{
	if (skillMastery)
	{
		reuseDelay = 100;
		if (getActingPlayer() != null)
			getActingPlayer().sendPacket(SystemMessageId.SKILL_READY_TO_USE_AGAIN);
	}
	disableSkill(skill, reuseDelay);
}