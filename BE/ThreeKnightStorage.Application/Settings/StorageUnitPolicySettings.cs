using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Settings;

/// <summary>
/// Configurable validation bounds for Manager storage-unit and floor-plan operations.
/// Externalized via appsettings / environment variables (zero magic numbers).
/// </summary>
public sealed class StorageUnitPolicySettings
{
    public const string SectionName = "StorageUnitPolicySettings";

    public decimal MinDimensionMeters { get; set; } = StorageUnitValidationConstants.DefaultMinDimensionMeters;
    public decimal MaxDimensionMeters { get; set; } = StorageUnitValidationConstants.DefaultMaxDimensionMeters;
    public decimal MinHeightMeters { get; set; } = StorageUnitValidationConstants.DefaultMinHeightMeters;
    public decimal MaxHeightMeters { get; set; } = StorageUnitValidationConstants.DefaultMaxHeightMeters;
    public decimal AreaConsistencyToleranceM2 { get; set; } = StorageUnitValidationConstants.DefaultAreaConsistencyToleranceM2;
    public decimal MaxMonthlyRate { get; set; } = StorageUnitValidationConstants.DefaultMaxMonthlyRate;

    public int MaxUnitCodeLength { get; set; } = StorageUnitValidationConstants.DefaultMaxUnitCodeLength;
    public int MaxLabelLength { get; set; } = StorageUnitValidationConstants.DefaultMaxLabelLength;
    public int MaxCategoryLength { get; set; } = StorageUnitValidationConstants.DefaultMaxCategoryLength;
    public int MaxNotesLength { get; set; } = StorageUnitValidationConstants.DefaultMaxNotesLength;
    public int MaxImageUrlLength { get; set; } = StorageUnitValidationConstants.DefaultMaxImageUrlLength;

    public decimal MaxMapCoordinate { get; set; } = StorageUnitValidationConstants.DefaultMaxMapCoordinate;
    public decimal MaxMapUnitDimension { get; set; } = StorageUnitValidationConstants.DefaultMaxMapUnitDimension;
}
