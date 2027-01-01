// Pinned from aCis_382_LATEST_STABLE:
// aCis_gameserver/java/net/sf/l2j/gameserver/model/actor/stat/PetStat.java

	@Override
	public int getMaxHp()
	{
		return (int) calcStat(Stats.MAX_HP, getActiveChar().getPetData().getMaxHp(), null, null);
	}

	@Override
	public int getPAtk(Creature target)
	{
		return (int) calcStat(Stats.POWER_ATTACK, getActiveChar().getPetData().getPAtk(), target, null);
	}