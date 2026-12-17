using ThreeKnightStorage.Domain.Common;

namespace ThreeKnightStorage.Domain.Errors;

public static class StaffErrors
{
    public static readonly Error EmployeeProfileNotFound =
        Error.NotFound("Staff.EmployeeProfileNotFound", "Employee profile was not found for the authenticated user.");

    public static readonly Error FacilityNotFound =
        Error.NotFound("Staff.FacilityNotFound", "Facility was not found.");

    public static readonly Error StaffNotAssignedToFacility =
        Error.Forbidden("Staff.NotAssignedToFacility", "Nhân viên không có quyền truy cập dữ liệu tại cơ sở này.");

    public static readonly Error NotAssignedToFacility = StaffNotAssignedToFacility;

    public static readonly Error TaskNotFound =
        Error.NotFound("Staff.TaskNotFound", "Staff task was not found.");

    public static readonly Error ReservationNotFound =
        Error.NotFound("Staff.ReservationNotFound", "Reservation was not found.");

    public static readonly Error ReservationNotConfirmed =
        Error.Conflict("Staff.ReservationNotConfirmed", "Reservation must be in confirmed status to perform check-in and unit assignment.");

    public static readonly Error UnitNotFound =
        Error.NotFound("Staff.UnitNotFound", "Storage unit was not found.");

    public static readonly Error UnitNotAvailable =
        Error.Conflict("Staff.UnitNotAvailable", "Storage unit is not available for assignment.");

    public static readonly Error FacilityMismatch =
        Error.Validation("Staff.FacilityMismatch", "Selected storage unit does not belong to the reservation facility.");

    public static readonly Error UnitTypeMismatch =
        Error.Validation("Staff.UnitTypeMismatch", "Selected storage unit type does not match the reservation unit type.");

    public static readonly Error IdentityVerificationFailed =
        Error.Validation("Staff.IdentityVerificationFailed", "Customer identity verification must confirm full name match before check-in.");

    public static readonly Error IdentityNumberMismatch =
        Error.Validation("Staff.IdentityNumberMismatch", "Số CCCD nhân viên nhập không trùng khớp với số CCCD đã đăng ký của khách hàng.");

    public static readonly Error HandoverAlreadyExists =
        Error.Conflict("Staff.HandoverAlreadyExists", "Handover record has already been completed for this agreement/reservation.");

    public static readonly Error MoveOutNotFound =
        Error.NotFound("Staff.MoveOutNotFound", "Move-out request was not found.");

    public static readonly Error MoveOutNotSchedulable =
        Error.Validation("Staff.MoveOutNotSchedulable", "Move-out request is not in a valid status for inspection.");

    public static readonly Error ProposalNotFound =
        Error.NotFound("Staff.ProposalNotFound", "Ticket charge proposal was not found.");

    public static readonly Error ProposalAlreadyReviewed =
        Error.Conflict("Staff.ProposalAlreadyReviewed", "Ticket charge proposal has already been approved or rejected.");

    public static readonly Error InvalidStatus =
        Error.Validation("Staff.InvalidStatus", "Invalid status specified for this entity.");

    public static readonly Error ShiftAssignmentNotFound =
        Error.NotFound("Staff.ShiftAssignmentNotFound", "Shift assignment was not found for this employee.");

    public static readonly Error QrCodeInvalid =
        Error.Validation("Staff.QrCodeInvalid", "Scanned QR code is invalid or unrecognized.");

    public static readonly Error TransferNotReady =
        Error.Conflict("Staff.TransferNotReady", "Transfer has not been paid or is not ready for this handover action.");

    public static readonly Error TransferNotFound =
        Error.NotFound("Staff.TransferNotFound", "Unit transfer request was not found.");

    public static readonly Error TicketNotFound =
        Error.NotFound("Staff.TicketNotFound", "Support or logistics ticket was not found.");

    public static readonly Error AgreementNotFound =
        Error.NotFound("Staff.AgreementNotFound", "Rental agreement was not found.");

    public static readonly Error RateNotFound =
        Error.NotFound("Staff.RateNotFound", "No active pricing rate found for this unit type at the facility.");

    public static readonly Error InspectionNotFound =
        Error.NotFound("Staff.InspectionNotFound", "Move-out inspection was not found.");

    public static readonly Error RefundNotFound =
        Error.NotFound("Staff.RefundNotFound", "Refund record was not found.");

    public static readonly Error RefundAlreadyInBankTransferFlow =
        Error.Conflict("Staff.RefundAlreadyInBankTransferFlow", "Khoản hoàn cọc này đã chuyển sang luồng chuyển khoản ngân hàng do Facility Manager phụ trách. Nhân viên không thể chi tiền mặt tại quầy.");

    public static readonly Error RefundAlreadyCompleted =
        Error.Conflict("Staff.RefundAlreadyCompleted", "Khoản hoàn cọc này đã được hoàn tất trước đó.");

    public static readonly Error RefundAmountInvalid =
        Error.Validation("Staff.RefundAmountInvalid", "Số tiền hoàn cọc phải lớn hơn 0.");

    public static readonly Error AccessPointNotFound =
        Error.NotFound("Staff.AccessPointNotFound", "Access point was not found at your assigned facility.");

    public static readonly Error InvalidAccessEventResult =
        Error.Validation("Staff.InvalidAccessEventResult", "Access event result must be granted, denied, or error.");

    public static readonly Error FeeRuleNotEffective =
        Error.Validation(
            "Staff.FeeRuleNotEffective",
            "Biểu phí đã chọn chưa đến ngày áp dụng, đã hết hiệu lực hoặc không áp dụng tại cơ sở này.");

    public static Error HandoverConditionPhotosRequired(int minCount) =>
        Error.Validation(
            "Staff.HandoverConditionPhotosRequired",
            $"Nhân viên bắt buộc phải chụp/tải lên tối thiểu {minCount} ảnh tình trạng ô kho trước khi bàn giao (handover) để làm căn cứ đối chiếu khi nhận lại kho.");

    public static Error DamageEvidencePhotosRequired(int minCount) =>
        Error.Validation(
            "Staff.DamageEvidencePhotosRequired",
            $"Bắt buộc phải đính kèm tối thiểu {minCount} ảnh hiện trường làm bằng chứng khi ghi nhận hư hại / vệ sinh lúc nhận lại kho.");

    public static Error InvalidInspectionPhotoUrl(int maxLength) =>
        Error.Validation(
            "Staff.InvalidInspectionPhotoUrl",
            $"Đường dẫn hình ảnh kiểm tra không hợp lệ hoặc vượt quá {maxLength} ký tự (chỉ chấp nhận ảnh tải lên hệ thống /uploads/... hoặc URL http(s)://).");

    public static Error TooManyInspectionPhotos(int maxCount) =>
        Error.Validation(
            "Staff.TooManyInspectionPhotos",
            $"Số lượng ảnh kiểm tra không được vượt quá {maxCount} ảnh mỗi biên bản.");
}
