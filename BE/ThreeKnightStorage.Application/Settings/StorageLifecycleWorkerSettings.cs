using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Settings;

public sealed class StorageLifecycleWorkerSettings
{
    public const string SectionName = "StorageLifecycleWorker";

    public bool Enabled { get; set; } = true;
    public int IntervalSeconds { get; set; } = RentalPolicyConstants.DefaultLifecycleWorkerIntervalSeconds;
    public int MinIntervalSeconds { get; set; } = RentalPolicyConstants.DefaultMinLifecycleWorkerIntervalSeconds;
    public int RecurringInvoiceLeadDays { get; set; } = RentalPolicyConstants.DefaultRecurringInvoiceLeadDays;
    public int RecurringInvoiceEndDateCutoffDays { get; set; } = RentalPolicyConstants.DefaultRecurringInvoiceEndDateCutoffDays;
    public int ExpiringSoonThresholdDays { get; set; } = RentalPolicyConstants.DefaultExpiringSoonThresholdDays;
    public int DefaultOverdueToDefaultedDays { get; set; } = RentalPolicyConstants.DefaultOverdueToDefaultedDays;
}
