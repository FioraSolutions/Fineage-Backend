// Pinned from aCis_382_LATEST_STABLE — L2PcInstance.refreshExpertisePenalty
// Source: aCis_gameserver/java/net/sf/l2j/gameserver/model/actor/instance/L2PcInstance.java

/**
 * Refresh expertise level ; weapon got one rank, when armor got 4 ranks.<br>
 */
public void refreshExpertisePenalty()
{
	int armorPenalty = 0;
	boolean weaponPenalty = false;
	
	for (ItemInstance item : getInventory().getItems())
	{
		if (item != null && item.isEquipped() && item.getItemType() != EtcItemType.ARROW && item.getItem().getCrystalType().getId() > getExpertiseIndex())
		{
			if (item.isWeapon())
				weaponPenalty = true;
			else
				armorPenalty += (item.getItem().getBodyPart() == Item.SLOT_FULL_ARMOR) ? 2 : 1;
		}
	}
	
	armorPenalty = Math.min(armorPenalty, 4);
	
	if (_expertiseWeaponPenalty != weaponPenalty || _expertiseArmorPenalty != armorPenalty)
	{
		_expertiseWeaponPenalty = weaponPenalty;
		_expertiseArmorPenalty = armorPenalty;
		
		if (_expertiseWeaponPenalty || _expertiseArmorPenalty > 0)
			super.addSkill(SkillTable.getInstance().getInfo(4267, 1));
		else
			super.removeSkill(getKnownSkill(4267));
		
		sendSkillList();
		sendPacket(new EtcStatusUpdate(this));
		
		final ItemInstance weapon = getInventory().getPaperdollItem(Inventory.PAPERDOLL_RHAND);
		if (weapon != null)
		{
			if (_expertiseWeaponPenalty)
				ItemPassiveSkillsListener.getInstance().onUnequip(0, weapon, this);
			else
				ItemPassiveSkillsListener.getInstance().onEquip(0, weapon, this);
		}
	}
}