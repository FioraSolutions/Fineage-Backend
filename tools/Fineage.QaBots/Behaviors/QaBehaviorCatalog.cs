namespace Fineage.QaBots.Behaviors;

public static class QaBehaviorCatalog
{
    static readonly Dictionary<string, IQaBehavior> Behaviors = new(StringComparer.OrdinalIgnoreCase)
    {
        [new MoveToBehavior().Name] = new MoveToBehavior(),
        [new FightNpcBehavior().Name] = new FightNpcBehavior(),
        [new LootGroundBehavior().Name] = new LootGroundBehavior(),
        [new EquipItemBehavior().Name] = new EquipItemBehavior(),
        [new RestBehavior().Name] = new RestBehavior(),
        [new RelogBehavior().Name] = new RelogBehavior(),
        [new AssertPersistedBehavior().Name] = new AssertPersistedBehavior(),
        [new QuestDialogBehavior().Name] = new QuestDialogBehavior(),
        [new AssertQuestBehavior().Name] = new AssertQuestBehavior(),
        [new GrindLevelBehavior().Name] = new GrindLevelBehavior(),
        [new SkillRotationBehavior().Name] = new SkillRotationBehavior(),
        [new SkillWeaponRefusalBehavior().Name] = new SkillWeaponRefusalBehavior(),
        [new AssertAcisSkillsBehavior().Name] = new AssertAcisSkillsBehavior(),
    };

    public static IQaBehavior Resolve(string name) =>
        Behaviors.TryGetValue(name, out var behavior)
            ? behavior
            : throw new InvalidOperationException($"unknown QA behavior '{name}'");
}