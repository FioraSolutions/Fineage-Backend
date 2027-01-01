// Pinned from aCis_382_LATEST_STABLE — PcStat grade-penalty stat hooks
// Source: aCis_gameserver/java/net/sf/l2j/gameserver/model/actor/stat/PcStat.java

public int getRunSpeed()
{
	// ... mount branch omitted ...
	int val = super.getRunSpeed();
	final int penalty = getActiveChar().getExpertiseArmorPenalty();
	if (penalty > 0)
		val *= Math.pow(0.84, penalty);
	return val;
}

public int getMAtkSpd()
{
	int val = super.getMAtkSpd();
	final int penalty = getActiveChar().getExpertiseArmorPenalty();
	if (penalty > 0)
		val *= Math.pow(0.84, penalty);
	return val;
}

public int getEvasionRate(L2Character target)
{
	int val = super.getEvasionRate(target);
	final int penalty = getActiveChar().getExpertiseArmorPenalty();
	if (penalty > 0)
		val -= (2 * penalty);
	return val;
}

public int getAccuracy()
{
	int val = super.getAccuracy();
	if (getActiveChar().getExpertiseWeaponPenalty())
		val -= 20;
	return val;
}