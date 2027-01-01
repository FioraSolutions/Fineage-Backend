using System.Runtime.InteropServices;

namespace Fineage.LoadTest.Bot;

/// <summary>
/// Per zone-login cap on <see cref="Fineage.Net.Contract.NetOpcode.PickupRequest"/> writes.
/// Counts are never cleared by visibility/desync; only TTL expiry allows another attempt window.
/// </summary>
public sealed class BotSessionPickupGate
{
    public const int MaxSendsPerGroundObject = 2;
    public static readonly TimeSpan BlockTtl = TimeSpan.FromMinutes(10);

    readonly object _gate = new();
    readonly Dictionary<int, Entry> _byObject = new();

    public int WireSendCount(int groundObjectId)
    {
        lock (_gate)
            return _byObject.GetValueOrDefault(groundObjectId).SendCount;
    }

    public bool IsBlocked(int groundObjectId, DateTimeOffset now)
    {
        lock (_gate)
            return IsBlockedLocked(groundObjectId, now);
    }

    public bool TryAllowSend(int groundObjectId, DateTimeOffset now, out string blockReason)
    {
        blockReason = "";
        if (groundObjectId <= 0)
        {
            blockReason = "invalid ground object id";
            return false;
        }

        lock (_gate)
        {
            if (IsBlockedLocked(groundObjectId, now))
            {
                blockReason = "session pickup wire cap";
                return false;
            }

            ref Entry entry = ref CollectionsMarshal.GetValueRefOrAddDefault(_byObject, groundObjectId, out bool _);
            entry.SendCount++;
            if (entry.SendCount >= MaxSendsPerGroundObject)
                entry.BlockedUntil = now + BlockTtl;
            return true;
        }
    }

    bool IsBlockedLocked(int groundObjectId, DateTimeOffset now)
    {
        if (!_byObject.TryGetValue(groundObjectId, out Entry entry))
            return false;
        if (entry.BlockedUntil > now && entry.SendCount >= MaxSendsPerGroundObject)
            return true;
        if (entry.BlockedUntil <= now && entry.SendCount >= MaxSendsPerGroundObject)
        {
            _byObject.Remove(groundObjectId);
            return false;
        }

        return entry.SendCount >= MaxSendsPerGroundObject;
    }

    struct Entry
    {
        public int SendCount;
        public DateTimeOffset BlockedUntil;
    }
}