using ThreeKnightStorage.Domain.Common;

namespace ThreeKnightStorage.Domain.Errors;

public static class RentalErrors
{
    public static readonly Error CustomerNotFound =
        Error.NotFound("Rental.CustomerNotFound", "Customer profile was not found.");

    public static readonly Error AgreementNotFound =
        Error.NotFound("Rental.AgreementNotFound", "Rental agreement was not found or does not belong to you.");

    public static readonly Error AgreementNotCheckedIn =
        Error.Validation("Rental.NotCheckedIn", "Access credentials are only issued after check-in has been completed (BR-RSV-04).");

    public static readonly Error AccessSuspendedDueToOverdue =
        Error.Conflict("Rental.AccessSuspendedOverdue", "Access is currently suspended due to overdue payment exceeding 1 day (BR-REN-03). Please settle your balance.");

    public static readonly Error InvalidPinFormat =
        Error.Validation("Rental.InvalidPinFormat", "PIN must be exactly 6 numeric digits.");

    public static readonly Error PinTooSimple =
        Error.Validation("Rental.WeakPin", "PIN cannot be repeated or consecutive numbers (e.g. 111111, 123456, 654321).");

    public static readonly Error IncorrectCurrentPin =
        Error.Validation("Rental.InvalidCurrentPin", "The current PIN entered is incorrect.");

    public static readonly Error IncorrectPin =
        Error.Validation("Rental.IncorrectPin", "Mã PIN mở khóa không chính xác. Vui lòng kiểm tra lại.");

    public static readonly Error HandoverNotFound =
        Error.NotFound("Rental.HandoverNotFound", "Handover record was not found for this rental agreement.");

    public static readonly Error OutsideBusinessHours =
        Error.Conflict("Rental.OutsideBusinessHours", "Access is not available outside of facility business hours.");

    public static readonly Error TooManyFailedPinAttempts =
        Error.Conflict("Rental.PinLockout", "Too many incorrect PIN attempts. PIN change is temporarily locked for 15 minutes.");

    public static readonly Error MoveOutAlreadyRequested =
        Error.Conflict("Rental.MoveOutAlreadyRequested", "A move-out request is already pending or processed for this rental agreement.");

    public static readonly Error InvalidMoveOutDate =
        Error.Validation("Rental.InvalidMoveOutDate", "Requested move-out date cannot be earlier than today.");

    public static Error MoveOutDateExceedsEndDate(DateOnly agreementEndDate, DateOnly today) =>
        agreementEndDate >= today
            ? Error.Validation(
                "Rental.MoveOutDateExceedsEndDate",
                $"Ngày trả kho không được vượt quá ngày kết thúc hợp đồng ({agreementEndDate:dd/MM/yyyy}). Vui lòng gia hạn hợp đồng nếu bạn muốn tiếp tục thuê.")
            : Error.Validation(
                "Rental.MoveOutDateExceedsEndDate",
                $"Hợp đồng đã quá hạn từ ngày {agreementEndDate:dd/MM/yyyy}. Vui lòng chọn ngày trả kho là hôm nay ({today:dd/MM/yyyy}) hoặc gia hạn hợp đồng.");

    public static readonly Error MoveOutNotFound =
        Error.NotFound("Rental.MoveOutNotFound", "Move-out request was not found.");

    public static readonly Error InvalidRenewalMonths =
        Error.Validation("Rental.InvalidRenewalMonths", "Renewal months must be between 1 and 12.");

    public static readonly Error RenewalAlreadyPending =
        Error.Conflict("Rental.RenewalAlreadyPending", "A renewal request is already pending for this rental agreement.");

    public static readonly Error TransferBlockedByOverdueDebt =
        Error.Conflict("Rental.TransferBlockedByOverdueDebt", "Unit transfer cannot be requested while there is an outstanding debt or overdue invoice on this agreement.");

    public static readonly Error MemberNotFound =
        Error.NotFound("Rental.MemberNotFound", "Authorized access member was not found or has been revoked.");

    public static readonly Error EmptyMemberName =
        Error.Validation("Rental.EmptyMemberName", "Member full name is required.");

    public static readonly Error TransferLimitReached =
        Error.Conflict("Rental.TransferLimitReached", "Hợp đồng đã đạt giới hạn tối đa 2 lần chuyển kho.");

    public static Error TransferLimitReachedFor(int maxTransfers) =>
        maxTransfers <= 0
            ? Error.Conflict("Rental.TransferLimitReached", "Hệ thống hiện tạm ngưng hỗ trợ chuyển kho (giới hạn 0 lần/kỳ).")
            : Error.Conflict("Rental.TransferLimitReached", $"Hợp đồng đã đạt giới hạn tối đa {maxTransfers} lần chuyển kho.");

    public static readonly Error TargetUnitUnavailable =
        Error.Conflict("Rental.TargetUnitUnavailable", "Không còn ô kho trống cho loại kho đã chọn tại cơ sở này.");

    public static readonly Error TransferRequestAlreadyPending =
        Error.Conflict("Rental.TransferAlreadyPending", "A unit transfer request is already pending for this rental agreement.");

    public static readonly Error TargetUnitTypeNotFound =
        Error.NotFound("Rental.TargetUnitTypeNotFound", "Requested unit type was not found.");

    public static readonly Error TargetFacilityNotFound =
        Error.NotFound("Rental.TargetFacilityNotFound", "Requested facility was not found.");

    public static readonly Error InvalidTransferSchedule =
        Error.Validation("Rental.InvalidTransferSchedule", "Move-out and move-in dates must be ordered and no more than 7 days apart.");

    public static Error InvalidTransferScheduleFor(int maxTransitDays) =>
        Error.Validation("Rental.InvalidTransferSchedule", $"Move-out and move-in dates must be ordered and no more than {maxTransitDays} days apart.");

