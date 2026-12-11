using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Settings;

public class OperationsAnalyticsSettings
{
    public const string SectionName = "OperationsAnalyticsSettings";

    public int DefaultLookbackDays { get; set; } = PeakAccessAnalyticsConstants.DefaultLookbackDays;
    public int MaxLookbackDays { get; set; } = PeakAccessAnalyticsConstants.MaxLookbackDays;
}
