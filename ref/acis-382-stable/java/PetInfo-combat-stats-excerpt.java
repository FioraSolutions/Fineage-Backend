// Pinned from aCis_382_LATEST_STABLE:
// aCis_gameserver/java/net/sf/l2j/gameserver/network/serverpackets/PetInfo.java
// (owner pet window combat stats — same pipeline as combat via Creature/getStat)

		writeD(_summon.getPAtk(null)); // patk
		writeD(_summon.getPDef(null)); // pdef
		writeD(_summon.getMAtk(null, null)); // matk
		writeD(_summon.getMDef(null, null)); // mdef
		writeD(_summon.getAccuracy()); // accuracy
		writeD(_summon.getEvasionRate(null)); // evasion
		writeD(_summon.getCriticalHit(null, null)); // critical
		writeD(_summon.getStat().getMoveSpeed()); // speed
		writeD(_summon.getPAtkSpd()); // atkspeed
		writeD(_summon.getMAtkSpd()); // casting speed