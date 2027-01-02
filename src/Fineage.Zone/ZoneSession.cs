using Fineage.Accounts;
using Fineage.Zone.Net;

namespace Fineage.Zone;

public sealed class ZoneSession
{
    public ZoneSession()
    {
    }

    public int ObjectId { get; private set; }
    public string Account { get; private set; } = "";
    /// <summary>Stable limiter key from the zone TCP peer, set at auth.</summary>
    public string ClientIpKey { get; internal set; } = "";
    /// <summary>/24 (v4) or /64 (v6) subnet key from the zone TCP peer, set at auth.</summary>
    public string ClientSubnetKey { get; internal set; } = "";
    public string Name { get; private set; } = "";
    public int ClassId { get; private set; }
    /// <summary>From handoff claims; used when store lag would otherwise default race to Human.</summary>
    public int Race { get; private set; }
    public int Sex { get; private set; }
    public int WireSessionId { get; set; }

    /// <summary>Account session lease fence from zone auth (SEC-4). Required for durable character writes.</summary>
    public AccountSessionFence SessionFence { get; private set; }

    public bool HasValidSessionFence => SessionFence.IsValid;

    internal void SetSessionFence(AccountSessionFence fence)
    {
        if (!fence.IsValid)
            throw new ArgumentException("session fence is invalid", nameof(fence));
        SessionFence = fence;
    }

    /// <summary>Logout after a handoff takeover: durable writes use the offline fence path (store default fence).</summary>
    internal void ClearSessionFenceForEvictFlush() => SessionFence = default;
    public ushort LastPacketId { get; set; }
    internal bool FailureRecorded { get; set; }
    public bool InWorld { get; internal set; }

    /// <summary>
    /// Retail Net enter: <c>TeleportToLocation</c> defers <c>onTeleported</c> until <c>Appearing</c>.
    /// Bench / handoff tests leave this false so server relocates complete immediately.
    /// </summary>
    internal bool AwaitClientAppearingAfterTeleport { get; set; }

    public int X { get; internal set; }
    public int Y { get; internal set; }
    public int Z { get; internal set; }
    public int SelectedTargetId { get; set; }

    /// <summary>
    /// The trainer NPC whose window this player last opened. It lives on the session, not the world:
    /// a single world-wide value let one player opening a trainer decide which NPC answered
    /// <b>everyone's</b> learn-skill request until someone else opened a window.
    /// </summary>
    public int TrainerNpcId { get; set; }

    /// <summary>Lottery numbers picked on the ticket seller's button page (Mobius <c>Player.getLoto</c>), 0 = empty.</summary>
    public int[] LotoPicks { get; } = new int[5];

    /// <summary>
    /// GM click-teleport mode (Mobius <c>Player.getTeleMode()</c>, Player.java: <c>setTeleMode</c>):
    /// 0 = off, 1 = teleport to the clicked point, 2 = demonic (sealed) variant. Armed by
    /// <c>admin_teleto</c> / <c>admin_instant_move</c>; consumed by the next ground-click move.
    /// </summary>
    public int TeleMode { get; set; }

    /// <summary>Mobius <c>Player.getRaceTicket(0)</c>: selected lane 1–8, 0 unset.</summary>
    public int RaceTicketLane { get; set; }

    /// <summary>Mobius <c>Player.getRaceTicket(1)</c>: ticket price tier 1–8, 0 unset.</summary>
    public int RaceTicketPriceIndex { get; set; }

    /// <summary>Unix milliseconds of the last accepted say. 0 means this session has not spoken.</summary>
    public long LastChatUnixMs { get; set; }

    /// <summary>Mobius FloodProtectors HERO_VOICE: last accepted hero-channel line (10 s window).</summary>
    public long LastHeroVoiceUnixMs { get; set; }

    /// <summary>Mobius chat ban (PunishmentType.CHAT_BAN): unix ms until which banned channels are refused; 0 = none.</summary>
    public long ChatBannedUntilUnixMs { get; set; }

    /// <summary>
    /// Player language for this character session. Copied from the account at enter, or from the
    /// EnterWorld tail when the client sends one. Defaults to <c>en</c>.
    /// </summary>
    public string Language { get; private set; } = Fineage.Game.L10n.PlayerLocale.Default;

    /// <summary>Off-thread item list for the in-flight enter burst; cleared after CommitEnter.</summary>
    internal EnterSelfPrepare? PendingEnterSelfPrepare { get; set; }

    /// <summary>Self enter frames built off the simulation thread. Cleared after CommitEnter.</summary>
    internal EnterProjection? PendingEnterProjection { get; set; }

    /// <summary>Detailed log reason the last enter was refused (never sent to clients).</summary>
    internal string? EnterRefusal { get; set; }

    internal EnterFailureKind EnterFailureKind { get; set; }

    /// <summary>
    /// Actions of the HTML pages last sent to this player, by Mobius scope, with their origin object id
    /// (Mobius <c>Player._htmlActionCaches</c>/<c>_htmlActionOriginObjectIds</c>, Player.java:707,716).
    /// A bypass is only dispatched when it was shown here (Player.validateHtmlAction).
    /// </summary>
    public Fineage.Zone.NpcHtml.HtmlActionCache HtmlActions { get; } = new();

    public bool Bound => ObjectId != 0;

    public void SetLanguage(string? language) =>
        Language = Fineage.Game.L10n.PlayerLocale.Normalize(language);

    public void Bind(int objectId, string account, string name, int classId, int race = 0, int sex = 0)
    {
        ObjectId = objectId;
        Account = account;
        Name = name;
        ClassId = classId;
        Race = race;
        Sex = sex;
        InWorld = false;
    }

    public void BindAuth(
        int objectId,
        string account,
        string name,
        int classId,
        AccountSessionFence fence,
        int race = 0,
        int sex = 0)
    {
        Bind(objectId, account, name, classId, race, sex);
        SetSessionFence(fence);
    }

    /// <summary>Mobius <c>setClassId</c> after a village-master transfer.</summary>
    internal void ChangeClass(int classId) => ClassId = classId;

    internal void NoteForLog(string account)
    {
        if (!string.IsNullOrEmpty(account))
            Account = account;
    }

    /// <summary>
    /// Back to the character lobby. The account stays on this connection; the character binding does not.
    /// </summary>
    public void ReturnToLobby()
    {
        ObjectId = 0;
        Name = "";
        ClassId = 0;
        Race = 0;
        Sex = 0;
        SessionFence = default;
        InWorld = false;
        AwaitClientAppearingAfterTeleport = false;
        SelectedTargetId = 0;
        TrainerNpcId = 0;
        TeleMode = 0;
        HtmlActions.ClearAll();
    }

    public void Clear()
    {
        ObjectId = 0;
        Account = "";
        ClientIpKey = "";
        ClientSubnetKey = "";
        Name = "";
        ClassId = 0;
        Race = 0;
        Sex = 0;
        SessionFence = default;
        InWorld = false;
        AwaitClientAppearingAfterTeleport = false;
        SelectedTargetId = 0;
        TrainerNpcId = 0;
        TeleMode = 0;
        RaceTicketLane = 0;
        RaceTicketPriceIndex = 0;
        HtmlActions.ClearAll();
        LastChatUnixMs = 0;
        LastHeroVoiceUnixMs = 0;
        Language = Fineage.Game.L10n.PlayerLocale.Default;
    }
}
