using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Enums;

namespace ThreeKnightStorage.Application.Settings;

public class NotificationTemplateConfig
{
    public string SubjectTemplate { get; set; } = string.Empty;
    public string BodyTemplate { get; set; } = string.Empty;
}

public class NotificationSettings
{
    public const string SectionName = "NotificationSettings";

    public int DefaultPageNumber { get; set; } = NotificationDefaults.DefaultPageNumber;
    public int DefaultPageSize { get; set; } = NotificationDefaults.DefaultPageSize;
    public int MaxPageSize { get; set; } = NotificationDefaults.MaxPageSize;
    public string DefaultChannel { get; set; } = NotificationChannel.InApp.ToDbValue();
    public string CultureName { get; set; } = NotificationDefaults.DefaultCultureName;
    public string DateFormat { get; set; } = NotificationDefaults.DefaultDateFormat;
    public string CurrencySuffix { get; set; } = NotificationDefaults.DefaultCurrencySuffix;

    // Customer pricing/fee broadcasts are OFF by default; promotion broadcasts are ON by default so all active customers learn about new vouchers.
    public bool NotifyCustomersOnRateChange { get; set; } = false;
    public bool ScopeRateNotificationsToFacilityCustomersOnly { get; set; } = true;

    public bool NotifyCustomersOnFeeRuleChange { get; set; } = false;
    public bool ScopeFeeNotificationsToFacilityCustomersOnly { get; set; } = true;

    public bool NotifyCustomersOnPromotionLaunched { get; set; } = true;
    public bool ScopePromotionNotificationsToFacilityCustomersOnly { get; set; } = false;
    public bool NotifyCustomersOnPolicyPublished { get; set; } = true;

    public bool NotifyInternalStaffOnPricingChange { get; set; } = true;
    public bool ScopeInternalPricingNotificationsToFacilityOnly { get; set; } = false;
    public bool NotifyInternalStaffOnPolicyChange { get; set; } = true;
    public bool NotifyInternalStaffOnPromotionChange { get; set; } = true;

    public bool NotifyDestinationFacilityOnCrossTransfer { get; set; } = true;
    public bool NotifySourceFacilityOnTransfer { get; set; } = true;

    public bool NotifyOnPaymentEvents { get; set; } = true;
    public bool NotifyFacilityOnPaidReservation { get; set; } = true;
    public bool NotifyOnCheckInCompleted { get; set; } = true;
    public bool NotifyFacilityOnMoveOutRequest { get; set; } = true;
    public bool NotifyOnInspectionAndAccessEvents { get; set; } = true;
    public bool NotifyOnUnitReassignment { get; set; } = true;
    public bool NotifyOnRefundEvents { get; set; } = true;
    public bool NotifyOnSupportTicketEvents { get; set; } = true;

    public string[] DestinationFacilityTransferRoles { get; set; } =
        NotificationDefaults.DefaultDestinationFacilityTransferRoles.ToArray();

    public string[] SourceFacilityTransferApprovalRoles { get; set; } =
        NotificationDefaults.DefaultSourceFacilityTransferApprovalRoles.ToArray();

    public string[] FacilityOperationsRoles { get; set; } =
        NotificationDefaults.DefaultFacilityOperationsRoles.ToArray();

    public string[] InternalPricingNotificationRoles { get; set; } =
        NotificationDefaults.DefaultFacilityOperationsRoles.ToArray();

    public string DefaultTransferRejectionReason { get; set; } = "Không đạt điều kiện phê duyệt.";
    public string PaymentSettledInstructionTemplate { get; set; } = "Chuyển kho hoàn tất sang ô {TargetUnitCode}, sẵn sàng nhận kho ngày {MoveInDate}.";
    public string PaymentPendingInstructionTemplate { get; set; } = "Vui lòng thanh toán {TotalAmount} trước khi hoàn tất chuyển sang ô {TargetUnitCode}.";
    public string DefaultAccessLockedReason { get; set; } = "Quyền truy cập mã PIN đã bị nhân viên tạm khóa do quá hạn.";
    public string DefaultTicketResolvedNote { get; set; } = "Hoàn tất xử lý yêu cầu hỗ trợ.";
    public string DefaultBankTargetLabel { get; set; } = "tài khoản ngân hàng đã đăng ký";
    public string RefundApprovedDecisionLabel { get; set; } = "đã được phê duyệt";
    public string RefundRejectedDecisionLabel { get; set; } = "chưa được chấp thuận";
    public string MoveOutInspectionRefundClauseTemplate { get; set; } = "Số tiền hoàn cọc dự kiến: {RefundAmount}.";
    public string MoveOutInspectionPenaltyClauseTemplate { get; set; } = "Phát sinh công nợ/hư hại vượt tiền cọc {PenaltyAmount}. Vui lòng thanh toán ngay trên hệ thống.";
    public string MoveOutInspectionCleanClause { get; set; } = "Kho đã được nghiệm thu trả kho hoàn tất.";
    public string DefaultOngoingPeriodLabel { get; set; } = "cho đến khi có thông báo mới";

