namespace ThreeKnightStorage.Domain.Constants;

/// <summary>
/// Domain constants & schema-aligned defaults for unit handover and move-out photo evidence.
/// </summary>
public static class InspectionPhotoConstants
{
    public const int DefaultMinPreHandoverConditionPhotos = 1;
    public const int DefaultMinDamageEvidencePhotosOnMoveOut = 1;
    public const int DefaultMaxPhotosPerInspection = 12;
    public const int DefaultMaxPhotoUrlLength = 255;

    public const string HandoverPhotoItemPrefix = "Ảnh hiện trạng bàn giao";
    public const string MoveOutPhotoItemPrefix = "Ảnh bằng chứng trả kho";
    public const string CleanMoveOutPhotoItemPrefix = "Ảnh hiện trạng trả kho";
    public const string RelativeUploadPrefix = "/uploads/";
}
