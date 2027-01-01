// Pinned from aCis_382_LATEST_STABLE:
// aCis_gameserver/java/net/sf/l2j/gameserver/model/actor/stat/PlayerStat.java
// (pet share overload used from L2Attackable.calculateRewards / Party.distributeXpAndSp)

	public boolean addExpAndSp(long addToExp, int addToSp, Map<Creature, RewardInfo> rewards)
	{
		// GM check concerning canGainExp().
		if (!getActiveChar().getAccessLevel().canGainExp())
			return false;
		
		// If this player has a pet, give the xp to the pet now (if any).
		if (getActiveChar().hasPet())
		{
			final Pet pet = (Pet) getActiveChar().getSummon();
			if (pet.getStat().getExp() <= (pet.getTemplate().getPetDataEntry(81).getMaxExp() + 10000) && !pet.isDead())
			{
				if (MathUtil.checkIfInShortRadius(Config.PARTY_RANGE, pet, getActiveChar(), true))
				{
					int ratio = pet.getPetData().getExpType();
					long petExp = 0;
					int petSp = 0;
					if (ratio == -1)
					{
						RewardInfo r = rewards.get(pet);
						RewardInfo reward = rewards.get(getActiveChar());
						if (r != null && reward != null)
						{
							double damageDoneByPet = ((double) (r.getDamage())) / reward.getDamage();
							petExp = (long) (addToExp * damageDoneByPet);
							petSp = (int) (addToSp * damageDoneByPet);
						}
					}
					else
					{
						// now adjust the max ratio to avoid the owner earning negative exp/sp
						if (ratio > 100)
							ratio = 100;
						
						petExp = Math.round(addToExp * (1 - (ratio / 100.0)));
						petSp = (int) Math.round(addToSp * (1 - (ratio / 100.0)));
					}
					
					addToExp -= petExp;
					addToSp -= petSp;
					pet.addExpAndSp(petExp, petSp);
				}
			}
		}
		return addExpAndSp(addToExp, addToSp);
	}