    public Dictionary<string, string> FeeTypeLabels { get; set; } = CreateDefaultFeeTypeLabels();

    public Dictionary<string, string> PolicyTypeLabels { get; set; } = CreateDefaultPolicyTypeLabels();

    public Dictionary<string, NotificationTemplateConfig> Templates { get; set; } = CreateDefaultTemplates();

    public static Dictionary<string, string> CreateDefaultPolicyTypeLabels() => new(StringComparer.OrdinalIgnoreCase)
    {
        [OperationsConstants.PolicyTypeRentalTerms] = "Điều khoản thuê kho chung",
        [OperationsConstants.PolicyTypeDeposit] = "Chính sách đặt cọc",
        [OperationsConstants.PolicyTypeRenewal] = "Chính sách gia hạn hợp đồng",
        [OperationsConstants.PolicyTypeCancellation] = "Chính sách hủy đặt chỗ / hợp đồng",
        [OperationsConstants.PolicyTypeUnitReturn] = "Chính sách trả kho & vệ sinh",
        [OperationsConstants.PolicyTypeOverdue] = "Chính sách xử lý quá hạn",
        [OperationsConstants.PolicyTypeFeeWaiver] = "Chính sách miễn giảm phí",
        [OperationsConstants.PolicyTypeTransfer] = "Chính sách chuyển kho / chuyển cơ sở"
    };

    public static Dictionary<string, string> CreateDefaultFeeTypeLabels() => new(StringComparer.OrdinalIgnoreCase)
    {
        [OperationsConstants.TransferProcessingFeeType] = "Phí xử lý chuyển cơ sở",
        [OperationsConstants.CleaningFeeType] = "Phí vệ sinh kho cũ",
        [OperationsConstants.LateFeeType] = "Phí phạt trễ hạn",
        [FeeRuleTypeConstants.DamageFee] = "Phí hư hỏng tài sản",
        [FeeRuleTypeConstants.LostKeyFee] = "Phí mất chìa khóa / thẻ từ",
        [FeeRuleTypeConstants.MaintenanceFee] = "Phí bảo trì"
    };

