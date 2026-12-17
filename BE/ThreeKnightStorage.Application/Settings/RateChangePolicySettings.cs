using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Settings;

public sealed class RateChangePolicySettings
{
    public const string SectionName = "RateChangePolicySettings";

    public int MinReasonLength { get; set; } = RateChangeRequestConstants.DefaultMinReasonLength;
    public int MaxReasonLength { get; set; } = RateChangeRequestConstants.DefaultMaxReasonLength;
    public int MinReviewNoteLength { get; set; } = RateChangeRequestConstants.DefaultMinReviewNoteLength;
    public int MaxReviewNoteLength { get; set; } = RateChangeRequestConstants.DefaultMaxReviewNoteLength;
    public bool AllowMultiplePendingPerUnitType { get; set; } = false;
    public bool AutoCloseOpenEndedRateOnApproval { get; set; } = true;
}
