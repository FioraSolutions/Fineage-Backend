using Fineage.Accounts;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>
    /// Drop learned rows that belong to another profession's class skill tree (aCis / Mobius <c>setClassId</c> /
    /// <c>rewardSkills</c> after class change). Rows that no class tree owns (fishing, noble, hero, quest skills) stay.
    /// Rows in the character's <see cref="ClassCatalog.ParentChain"/> stay, including earlier classes in the same line.
    /// </summary>
    /// <returns>Skill ids removed from <see cref="ZoneEntity.LearnedSkills"/>.</returns>
    List<int> PruneForeignProfessionSkills(ZoneEntity player)
    {
        var removed = new List<int>();
        if (player.LearnedSkills.Count == 0)
            return removed;

        IReadOnlyList<int> chain = _game.Classes != null && _game.Classes.TryGet(player.ClassId, out _)
            ? _game.Classes.ParentChain(player.ClassId)
            : [player.ClassId];

        var ownTree = new HashSet<int>();
        foreach (int chainClassId in chain)
        {
            if (_game.SkillTrees.FindClass(chainClassId) is { } tree)
            {
                foreach (var entry in tree.Skills)
                    ownTree.Add(entry.SkillId);
            }
        }

        var anyClassTree = new HashSet<int>();
        foreach (var tree in _game.SkillTrees.Trees)
        {
            foreach (var entry in tree.Skills)
                anyClassTree.Add(entry.SkillId);
        }

        foreach (var (skillId, _) in player.LearnedSkills.ToList())
        {
            if (ownTree.Contains(skillId) || !anyClassTree.Contains(skillId))
                continue;
            player.LearnedSkills.Remove(skillId);
            removed.Add(skillId);
        }

        return removed;
    }

    /// <summary>Persist pruned rows and log when any foreign-profession skill left the book.</summary>
    void PersistPrunedProfessionSkills(ZoneSession session, ZoneEntity player, List<int> removed, string reason)
    {
        if (removed.Count == 0)
            return;

        _persist.ReplaceLearnedSkills(session,
            player.LearnedSkills.Select(kv => new StoredSkill(kv.Key, kv.Value)).ToList());
        ZoneLog.Info(
            $"class-change skill prune object={session.ObjectId} class={player.ClassId} level={player.Level} ({reason}): " +
            $"removed {removed.Count} other-profession rows [{string.Join(',', removed.Order())}]");
    }
}