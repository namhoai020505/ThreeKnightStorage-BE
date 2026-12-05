using SelfStorageSystem.Domain.Constants;

namespace SelfStorageSystem.Application.Settings;

public class OperationsAnalyticsSettings
{
    public const string SectionName = "OperationsAnalyticsSettings";

    public int DefaultLookbackDays { get; set; } = PeakAccessAnalyticsConstants.DefaultLookbackDays;
    public int MaxLookbackDays { get; set; } = PeakAccessAnalyticsConstants.MaxLookbackDays;
}
