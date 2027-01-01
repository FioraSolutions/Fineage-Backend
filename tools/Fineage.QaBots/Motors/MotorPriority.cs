namespace Fineage.QaBots.Motors;

/// <summary>Higher numeric value preempts lower. Only one motor runs at a time.</summary>
public enum MotorPriority : byte
{
    Goal = 0,
    BagFullOrNoShots = 10,
    Rest = 20,
    LootOwnDrops = 30,
    ReactiveDefense = 40,
    Dead = 50,
}