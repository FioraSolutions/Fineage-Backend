// Pinned from aCis 382-stable (Tryskell/acis_public @452cd109c3bce48416f74bba4daa8c3cf5dfc0a0)
// aCis_gameserver/java/net/sf/l2j/gameserver/model/actor/Player.java lines 1307-1374
package net.sf.l2j.gameserver.model.actor;

import net.sf.l2j.Config;
import net.sf.l2j.gameserver.enums.skills.Stats;
import net.sf.l2j.gameserver.data.SkillTable;

public abstract class PlayerMaxLoadWeightPin
{
	/**
	 * Weight Limit = (CON Modifier*69000)*Skills
	 * @return The max weight that the Player can load.
	 */
	public int getMaxLoad()
	{
		int con = getCON();
		if (con < 1)
			return 31000;
		
		if (con > 59)
			return 176000;
		
		double baseLoad = Math.pow(1.029993928, con) * 30495.627366;
		return (int) calcStat(Stats.MAX_LOAD, baseLoad * Config.ALT_WEIGHT_LIMIT, this, null);
	}
	
	public int getWeightPenalty()
	{
		return _curWeightPenalty;
	}
	
	/**
	 * Update the overloaded status of the Player.
	 */
	public void refreshOverloaded()
	{
		int maxLoad = getMaxLoad();
		if (maxLoad > 0)
		{
			int weightproc = getCurrentLoad() * 1000 / maxLoad;
			int newWeightPenalty;
			
			if (weightproc < 500)
				newWeightPenalty = 0;
			else if (weightproc < 666)
				newWeightPenalty = 1;
			else if (weightproc < 800)
				newWeightPenalty = 2;
			else if (weightproc < 1000)
				newWeightPenalty = 3;
			else
				newWeightPenalty = 4;
			
			if (_curWeightPenalty != newWeightPenalty)
			{
				_curWeightPenalty = newWeightPenalty;
				
				if (newWeightPenalty > 0)
				{
					addSkill(SkillTable.getInstance().getInfo(4270, newWeightPenalty), false);
					setIsOverloaded(getCurrentLoad() > maxLoad);
				}
				else
				{
					removeSkill(4270, false);
					setIsOverloaded(false);
				}
				
				sendPacket(new UserInfo(this));
				sendPacket(new EtcStatusUpdate(this));
				broadcastCharInfo();
			}
		}
	}

	int getCON() { throw new UnsupportedOperationException(); }
	int getCurrentLoad() { throw new UnsupportedOperationException(); }
	double calcStat(Stats stat, double base, Object self, Object target) { throw new UnsupportedOperationException(); }
	void addSkill(Object skill, boolean store) { }
	void removeSkill(int id, boolean store) { }
	void setIsOverloaded(boolean v) { }
	void sendPacket(Object p) { }
	void broadcastCharInfo() { }
	int _curWeightPenalty;
}