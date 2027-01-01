// Pinned from aCis_382_LATEST_STABLE:
// aCis_gameserver/java/net/sf/l2j/gameserver/model/actor/instance/L2PetInstance.java (FeedTask)

					if (isRunning() && isHungry())
						setWalking();
					else if (!isHungry() && !isRunning())
						setRunning();

// isHungry():
		return (getCurrentFed() < (getMaxFed() * 0.55));