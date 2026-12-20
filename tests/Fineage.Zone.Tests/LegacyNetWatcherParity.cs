using Fineage.Zone.World;

namespace Fineage.Zone.Tests;

/// <summary>
/// Pre-index full-player-scan audiences kept only for parity checks against <see cref="ZoneWorld.NetWatchersOf"/>.
/// </summary>
static class LegacyNetWatcherParity
{
    public static List<int> LegacyNetWatchersOf(ZoneWorld world, ZoneEntity subject)
    {
        List<int>? netWatchers = null;
        foreach (var watcher in world.Players())
        {
            if (watcher.Session == null)
                continue;
            if (!ReferenceEquals(watcher, subject) && !watcher.Knownlist.Contains(subject.ObjectId))
                continue;
            netWatchers ??= [];
            netWatchers.Add(watcher.ObjectId);
        }

        return netWatchers ?? [];
    }

    public static List<int> LegacyActorNetWatchers(ZoneWorld world, ZoneEntity actor, ZoneEntity? target = null)
    {
        List<int>? netWatchers = null;
        foreach (var watcher in world.Players())
        {
            if (watcher.Session == null)
                continue;
            bool cares = ReferenceEquals(watcher, actor) ||
                         (target != null && ReferenceEquals(watcher, target)) ||
                         watcher.Knownlist.Contains(actor.ObjectId);
            if (!cares)
                continue;
            netWatchers ??= [];
            netWatchers.Add(watcher.ObjectId);
        }

        return netWatchers ?? [];
    }
}