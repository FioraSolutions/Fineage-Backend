namespace Fineage.Zone.Interest;

/// <summary>
/// One interest cell for the whole zone. Right while a zone is one village.
/// </summary>
public sealed class SingleCellAoi : IAoi
{
    readonly HashSet<int> _ids = [];

    public void Enter(int objectId, int x, int y) => _ids.Add(objectId);

    public void Move(int objectId, int x, int y)
    {
    }

    public void Leave(int objectId) => _ids.Remove(objectId);

    public IReadOnlyCollection<int> GetVisible(int objectId)
    {
        var visible = new List<int>(_ids.Count);
        CollectVisible(objectId, visible);
        return visible;
    }

    public void CollectVisible(int objectId, List<int> into)
    {
        foreach (int id in _ids)
        {
            if (id != objectId)
                into.Add(id);
        }
    }

    public bool CanSee(int observerObjectId, int targetObjectId)
    {
        if (observerObjectId == targetObjectId)
            return false;
        return _ids.Contains(observerObjectId) && _ids.Contains(targetObjectId);
    }

    public bool StillKnown(int objectId, int otherId) => _ids.Contains(objectId) && _ids.Contains(otherId);
}
