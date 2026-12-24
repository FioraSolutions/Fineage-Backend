namespace Fineage.Zone;

/// <summary>How <see cref="ZoneSession"/> should treat a refused <c>EnterWorld</c> (#1422).</summary>
internal enum EnterFailureKind
{
    None = 0,
    /// <summary>Client may remain in <c>CharacterSelected</c> and retry enter after the condition clears.</summary>
    Retryable = 1,
    /// <summary>Account/session ownership was lost (fence supersede). Connection must not retry without re-auth.</summary>
    OwnershipLost = 2,
}

internal static class ZoneEnterFailure
{
    public const string RetryableClientMessage = "Could not enter world. Try again.";
    public const string OwnershipLostClientMessage =
        "This connection is no longer authorized for this character. Sign in again.";

    public static void Clear(ZoneSession session)
    {
        session.EnterFailureKind = EnterFailureKind.None;
        session.EnterRefusal = null;
    }

    public static void SetRetryable(ZoneSession session, string logDetail)
    {
        session.EnterFailureKind = EnterFailureKind.Retryable;
        session.EnterRefusal = logDetail;
    }

    public static void SetOwnershipLost(ZoneSession session, string logDetail)
    {
        session.EnterFailureKind = EnterFailureKind.OwnershipLost;
        session.EnterRefusal = logDetail;
    }

    public static string ClientMessage(ZoneSession session) =>
        session.EnterFailureKind switch
        {
            EnterFailureKind.Retryable => RetryableClientMessage,
            _ => OwnershipLostClientMessage,
        };

    public static bool DisconnectSocket(ZoneSession session) =>
        session.EnterFailureKind != EnterFailureKind.Retryable;
}