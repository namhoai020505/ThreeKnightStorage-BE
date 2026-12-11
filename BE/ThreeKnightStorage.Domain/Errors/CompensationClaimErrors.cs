using ThreeKnightStorage.Domain.Common;

namespace ThreeKnightStorage.Domain.Errors;

public static class CompensationClaimErrors
{
    public static readonly Error NotFound =
        Error.NotFound("CompensationClaim.NotFound", "Không tìm thấy hồ sơ yêu cầu bồi thường.");

    public static readonly Error AgreementNotFound =
        Error.NotFound("CompensationClaim.AgreementNotFound", "Không tìm thấy hợp đồng thuê thuộc tài khoản của bạn.");

    public static readonly Error TicketNotFound =
        Error.NotFound("CompensationClaim.TicketNotFound", "Không tìm thấy ticket hỗ trợ liên kết.");

    public static readonly Error TicketAgreementMismatch =
        Error.Validation("CompensationClaim.TicketAgreementMismatch", "Ticket hỗ trợ không khớp với hợp đồng hoặc cơ sở của hồ sơ bồi thường.");

    public static readonly Error StorageUnitMismatch =
        Error.Validation("CompensationClaim.StorageUnitMismatch", "Ô kho được chọn không thuộc cơ sở của hợp đồng.");

    public static readonly Error StoredItemNotFound =
        Error.NotFound("CompensationClaim.StoredItemNotFound", "Không tìm thấy tài sản lưu kho thuộc hợp đồng này.");

    public static readonly Error InspectionNotFound =
        Error.NotFound("CompensationClaim.InspectionNotFound", "Không tìm thấy biên bản kiểm tra thuộc hợp đồng và cơ sở này.");

    public static readonly Error InvoiceNotFound =
        Error.NotFound("CompensationClaim.InvoiceNotFound", "Không tìm thấy hóa đơn nghĩa vụ tài chính để đề xuất cấn trừ.");

    public static readonly Error InvoiceAgreementMismatch =
        Error.Validation("CompensationClaim.InvoiceAgreementMismatch", "Hóa đơn cấn trừ không thuộc khách hàng hoặc hợp đồng của hồ sơ bồi thường.");

    public static readonly Error NotAssignedToFacility =
        Error.Forbidden("CompensationClaim.NotAssignedToFacility", "Bạn không có quyền truy cập hồ sơ bồi thường của cơ sở này.");

    public static readonly Error InvalidTitle =
        Error.Validation("CompensationClaim.InvalidTitle", "Tiêu đề hồ sơ bồi thường là bắt buộc và không vượt quá 200 ký tự.");

    public static readonly Error InvalidDescription =
        Error.Validation("CompensationClaim.InvalidDescription", "Mô tả sự cố là bắt buộc và không vượt quá 2000 ký tự.");

    public static readonly Error InvalidAmount =
        Error.Validation("CompensationClaim.InvalidAmount", "Số tiền phải lớn hơn hoặc bằng 0.");

    public static readonly Error InvalidOffsetProposedAmount =
        Error.Validation("CompensationClaim.InvalidOffsetProposedAmount", "Số tiền đề xuất cấn trừ phải lớn hơn 0.");

    public static readonly Error OffsetRequiresAssessedAmount =
        Error.Validation("CompensationClaim.OffsetRequiresAssessedAmount", "Cần nhập mức đánh giá thủ công trước khi đề xuất số tiền cấn trừ.");

    public static readonly Error OffsetExceedsAssessedAmount =
        Error.Validation("CompensationClaim.OffsetExceedsAssessedAmount", "Số tiền đề xuất cấn trừ không được vượt quá mức đánh giá hiện tại.");

    public static readonly Error InvalidCurrency =
        Error.Validation("CompensationClaim.InvalidCurrency", "Mã tiền tệ phải gồm đúng 3 ký tự in hoa (ví dụ: VND).");

    public static readonly Error InvalidItemName =
        Error.Validation("CompensationClaim.InvalidItemName", "Tên tài sản yêu cầu bồi thường là bắt buộc và không vượt quá 255 ký tự.");

    public static readonly Error InvalidItemQuantity =
        Error.Validation("CompensationClaim.InvalidItemQuantity", "Số lượng tài sản yêu cầu bồi thường phải lớn hơn 0.");

    public static readonly Error InvalidEvidenceTitle =
        Error.Validation("CompensationClaim.InvalidEvidenceTitle", "Tiêu đề chứng cứ là bắt buộc và không vượt quá 200 ký tự.");

    public static readonly Error InvalidEvidenceFileName =
        Error.Validation("CompensationClaim.InvalidEvidenceFileName", "Tên tệp chứng cứ là bắt buộc và không vượt quá 255 ký tự.");

    public static readonly Error InvalidEvidenceMimeType =
        Error.Validation("CompensationClaim.InvalidEvidenceMimeType", "Định dạng MIME của tệp chứng cứ là bắt buộc.");

