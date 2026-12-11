namespace ThreeKnightStorage.Domain.Constants;

public static class ShiftSwapConstants
{
    public const int DefaultCutoffHours = 12;
    public const int MaxNoteLength = 500;
}

public static class ShiftSwapStatusConstants
{
    public const string PendingPeer = "pending_peer";
    public const string PeerAccepted = "peer_accepted";
    public const string PeerRejected = "peer_rejected";
    public const string ManagerApproved = "manager_approved";
    public const string ManagerRejected = "manager_rejected";
    public const string Cancelled = "cancelled";

    public static readonly string[] All =
    {
        PendingPeer,
        PeerAccepted,
        PeerRejected,
        ManagerApproved,
        ManagerRejected,
        Cancelled
    };
}