    public static readonly Error TransferRequestNotFound =
        Error.NotFound("Rental.TransferRequestNotFound", "Transfer request was not found or does not belong to you.");

    public static readonly Error TransferRescheduleLimitReached =
        Error.Conflict("Rental.TransferRescheduleLimitReached", "You have already used the maximum of 2 transfer reschedules.");

    public static Error TransferRescheduleLimitReachedFor(int maxReschedules) =>
        Error.Conflict("Rental.TransferRescheduleLimitReached", $"You have already used the maximum of {maxReschedules} transfer reschedules.");

    public static readonly Error TransferRescheduleDeadlinePassed =
        Error.Conflict("Rental.TransferRescheduleDeadlinePassed", "Transfer dates can only be changed at least 24 hours before the currently scheduled date.");

    public static Error TransferRescheduleDeadlinePassedFor(int cutoffHours) =>
        Error.Conflict("Rental.TransferRescheduleDeadlinePassed", $"Transfer dates can only be changed at least {cutoffHours} hours before the currently scheduled date.");

    public static readonly Error TransferMoveOutAlreadyConfirmed =
        Error.Conflict("Rental.TransferMoveOutAlreadyConfirmed", "The move-out has already been confirmed and its date can no longer be changed.");

    public static readonly Error CannotCancelActiveTransfer =
        Error.Conflict("Rental.CannotCancelActiveTransfer", "Chỉ có thể hủy yêu cầu chuyển kho khi đang chờ thanh toán.");

    public static readonly Error CannotCancelActiveRenewal =
        Error.Conflict("Rental.CannotCancelActiveRenewal", "Chỉ có thể hủy yêu cầu gia hạn khi đang chờ thanh toán.");

    public static readonly Error CannotCancelPaidInvoice =
        Error.Conflict("Rental.CannotCancelPaidInvoice", "Không thể hủy hóa đơn đã thanh toán.");

    public static readonly Error CannotCancelPenaltyInvoice =
        Error.Conflict("Rental.CannotCancelPenaltyInvoice", "Không thể tự ý hủy hóa đơn phạt hoặc chi phí hư hại. Vui lòng liên hệ Quản lý cơ sở.");

    public static readonly Error RenewalNotFound =
        Error.NotFound("Rental.RenewalNotFound", "Renewal request was not found or does not belong to you.");

    public static readonly Error InvoiceNotFound =
        Error.NotFound("Rental.InvoiceNotFound", "Invoice was not found or does not belong to you.");

    public static readonly Error EmptyTransferReason =
        Error.Validation("Rental.EmptyTransferReason", "Transfer reason is required.");

    public static readonly Error TargetFacilityRateNotFound =
        Error.Validation("Rental.TargetFacilityRateNotFound", "Cơ sở đích chưa có biểu giá hiệu lực cho loại kho và ngày áp dụng đã chọn.");

    public static readonly Error TransferSupportTicketNotFound =
        Error.NotFound("Rental.TransferSupportTicketNotFound", "Support ticket liên kết cho yêu cầu chuyển cơ sở không tồn tại hoặc không thuộc quyền sở hữu của bạn.");

    public static readonly Error InvalidTransferSupportTicket =
        Error.Validation("Rental.InvalidTransferSupportTicket", "Support ticket liên kết phải thuộc cùng hợp đồng, cơ sở hiện tại và chưa bị đóng/hủy.");

    public static readonly Error TransferProcessingFeeNotConfigured =
        Error.Validation("Rental.TransferProcessingFeeNotConfigured", "Chưa có biểu phí xử lý chuyển cơ sở đang hiệu lực cho ngày áp dụng đã chọn.");

    public static readonly Error CleaningPolicyNotConfigured =
        Error.Validation("Rental.CleaningPolicyNotConfigured", "Chính sách hợp đồng chưa khai báo rõ quy tắc thu hay miễn phí vệ sinh cơ bản kho cũ.");

    public static readonly Error CleaningFeeNotConfigured =
        Error.Validation("Rental.CleaningFeeNotConfigured", "Hợp đồng yêu cầu thu phí vệ sinh kho cũ nhưng chưa có biểu phí hiệu lực cho loại kho cũ.");

    public static readonly Error TransferFeeAcceptanceRequired =
        Error.Conflict("Rental.TransferFeeAcceptanceRequired", "Khách hàng phải xem báo giá tách dòng và chấp thuận mức phí trước khi phê duyệt hoặc thu tiền.");

    public static readonly Error TransferNotApprovedForPayment =
        Error.Conflict("Rental.TransferNotApprovedForPayment", "Yêu cầu chuyển kho chưa được khách chấp thuận và Manager phê duyệt nên chưa thể thu phí.");

    public static readonly Error AccessForbidden =
        Error.Forbidden("Rental.AccessForbidden", "You do not have permission to access this rental agreement.");

    public static readonly Error AgreementNotActive =
        Error.Conflict("Rental.AgreementNotActive", "This operation requires an active rental agreement.");

    public static readonly Error AgreementDefaultedCannotRenew =
        Error.Conflict("Rental.AgreementDefaultedCannotRenew", "Hợp đồng đã chuyển sang trạng thái quá hạn nghiêm trọng (>30 ngày) và đang chờ thanh lý, không thể tự gia hạn trực tuyến. Vui lòng liên hệ quản lý cơ sở.");

    public static readonly Error AccessPointNotFound =
        Error.Validation("Rental.AccessPointNotFound", "Access point was not found for this agreement's facility.");

    public static readonly Error InvalidAuthorizedMemberWindow =
        Error.Validation("Rental.InvalidAuthorizedMemberWindow", "Authorized member validity end time must be in the future.");
}
