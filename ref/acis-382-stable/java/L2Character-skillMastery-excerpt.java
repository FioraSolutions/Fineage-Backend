// Pinned excerpt: aCis 382 LATEST STABLE — skill reuse mastery roll (cast begin).
// Full class: aCis_gameserver/java/net/sf/l2j/gameserver/model/actor/L2Character.java
// Separate roll for buff duration: L2Skill.getEffects → env.setSkillMastery(Formulas.calcSkillMastery(...))

// ... cast begin, after reuseDelay scaled when !skill.isStaticReuse() ...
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