    public static readonly Error InvalidEvidenceUrl =
        Error.Validation("CompensationClaim.InvalidEvidenceUrl", "Đường dẫn chứng cứ không hợp lệ (chỉ chấp nhận URL http/https hoặc đường dẫn tương đối bắt đầu bằng '/').");

    public static readonly Error InvalidEvidenceFileSize =
        Error.Validation("CompensationClaim.InvalidEvidenceFileSize", "Dung lượng tệp chứng cứ phải lớn hơn 0 byte.");

    public static readonly Error InvalidDocumentType =
        Error.Validation("CompensationClaim.InvalidDocumentType", "Loại tài liệu chứng cứ không hợp lệ.");

    public static readonly Error InvalidIncidentSummary =
        Error.Validation("CompensationClaim.InvalidIncidentSummary", "Tóm tắt biên bản hiện trường là bắt buộc và không vượt quá 500 ký tự.");

    public static readonly Error InvalidRootCause =
        Error.Validation("CompensationClaim.InvalidRootCause", "Tóm tắt kết quả xác minh nguyên nhân là bắt buộc và không vượt quá 1000 ký tự.");

    public static readonly Error InvalidLiabilityFinding =
        Error.Validation("CompensationClaim.InvalidLiabilityFinding", "Phân loại trách nhiệm không hợp lệ.");

    public static readonly Error AssessedAmountRequiredForFinalQueue =
        Error.Validation("CompensationClaim.AssessedAmountRequiredForFinalQueue", "Vui lòng nhập mức đánh giá/đề xuất thủ công trước khi chuyển hồ sơ sang chờ duyệt cuối.");

    public static readonly Error InvalidStatusFilter =
        Error.Validation("CompensationClaim.InvalidStatusFilter", "Bộ lọc trạng thái hồ sơ bồi thường không hợp lệ.");

    public static readonly Error InvalidOffsetConsentFilter =
        Error.Validation("CompensationClaim.InvalidOffsetConsentFilter", "Bộ lọc trạng thái đồng thuận cấn trừ không hợp lệ.");

    public static readonly Error InvalidStatusForAction =
        Error.Conflict("CompensationClaim.InvalidStatusForAction", "Trạng thái hiện tại của hồ sơ bồi thường không cho phép thực hiện thao tác này.");

    public static readonly Error OffsetNotProposed =
        Error.Conflict("CompensationClaim.OffsetNotProposed", "Hồ sơ này hiện chưa có đề xuất cấn trừ cần khách hàng xác nhận đồng thuận.");

    public static readonly Error OffsetConsentAlreadyRecorded =
        Error.Conflict("CompensationClaim.OffsetConsentAlreadyRecorded", "Khách hàng đã phản hồi đồng thuận cấn trừ cho đề xuất hiện tại.");

    public static readonly Error NoteTooLong =
        Error.Validation("CompensationClaim.NoteTooLong", "Ghi chú vượt quá độ dài cho phép.");

    public static readonly Error InvalidFinalDecision =
        Error.Validation("CompensationClaim.InvalidFinalDecision", "Quyết định phải là một trong: approved, rejected, hoặc return_for_reassessment.");

    public static readonly Error DecisionNoteRequired =
        Error.Validation("CompensationClaim.DecisionNoteRequired", "Bắt buộc nhập lý do khi từ chối hoặc trả hồ sơ để đánh giá lại.");

    public static readonly Error OffsetConsentPending =
        Error.Conflict("CompensationClaim.OffsetConsentPending", "Khách hàng chưa phản hồi đồng thuận cấn trừ. Không thể phê duyệt cuối khi đề xuất cấn trừ đang chờ xác nhận.");

    public static readonly Error SelfApprovalNotAllowed =
        Error.Forbidden("CompensationClaim.SelfApprovalNotAllowed", "Người lập đánh giá/đề xuất không được tự phê duyệt tài chính cuối cùng (tách biệt nhiệm vụ).");

    public static readonly Error PayoutReferenceRequired =
        Error.Validation("CompensationClaim.PayoutReferenceRequired", "Bắt buộc nhập mã giao dịch / số chứng từ chi trả khi số tiền chi lớn hơn 0.");

    public static readonly Error InvalidPayoutReference =
        Error.Validation("CompensationClaim.InvalidPayoutReference", "Mã giao dịch chi trả không được vượt quá 120 ký tự.");

    public static readonly Error PayoutProofRequired =
        Error.Validation("CompensationClaim.PayoutProofRequired", "Bắt buộc đính kèm đường dẫn chứng từ hoặc tệp bằng chứng chi trả/quyết toán.");

    public static readonly Error PayoutExceedsAssessedAmount =
        Error.Validation("CompensationClaim.PayoutExceedsAssessedAmount", "Tổng số tiền chi thực tế cộng số cấn trừ đã đồng thuận không được vượt quá mức đánh giá đã được duyệt.");
}
