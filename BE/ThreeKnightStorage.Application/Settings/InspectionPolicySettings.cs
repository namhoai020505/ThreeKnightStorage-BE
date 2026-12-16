using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Settings;

/// <summary>
/// Externalized photo-evidence rules for check-in handover and move-out return inspections.
/// Configured via appsettings / environment variables (zero hardcoded thresholds).
/// </summary>
public sealed class InspectionPolicySettings
{
    public const string SectionName = "InspectionPolicySettings";

    public bool RequirePreHandoverConditionPhotos { get; set; } = true;
    public int MinPreHandoverConditionPhotos { get; set; } = InspectionPhotoConstants.DefaultMinPreHandoverConditionPhotos;

    public bool RequireDamageEvidencePhotosOnMoveOut { get; set; } = true;
    public int MinDamageEvidencePhotosOnMoveOut { get; set; } = InspectionPhotoConstants.DefaultMinDamageEvidencePhotosOnMoveOut;

    public int MaxPhotosPerInspection { get; set; } = InspectionPhotoConstants.DefaultMaxPhotosPerInspection;
    public int MaxPhotoUrlLength { get; set; } = InspectionPhotoConstants.DefaultMaxPhotoUrlLength;
}