    public static Dictionary<string, NotificationTemplateConfig> CreateDefaultTemplates() => new(StringComparer.OrdinalIgnoreCase)
    {
        [NotificationTemplateCodes.PriceRateUpdated] = new()
        {
            SubjectTemplate = "[Biểu giá mới] {FacilityName} - {UnitTypeName} áp dụng từ {EffectiveFrom}",
            BodyTemplate = "Giá thuê {UnitTypeName} tại {FacilityName} được cập nhật thành {MonthlyRate}/tháng (Cọc: {DepositAmount}, Phí giữ chỗ: {BookingFee}), áp dụng từ ngày {EffectiveFrom}{EffectiveToClause}."
        },
        [NotificationTemplateCodes.PriceRateUpdatedInternal] = new()
        {
            SubjectTemplate = "[Nội bộ - Đổi biểu giá] {FacilityName} - {UnitTypeName} hiệu lực {EffectiveFrom}",
            BodyTemplate = "Quản lý vận hành đã cập nhật giá thuê {UnitTypeName} tại {FacilityName} thành {MonthlyRate}/tháng (Cọc: {DepositAmount}, Phí giữ chỗ: {BookingFee}), áp dụng từ ngày {EffectiveFrom}{EffectiveToClause}. Nhân sự lưu ý cập nhật tư vấn khách hàng."
        },
        [NotificationTemplateCodes.RateChangeRequestSubmitted] = new()
        {
            SubjectTemplate = "[Đề xuất đổi giá #{RequestId}] {FacilityName} - {UnitTypeName}",
            BodyTemplate = "Quản lý cơ sở {RequesterName} ({FacilityName}) đề xuất đổi giá {UnitTypeName} từ {CurrentMonthlyRate} thành {ProposedMonthlyRate}/tháng (hiệu lực từ {EffectiveFrom}{EffectiveToClause}). Lý do: {Reason}"
        },
        [NotificationTemplateCodes.RateChangeRequestApproved] = new()
        {
            SubjectTemplate = "[Đã duyệt đổi giá #{RequestId}] {FacilityName} - {UnitTypeName}",
            BodyTemplate = "Quản lý vận hành đã phê duyệt và áp dụng đề xuất đổi giá {UnitTypeName} tại {FacilityName} thành {ProposedMonthlyRate}/tháng (hiệu lực từ {EffectiveFrom}{EffectiveToClause}).{ReviewNoteClause}"
        },
        [NotificationTemplateCodes.RateChangeRequestRejected] = new()
        {
            SubjectTemplate = "[Từ chối đổi giá #{RequestId}] {FacilityName} - {UnitTypeName}",
            BodyTemplate = "Đề xuất đổi giá {UnitTypeName} tại {FacilityName} ({ProposedMonthlyRate}/tháng) chưa được chấp thuận. Lý do từ chối: {ReviewNote}"
        },
        [NotificationTemplateCodes.FeeRuleUpdated] = new()
        {
            SubjectTemplate = "[Cập nhật biểu phí] {FeeLabel} áp dụng từ {EffectiveFrom}",
            BodyTemplate = "{FeeLabel} ({ScopeName}) được cập nhật thành {FeeValue}, áp dụng từ ngày {EffectiveFrom}{EffectiveToClause}. Lý do: {Reason}."
        },
        [NotificationTemplateCodes.FeeRuleUpdatedInternal] = new()
        {
            SubjectTemplate = "[Nội bộ - Đổi biểu phí] {FeeLabel} áp dụng từ {EffectiveFrom}",
            BodyTemplate = "Quản lý vận hành đã cập nhật {FeeLabel} ({ScopeName}) thành {FeeValue}, áp dụng từ ngày {EffectiveFrom}{EffectiveToClause}. Lý do: {Reason}. Quản lý và nhân viên lưu ý khi báo giá/đối soát."
        },
        [NotificationTemplateCodes.PriceRangeUpdatedInternal] = new()
        {
            SubjectTemplate = "[Nội bộ - Khung giá mới] {UnitTypeName} áp dụng từ {EffectiveFrom}",
            BodyTemplate = "Khung giá thuê loại kho {UnitTypeName} được cập nhật trong khoảng {MinMonthlyRate} - {MaxMonthlyRate}/tháng, hiệu lực từ {EffectiveFrom}{EffectiveToClause}."
        },
        [NotificationTemplateCodes.PolicyVersionPublishedCustomer] = new()
        {
            SubjectTemplate = "[Cập nhật chính sách] {PolicyLabel} ({Version}) áp dụng từ {EffectiveFrom}",
            BodyTemplate = "Hệ thống ban hành phiên bản {Version} cho {PolicyLabel}, hiệu lực từ ngày {EffectiveFrom}{EffectiveToClause}."
        },
        [NotificationTemplateCodes.PolicyVersionPublishedInternal] = new()
        {
            SubjectTemplate = "[Nội bộ - Chính sách mới] {PolicyLabel} ({Version}) hiệu lực {EffectiveFrom}",
            BodyTemplate = "Quản lý vận hành đã ban hành {PolicyLabel} phiên bản {Version}, áp dụng từ ngày {EffectiveFrom}{EffectiveToClause}. Toàn thể Quản lý & Nhân viên cơ sở cần nắm rõ khi vận hành."
        },
        [NotificationTemplateCodes.IncomingCrossFacilityTransferRequested] = new()
        {
            SubjectTemplate = "[Khách sắp chuyển đến #{TransferId}] Từ {FromFacilityName} -> {TargetFacilityName}",
            BodyTemplate = "Khách hàng {CustomerName} (HĐ {AgreementNo}) đã gửi yêu cầu chuyển từ {FromFacilityName} sang {TargetFacilityName} ({TargetUnitTypeName}), dự kiến nhận kho ngày {MoveInDate}."
        },
        [NotificationTemplateCodes.OutgoingTransferApprovalNeeded] = new()
        {
            SubjectTemplate = "[Yêu cầu chuyển kho #{TransferId}] Chờ duyệt từ {FromFacilityName}",
            BodyTemplate = "Khách hàng {CustomerName} (HĐ {AgreementNo}) yêu cầu chuyển từ ô {FromUnitCode} sang {TargetFacilityName} ({TargetUnitTypeName}) vào ngày {MoveOutDate}."
        },
        [NotificationTemplateCodes.TransferFeesAcceptedSource] = new()
        {
            SubjectTemplate = "[Đã đồng ý báo giá #{TransferId}] Khách {CustomerName} sẵn sàng để duyệt",
            BodyTemplate = "Khách hàng {CustomerName} (HĐ {AgreementNo}) đã chấp thuận tổng phí chuyển kho {TotalAmount}. Vui lòng xem xét phê duyệt."
        },
        [NotificationTemplateCodes.IncomingCrossFacilityTransferApproved] = new()
        {
            SubjectTemplate = "[Chuẩn bị đón khách #{TransferId}] Ô kho {TargetUnitCode} đã được duyệt chuyển đến",
            BodyTemplate = "Quản lý cơ sở nguồn đã duyệt yêu cầu chuyển cơ sở của {CustomerName} (HĐ {AgreementNo}) sang ô kho {TargetUnitCode} tại {TargetFacilityName}. Ngày dự kiến nhận kho: {MoveInDate}."
        },
        [NotificationTemplateCodes.IncomingCrossFacilityTransferRejected] = new()
        {
            SubjectTemplate = "[Hủy chuẩn bị chuyển đến #{TransferId}] Yêu cầu chuyển đến {TargetFacilityName} bị từ chối",
            BodyTemplate = "Yêu cầu chuyển cơ sở #{TransferId} của khách {CustomerName} (HĐ {AgreementNo}) đã bị từ chối. Lý do: {Reason}."
        },
        [NotificationTemplateCodes.IncomingCrossFacilityTransferCancelled] = new()
        {
            SubjectTemplate = "[Hủy chuyển đến #{TransferId}] Khách {CustomerName} đã hủy yêu cầu chuyển cơ sở",
            BodyTemplate = "Yêu cầu chuyển sang {TargetFacilityName} (#{TransferId}, HĐ {AgreementNo}) đã bị hủy/hết hạn giữ chỗ."
        },
        [NotificationTemplateCodes.IncomingCrossFacilityTransferCompleted] = new()
        {
            SubjectTemplate = "[Sẵn sàng bàn giao #{TransferId}] Khách {CustomerName} đã thanh toán chuyển sang {TargetUnitCode}",
            BodyTemplate = "Khách hàng {CustomerName} (HĐ {AgreementNo}) đã hoàn tất thanh toán phí chuyển từ {FromFacilityName} sang ô {TargetUnitCode} tại {TargetFacilityName}. Dự kiến bàn giao ngày {MoveInDate}."
        },
        [NotificationTemplateCodes.TransferApprovedCustomer] = new()
        {
            SubjectTemplate = "[Đã duyệt chuyển kho #{TransferId}] Ô kho mới: {TargetUnitCode}",
            BodyTemplate = "Yêu cầu chuyển kho sang {TargetFacilityName} ({TargetUnitCode}) đã được phê duyệt. {PaymentInstruction}"
        },
        [NotificationTemplateCodes.TransferRejectedCustomer] = new()
        {
            SubjectTemplate = "[Từ chối chuyển kho #{TransferId}] Yêu cầu chưa được duyệt",
            BodyTemplate = "Yêu cầu chuyển kho của HĐ {AgreementNo} chưa được chấp thuận. Lý do: {Reason}."
        },
        [NotificationTemplateCodes.TransferExpiredCustomer] = new()
        {
            SubjectTemplate = "[Hết hạn chuyển kho #{TransferId}] Yêu cầu đã bị hủy tự động",
            BodyTemplate = "Yêu cầu chuyển kho #{TransferId} (HĐ {AgreementNo}) đã bị hủy do quá hạn thanh toán hoặc quá ngày rời kho."
        },
        [NotificationTemplateCodes.PaymentConfirmed] = new()
        {
            SubjectTemplate = "[Xác nhận thanh toán] Đơn đặt chỗ {ReservationCode}",
            BodyTemplate = "Thanh toán {Amount} cho đơn đặt chỗ {ReservationCode} ({FacilityName} - {UnitTypeName}) đã thành công. Ngày nhận kho dự kiến: {StartDate}."
        },
        [NotificationTemplateCodes.FacilityReservationPaid] = new()
        {
            SubjectTemplate = "[Đơn đặt kho mới #{ReservationCode}] Đã thanh toán cọc",
            BodyTemplate = "Khách hàng {CustomerName} đã thanh toán {Amount} cho đơn đặt chỗ {ReservationCode} ({UnitTypeName}) tại {FacilityName}. Ngày bắt đầu thuê: {StartDate}."
        },
        [NotificationTemplateCodes.PaymentPartialReceived] = new()
        {
            SubjectTemplate = "[Thanh toán một phần] Hóa đơn #{InvoiceNo}",
            BodyTemplate = "Hệ thống đã ghi nhận khoản thanh toán {PaidAmount} cho hóa đơn {InvoiceNo}. Số tiền còn lại cần thanh toán: {RemainingAmount}."
        },
        [NotificationTemplateCodes.PaymentLateReconciliation] = new()
        {
            SubjectTemplate = "[Chờ đối soát thanh toán] Khoản thu {Amount}",
            BodyTemplate = "Hệ thống đã ghi nhận khoản thanh toán {Amount} sau thời hạn giữ chỗ ({ReservationCode}) và đang chuyển quản lý/nhân viên cơ sở đối soát."
        },
        [NotificationTemplateCodes.CheckInCompleted] = new()
        {
            SubjectTemplate = "[Check-in thành công] Ô kho {UnitCode} - HĐ #{AgreementNo}",
            BodyTemplate = "Bạn đã hoàn tất bàn giao và nhận ô kho {UnitCode} theo hợp đồng #{AgreementNo} tại {FacilityName}."
        },
        [NotificationTemplateCodes.MoveOutRequestedFacility] = new()
        {
            SubjectTemplate = "[Yêu cầu trả kho] HĐ #{AgreementNo} - Khách {CustomerName}",
            BodyTemplate = "Khách hàng {CustomerName} (HĐ #{AgreementNo}) đã gửi yêu cầu trả kho dự kiến ngày {RequestedMoveOutDate}. Vui lòng sắp xếp nghiệm thu."
        },
        [NotificationTemplateCodes.MoveOutInspectionAssignedStaff] = new()
        {
            SubjectTemplate = "[Phân công nghiệm thu trả kho] HĐ #{AgreementNo}",
            BodyTemplate = "Bạn được Quản lý phân công nghiệm thu trả kho cho hợp đồng #{AgreementNo} (ô {UnitCode}) tại {FacilityName}."
        },
        [NotificationTemplateCodes.MoveOutInspectionCompleted] = new()
        {
            SubjectTemplate = "[Hoàn tất kiểm tra trả kho] HĐ #{AgreementNo}",
            BodyTemplate = "Biên bản nghiệm thu trả kho hợp đồng #{AgreementNo} đã hoàn tất. {InspectionOutcome}"
        },
        [NotificationTemplateCodes.PenaltyInvoiceCreated] = new()
        {
            SubjectTemplate = "[Cảnh báo công nợ] Hóa đơn phạt nghiệm thu #{AgreementNo} ({PenaltyAmount})",
            BodyTemplate = "{Summary}"
        },
        [NotificationTemplateCodes.RentalRenewalCompleted] = new()
        {
            SubjectTemplate = "[Gia hạn thành công] HĐ #{AgreementNo}",
            BodyTemplate = "Hợp đồng #{AgreementNo} đã được gia hạn đến ngày {NewEndDate} và quyền truy cập kho đã được khôi phục."
        },
        [NotificationTemplateCodes.AccessLockedOverdue] = new()
        {
            SubjectTemplate = "[Tạm khóa quyền truy cập] HĐ #{AgreementNo}",
            BodyTemplate = "Quyền truy cập mã PIN cho hợp đồng #{AgreementNo} đã bị tạm khóa. Lý do: {Reason}"
        },
        [NotificationTemplateCodes.UnitReassignedCustomer] = new()
        {
            SubjectTemplate = "[Đổi ô kho mới] HĐ #{AgreementNo}: {OldUnitCode} -> {NewUnitCode}",
            BodyTemplate = "Quản lý cơ sở đã điều chuyển hợp đồng #{AgreementNo} từ ô {OldUnitCode} sang ô {NewUnitCode} (mã PIN mới đã được cấp). Lý do: {Reason}"
        },
        [NotificationTemplateCodes.RefundDecidedCustomer] = new()
        {
            SubjectTemplate = "[Kết quả duyệt hoàn tiền #{RefundId}] HĐ #{AgreementNo}",
            BodyTemplate = "Yêu cầu hoàn tiền #{RefundId} cho hợp đồng #{AgreementNo} {DecisionLabel} với số tiền {ApprovedAmount}."
        },
        [NotificationTemplateCodes.RefundPayoutCompleted] = new()
        {
            SubjectTemplate = "[Hoàn tiền thành công #{RefundId}] HĐ #{AgreementNo}",
            BodyTemplate = "{FacilityName} đã chuyển khoản hoàn tất {Amount} vào {BankTarget}. Mã giao dịch: {TransactionReference}."
        },
        [NotificationTemplateCodes.PromotionLaunched] = new()
        {
            SubjectTemplate = "[Ưu đãi mới {PromoCode}] {PromoName}",
            BodyTemplate = "Chương trình {PromoName} (Mã: {PromoCode}, ưu đãi {DiscountDisplay}, phạm vi: {ScopeLabel}) áp dụng từ ngày {ValidFrom} đến {ValidTo}. Vào mục Mã giảm giá để xem chi tiết và áp dụng ngay!"
        },
        [NotificationTemplateCodes.PromotionLaunchedInternal] = new()
        {
            SubjectTemplate = "[Nội bộ - Mã giảm giá mới {PromoCode}] {PromoName}",
            BodyTemplate = "Chương trình khuyến mãi/miễn giảm {PromoName} (Mã: {PromoCode}, mức {DiscountDisplay}, phạm vi: {ScopeLabel}) có hiệu lực từ {ValidFrom} đến {ValidTo}. Quản lý cơ sở và nhân viên lưu ý nắm thông tin để tư vấn và hỗ trợ khách hàng."
        },
        [NotificationTemplateCodes.SupportTicketCreatedFacility] = new()
        {
            SubjectTemplate = "[Ticket hỗ trợ mới #{TicketNo}] {Subject}",
            BodyTemplate = "Khách hàng vừa tạo ticket #{TicketNo} ({Category} - Mức {Priority}) tại {FacilityName}: {Subject}."
        },
        [NotificationTemplateCodes.UrgentCheckInAssistanceFacility] = new()
        {
            SubjectTemplate = "[KHẨN - Hỗ trợ check-in #{TicketNo}] {ReferenceCode} tại {FacilityName}",
            BodyTemplate = "Khách hàng yêu cầu hỗ trợ check-in trực tiếp cho {ReferenceCode} tại {FacilityName} khi hiện chưa có nhân viên điểm danh đang trực. Vui lòng điều phối nhân sự có mặt tại cơ sở (không check-in từ xa). Ghi chú: {Note}"
        },
        [NotificationTemplateCodes.SupportTicketAssignedStaff] = new()
        {
            SubjectTemplate = "[Phân công sự cố mới #{TicketNo}] {Subject}",
            BodyTemplate = "Bạn vừa được Quản lý phân công xử lý Ticket #{TicketNo}: {Subject}."
        },
        [NotificationTemplateCodes.SupportTicketResolvedCustomer] = new()
        {
            SubjectTemplate = "[Ticket #{TicketNo} đã xử lý] {Subject}",
            BodyTemplate = "Yêu cầu hỗ trợ #{TicketNo} của bạn đã được cập nhật trạng thái hoàn tất. Nội dung: {Resolution}"
        },
        [NotificationTemplateCodes.TicketChargeInvoiceCreated] = new()
        {
            SubjectTemplate = "[Hóa đơn phụ phí #{InvoiceNo}] ({Amount})",
            BodyTemplate = "Quản lý cơ sở đã duyệt đề xuất phụ phí cho sự cố #{TicketNo} với số tiền {Amount}. Vui lòng kiểm tra và thanh toán."
        }
    };

    public string FormatCurrency(decimal amount)
    {
        var culture = ResolveCulture();
        return string.Concat(amount.ToString("N0", culture), CurrencySuffix);
    }

    public string FormatDate(DateOnly date) =>
        date.ToString(DateFormat, ResolveCulture());

    public string FormatDate(DateTimeOffset dateTime) =>
        dateTime.ToString(DateFormat, ResolveCulture());

    private System.Globalization.CultureInfo ResolveCulture()
    {
        try
        {
            return System.Globalization.CultureInfo.GetCultureInfo(CultureName);
        }
        catch (System.Globalization.CultureNotFoundException)
        {
            return System.Globalization.CultureInfo.InvariantCulture;
        }
    }
}
