// Pinned excerpt: aCis_382_LATEST_STABLE Creature.doAttack — player bow MP gate + consume (before doAttackHitByBow).
// Source: aCis_gameserver/java/net/sf/l2j/gameserver/model/actor/Creature.java (~571-605, ~633-634)
// Full file: http://svn.code.sf.net/p/l2jopensource/projects/Interlude/L2J_aCis/aCis_382_LATEST_STABLE/aCis_gameserver/java/net/sf/l2j/gameserver/model/actor/Creature.java

		// Bow checks.
		if (weaponItemType == WeaponType.BOW)
		{
			if (this instanceof Player)
			{
				// Equip needed arrows in left hand ; if it's not possible, cancel the action.
				if (!checkAndEquipArrows())
				{
					getAI().setIntention(IntentionType.IDLE);
					sendPacket(SystemMessage.getSystemMessage(SystemMessageId.NOT_ENOUGH_ARROWS));
					sendPacket(ActionFailed.STATIC_PACKET);
					return;
				}

				// Verify if the bow can be used. Cancel the action if the bow can't be re-use at this moment.
				if (_disableBowAttackEndTime > time)
				{
					ThreadPool.schedule(() -> getAI().notifyEvent(AiEventType.READY_TO_ACT), 100);
					sendPacket(ActionFailed.STATIC_PACKET);
					return;
				}

				// Verify if the Player owns enough MP. If not, stop the attack.
				final int mpConsume = weaponItem.getMpConsume();
				if (mpConsume > 0)
				{
					if (getCurrentMp() < mpConsume)
					{
						getAI().setIntention(IntentionType.IDLE);
						sendPacket(SystemMessage.getSystemMessage(SystemMessageId.NOT_ENOUGH_MP));
						sendPacket(ActionFailed.STATIC_PACKET);
						return;
					}
					getStatus().reduceMp(mpConsume);
				}
			}
			else if (this instanceof Npc)
			{
				if (_disableBowAttackEndTime > time)
					return;
			}
		}
		// ...
		switch (weaponItemType)
		{
			case BOW:
				hitted = doAttackHitByBow(attack, target, timeAtk, weaponItem);
				break;