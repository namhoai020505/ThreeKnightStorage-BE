using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Customer.Facilities;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Infrastructure.Common;
using ThreeKnightStorage.Infrastructure.Persistence;

namespace ThreeKnightStorage.Infrastructure.Services;

/// <summary>
/// Assembles strictly read-only, live public catalog, pricing, fee, policy, and workflow facts from the backend.
/// Never queries private customer, rental agreement, payment, or credential records.
/// </summary>
public sealed class AiSupportKnowledgeProvider(
    ThreeKnightStorageDbContext db,
    ICustomerCatalogService catalogService,
    IOptions<ReservationSettings> reservationOptions,
    IOptions<RentalSettings> rentalOptions,
    IOptions<BrandingSettings>? brandingOptions = null) : IAiSupportKnowledgeProvider
{
    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");
    private readonly ReservationSettings _reservationSettings = reservationOptions.Value;
    private readonly RentalSettings _rentalSettings = rentalOptions.Value;
    private readonly BrandingSettings _brandingSettings = brandingOptions?.Value ?? new BrandingSettings();

    public async Task<AiSupportKnowledgeSnapshot> BuildSnapshotAsync(
        long? focusedFacilityId = null,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var tz = TimeZoneHelper.ResolveTimeZone(_rentalSettings.DefaultTimezone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, tz).DateTime);

        var sources = new List<string>
        {
            AiSupportConstants.GroundingSources.OfficialSwpWorkflows,
            AiSupportConstants.GroundingSources.LiveSystemSettings
        };

        var facilities = await catalogService.GetFacilitiesAsync(cancellationToken);
        var unitTypes = await catalogService.GetUnitTypesAsync(cancellationToken);
        var unitTypeById = unitTypes.ToDictionary(u => u.Id);

        var orderedFacilities = facilities
            .OrderByDescending(f => focusedFacilityId.HasValue && f.Id == focusedFacilityId.Value)
            .ThenBy(f => f.Name)
            .Take(AiSupportConstants.MaxFacilitiesInContext)
            .ToList();

        var facilityDetails = new List<(FacilitySummaryDto Summary, FacilityDetailDto? Detail)>(orderedFacilities.Count);
        foreach (var summary in orderedFacilities)
        {
            var detail = await catalogService.GetFacilityAsync(summary.Id, cancellationToken);
            facilityDetails.Add((summary, detail));
        }

        if (facilities.Count > 0)
            sources.Add(AiSupportConstants.GroundingSources.LiveFacilitiesAndRates);
        if (unitTypes.Count > 0)
            sources.Add(AiSupportConstants.GroundingSources.LiveUnitTypes);

        var activeFeeRules = await db.FeeRules
            .AsNoTracking()
            .Where(r => r.IsActive
                        && r.ValidFrom <= today
                        && (r.ValidTo == null || r.ValidTo > today))
            .OrderBy(r => r.FeeType)
            .ThenByDescending(r => r.ValidFrom)
            .ToListAsync(cancellationToken);

        if (activeFeeRules.Count > 0)
            sources.Add(AiSupportConstants.GroundingSources.LiveFeeRules);

        var activeRentalTerms = await db.PolicyVersions
            .AsNoTracking()
            .Where(p => p.PolicyType == OperationsConstants.PolicyTypeRentalTerms
                        && p.ValidFrom <= today
                        && (p.ValidTo == null || p.ValidTo > today))
            .OrderByDescending(p => p.ValidFrom)
            .ThenByDescending(p => p.Id)
            .FirstOrDefaultAsync(cancellationToken);

        var transferLimits = await TransferPolicyLimitsResolver.ResolveEffectiveAsync(
            db, _rentalSettings, today, cancellationToken);
        sources.Add(AiSupportConstants.GroundingSources.LiveTransferLimitsPolicy);

        var hasPublishedRates = facilityDetails.Any(x =>
            x.Detail?.UnitTypes.Any(ut => ut.MonthlyRate.HasValue) == true);

        var sb = new StringBuilder(4096);
        sb.AppendLine($"Thời điểm tra cứu dữ liệu hệ thống (ngày nghiệp vụ): {today:yyyy-MM-dd} (múi giờ mặc định: {_rentalSettings.DefaultTimezone})");
        sb.AppendLine();

        AppendOverviewAndPolicies(sb, transferLimits, activeRentalTerms?.Content, activeRentalTerms?.Version);
        AppendFacilitiesAndLiveRates(sb, facilityDetails, focusedFacilityId);
        AppendUnitTypeCatalog(sb, unitTypes);
        AppendLiveFeeRules(sb, activeFeeRules, unitTypeById);
        AppendOfficialWorkflows(sb, transferLimits);

        return new AiSupportKnowledgeSnapshot(
            LiveDataContext: sb.ToString(),
            GroundingSources: sources,
            ActiveFacilityCount: facilities.Count,
            HasPublishedRates: hasPublishedRates);
    }

    private void AppendOverviewAndPolicies(
        StringBuilder sb,
        EffectiveTransferLimits transferLimits,
        string? rentalTermsContent,
        string? rentalTermsVersion)
    {
        var maxHoldMinutes = Math.Max(1, _reservationSettings.MaxHoldDurationMinutes);
        var holdMinutes = Math.Clamp(_reservationSettings.HoldDurationMinutes, 1, maxHoldMinutes);
        var minMonths = Math.Max(1, _reservationSettings.MinDurationMonths);
        var maxMonths = Math.Max(minMonths, _reservationSettings.MaxDurationMonths);
        var minRenewal = Math.Max(1, _rentalSettings.MinRenewalMonths);
        var maxRenewal = Math.Max(minRenewal, _rentalSettings.MaxRenewalMonths);

        var brandName = string.IsNullOrWhiteSpace(_brandingSettings.BrandName)
            ? new BrandingSettings().BrandName
            : _brandingSettings.BrandName.Trim();

        sb.AppendLine("## 1. TỔNG QUAN WEBSITE & THÔNG SỐ HỆ THỐNG HIỆN HÀNH");
        sb.AppendLine($"- Tên thương hiệu & hệ thống: {brandName} — Website Quản lý và Cho thuê Kho Lưu Trữ Tự Phục Vụ.");
        sb.AppendLine("- Chức năng chính cho khách hàng: xem cơ sở & bảng giá công bố, tính báo giá trực tuyến, đặt giữ chỗ kho, thanh toán online (VietQR / PayOS / SePay), check-in nhận kho tại quầy để kích hoạt mã PIN 6 số, gia hạn hợp đồng, gửi yêu cầu chuyển kho/chuyển cơ sở, trả kho hoàn cọc, gửi ticket hỗ trợ và gửi yêu cầu bồi thường độc lập nếu phát sinh sự cố từ phía cơ sở.");
        sb.AppendLine("- Quy định tự quản hàng hóa sau bàn giao (Handover): Hệ thống KHÔNG quản lý, kiểm đếm hay theo dõi danh mục đồ đạc khách hàng cất bên trong kho sau khi đã bàn giao ô kho. Khách hàng tự chịu trách nhiệm quản lý tài sản lưu trữ bên trong ô kho của mình.");
        sb.AppendLine($"- Thời hạn thuê mỗi đơn đặt chỗ: từ {minMonths} đến {maxMonths} tháng.");
        sb.AppendLine($"- Thời gian giữ chỗ tạm thời chờ thanh toán: {holdMinutes} phút kể từ khi tạo đơn đặt chỗ.");
        sb.AppendLine($"- Thời hạn gia hạn hợp đồng: từ {minRenewal} đến {maxRenewal} tháng.");
        sb.AppendLine($"- Chính sách giới hạn chuyển kho hiện hành (nguồn: {transferLimits.Source}{(string.IsNullOrWhiteSpace(transferLimits.Version) ? string.Empty : $", phiên bản {transferLimits.Version}")}):");
        sb.AppendLine($"  * Số lần chuyển kho tối đa trên mỗi hợp đồng: {transferLimits.MaxTransfersPerAgreement} lần.");
        sb.AppendLine($"  * Số lần đổi lịch chuyển kho tối đa trên mỗi yêu cầu: {transferLimits.MaxTransferReschedules} lần (cần đổi trước giờ hẹn tối thiểu {transferLimits.TransferRescheduleCutoffHours} giờ).");
        sb.AppendLine($"  * Khoảng thời gian trung chuyển tối đa giữa ngày rời kho cũ và ngày nhận kho mới: {transferLimits.MaxTransferTransitDays} ngày.");
        sb.AppendLine($"- Hỗ trợ check-in khẩn khi quầy chưa có nhân viên điểm danh trực: giới hạn chống spam tối đa {_rentalSettings.CheckInEscalationMaxPerDay} lần trong 24 giờ, giãn cách {_rentalSettings.CheckInEscalationCooldownMinutes} phút/lần.");
        sb.AppendLine($"- Danh mục từ khóa hàng hóa bị cấm lưu trữ: {string.Join(", ", StoredItemRulesConstants.ProhibitedKeywords)}.");

        var cleaningIncludedState = ParseBasicCleaningIncluded(rentalTermsContent);
        sb.AppendLine($"- Chính sách điều khoản thuê hiện hành ({rentalTermsVersion ?? "chưa có phiên bản hiệu lực"}): basic_cleaning_included = {cleaningIncludedState}.");
        sb.AppendLine("- Quyền tài khoản: Không hỗ trợ chia sẻ hoặc ủy quyền tài khoản kho cho người khác.");
        sb.AppendLine("- Kênh liên hệ & xử lý sự cố chính thức: Tạo Support Ticket trên website (chọn cơ sở, hợp đồng/ô kho nếu có, danh mục và mô tả) hoặc liên hệ trực tiếp nhân viên tại cơ sở. Hệ thống không lưu hotline hay email CSKH cố định trong CSDL.");
        sb.AppendLine();
    }

    private static void AppendFacilitiesAndLiveRates(
        StringBuilder sb,
        List<(FacilitySummaryDto Summary, FacilityDetailDto? Detail)> facilityDetails,
        long? focusedFacilityId)
    {
        sb.AppendLine("## 2. DANH SÁCH CƠ SỞ ĐANG HOẠT ĐỘNG & GIÁ THUÊ ĐANG CÔNG BỐ (DỮ LIỆU TRỰC TIẾP TỪ CSDL)");
        if (facilityDetails.Count == 0)
        {
            sb.AppendLine("- Hiện chưa có cơ sở nào ở trạng thái hoạt động trong hệ thống.");
            sb.AppendLine();
            return;
        }

        if (focusedFacilityId.HasValue && facilityDetails.All(x => x.Summary.Id != focusedFacilityId.Value))
        {
            sb.AppendLine($"- Lưu ý: Cơ sở ID {focusedFacilityId.Value} không tồn tại hoặc không ở trạng thái đang hoạt động.");
        }

        foreach (var (summary, detail) in facilityDetails)
        {
            var hours = summary.OpeningTime.HasValue && summary.ClosingTime.HasValue
                ? $"{summary.OpeningTime.Value:HH\\:mm} - {summary.ClosingTime.Value:HH\\:mm}"
                : "Chưa công bố giờ mở cửa";
            var minRateText = summary.MinMonthlyRate.HasValue
                ? FormatVnd(summary.MinMonthlyRate.Value)
                : "Chưa có giá niêm yết hiện hành";

            sb.AppendLine($"### Cơ sở: {summary.Name} (Mã: {summary.Code}, ID: {summary.Id})");
            sb.AppendLine($"- Địa chỉ: {summary.Address}, {summary.City} | Giờ hoạt động: {hours} ({summary.Timezone})");
            sb.AppendLine($"- Số ô kho sẵn sàng đặt hiện tại: {summary.AvailableUnitCount} | Giá thấp nhất đang công bố: {minRateText}");

            if (detail is null || detail.UnitTypes.Count == 0)
            {
                sb.AppendLine("- Loại kho niêm yết tại cơ sở: Chưa có dữ liệu loại kho đang niêm yết.");
                continue;
            }

            foreach (var ut in detail.UnitTypes.OrderBy(u => u.MonthlyRate ?? decimal.MaxValue).ThenBy(u => u.Name))
            {
                var dims = $"{ut.WidthM:0.##}m x {ut.LengthM:0.##}m x {ut.HeightM:0.##}m";
                var areaText = ut.AreaM2.HasValue ? $"{ut.AreaM2.Value:0.##} m²" : "chưa rõ diện tích";
                var rateText = ut.MonthlyRate.HasValue ? $"{FormatVnd(ut.MonthlyRate.Value)}/tháng" : "Chưa có giá niêm yết hiện hành";
                var depositText = ut.DepositAmount.HasValue ? FormatVnd(ut.DepositAmount.Value) : "Chưa công bố";
                var bookingFeeText = ut.BookingFee.HasValue ? FormatVnd(ut.BookingFee.Value) : "Chưa công bố";

                sb.AppendLine($"  * {ut.Name} ({ut.Code}): kích thước {dims} ({areaText}) | Giá thuê: {rateText} | Đặt cọc: {depositText} | Phí đặt chỗ: {bookingFeeText} | Số ô trống: {ut.AvailableUnitCount}");
            }
        }
        sb.AppendLine();
    }

    private static void AppendUnitTypeCatalog(StringBuilder sb, IReadOnlyList<UnitTypeDto> unitTypes)
    {
        if (unitTypes.Count == 0) return;

        sb.AppendLine("## 3. THÔNG SỐ LOẠI KHO ĐANG KÍCH HOẠT");
        foreach (var ut in unitTypes)
        {
            var climate = ut.ClimateControlled ? "Có kiểm soát nhiệt độ/điều hòa" : "Kho tiêu chuẩn";
            var weight = ut.MaxWeightKg.HasValue ? $"{ut.MaxWeightKg.Value:0.##} kg" : "Chưa quy định tải trọng tối đa";
            sb.AppendLine($"- {ut.Name} ({ut.Code}, ID {ut.Id}): {ut.WidthM:0.##}m x {ut.LengthM:0.##}m x {ut.HeightM:0.##}m | {climate} | Tải trọng: {weight}{(string.IsNullOrWhiteSpace(ut.Description) ? string.Empty : $" | Mô tả: {ut.Description}")}");
        }
        sb.AppendLine();
    }

    private static void AppendLiveFeeRules(
        StringBuilder sb,
        List<Domain.Entities.FeeRule> activeFeeRules,
        Dictionary<long, UnitTypeDto> unitTypeById)
    {
        sb.AppendLine("## 4. BIỂU PHÍ & THUẾ ĐANG CÓ HIỆU LỰC (DỮ LIỆU TRỰC TIẾP TỪ CSDL)");
        if (activeFeeRules.Count == 0)
        {
            sb.AppendLine("- Hiện chưa có biểu phí hoạt động nào được công bố trong CSDL; khách cần kiểm tra trực tiếp trên màn hình báo giá hoặc hỏi nhân viên.");
            sb.AppendLine();
            return;
        }

        foreach (var rule in activeFeeRules)
        {
            var valueDesc = rule.Amount.HasValue
                ? FormatVnd(rule.Amount.Value)
                : rule.RatePercent.HasValue
                    ? $"{rule.RatePercent.Value:0.##}%"
                    : "Chưa rõ mức tiền";

            var unitTypeHint = TryExtractUnitTypeLabel(rule.Code, rule.Conditions, unitTypeById);
            var scopeHint = rule.FacilityId.HasValue ? $"Cơ sở ID {rule.FacilityId.Value}" : "Toàn hệ thống";
            var graceHint = rule.GraceDays > 0 ? $" | Ân hạn: {rule.GraceDays} ngày" : string.Empty;
            sb.AppendLine($"- [{rule.FeeType}] Mã {rule.Code} ({rule.CalculationMethod}): {valueDesc} | Phạm vi: {scopeHint}{unitTypeHint}{graceHint} | Hiệu lực từ: {rule.ValidFrom:yyyy-MM-dd}{(rule.ValidTo.HasValue ? $" đến {rule.ValidTo.Value:yyyy-MM-dd}" : string.Empty)}");
        }

        sb.AppendLine("- Lưu ý chuyển cơ sở: Phí vận chuyển do khách tự vận chuyển = 0 VNĐ. Chuyển cùng cơ sở không thu phí xử lý chuyển cơ sở.");
        sb.AppendLine();
    }

    private static void AppendOfficialWorkflows(StringBuilder sb, EffectiveTransferLimits transferLimits)
    {
        sb.AppendLine("## 5. QUY TRÌNH NGHIỆP VỤ CHÍNH THỨC (CHỈ HƯỚNG DẪN, KHÔNG THỰC HIỆN THAY KHÁCH)");
        sb.AppendLine("1. Cách thuê kho:");
        sb.AppendLine("   - Bước 1: Đăng ký tài khoản (Họ tên, SĐT, CCCD 12 chữ số hợp lệ theo chuẩn 63 tỉnh/thành, Email, Mật khẩu) và xác thực mã OTP gửi về email (hoặc đăng nhập Google).");
        sb.AppendLine("   - Bước 2: Xem cơ sở, chọn loại kho, ngày bắt đầu và số tháng thuê; dùng chức năng xem báo giá trực tuyến để kiểm tra tổng tiền thuê, tiền cọc, phí đặt chỗ, khuyến mãi (nếu có) và VAT.");
        sb.AppendLine("   - Bước 3: Tạo đơn đặt chỗ để giữ ô kho tạm thời và thanh toán online qua VietQR / PayOS / SePay trong thời gian giữ chỗ.");
        sb.AppendLine("   - Bước 4: Sau khi thanh toán thành công, đơn chuyển trạng thái xác nhận và hệ thống cấp mã QR Check-in.");
        sb.AppendLine("2. Quy trình Check-in nhận kho:");
        sb.AppendLine("   - Bắt buộc thực hiện trực tiếp tại quầy cơ sở cùng Nhân viên hoặc Quản lý (không hỗ trợ tự check-in từ xa).");
        sb.AppendLine("   - Khách mang CCCD trùng khớp hồ sơ đã đăng ký và mã QR Check-in. Nhân viên đối chiếu CCCD, kiểm tra hiện trạng kho, BẮT BUỘC chụp ảnh tình trạng ô kho trước khi bàn giao (handover) để làm bằng chứng đối chiếu khi nhận lại kho, và lập biên bản bàn giao. Sau khi handover, hệ thống không quản lý danh mục đồ đạc khách tự cất trong kho.");
        sb.AppendLine("   - Sau khi hoàn tất bàn giao, hợp đồng kích hoạt (active) và hệ thống cấp mã PIN 6 số mở kho trên trang Quản lý truy cập (Access Control). Trước khi check-in, mã PIN chưa được kích hoạt.");
        sb.AppendLine("   - Khách có thể kiểm tra lịch ca trực nhân viên của cơ sở trước khi đến. Nếu đến cơ sở lúc chưa có nhân viên điểm danh trực tại quầy, khách có thể gửi Yêu cầu hỗ trợ check-in khẩn để thông báo cho nhân viên/quản lý cơ sở.");
        sb.AppendLine("3. Quy trình Check-out / Trả kho & Hoàn cọc:");
        sb.AppendLine("   - Khách xem ước tính hoàn cọc (Move-out Refund Preview), gửi yêu cầu trả kho kèm thông tin tài khoản ngân hàng nhận hoàn cọc và nhận mã QR trả kho.");
        sb.AppendLine("   - Nhân viên kiểm tra thực tế ô kho và đối chiếu trực tiếp với bộ ảnh tình trạng trước bàn giao (handover). Nếu ô kho có hư hại hoặc cần vệ sinh, nhân viên bắt buộc ghi nhận chi tiết kèm hình ảnh hiện trường làm bằng chứng báo cáo trước khi khấu trừ tiền cọc hoặc phát hành hóa đơn bồi thường.");
        sb.AppendLine("4. Quy trình Chuyển kho / Đổi cơ sở:");
        sb.AppendLine("   - Khách xem báo giá chuyển kho tách dòng (chênh lệch tiền thuê theo số ngày còn lại, chênh lệch cọc nếu có, phí xử lý chuyển cơ sở nếu khác cơ sở, phí vệ sinh kho cũ theo loại kho & chính sách hợp đồng; phí vận chuyển = 0 VNĐ vì khách tự vận chuyển).");
        sb.AppendLine("   - Khách tạo yêu cầu chuyển kho và xác nhận đồng thuận báo giá phí.");
        sb.AppendLine("   - Yêu cầu chuyển kho cần Quản lý cơ sở nguồn phê duyệt trước khi thanh toán và bàn giao chuyển kho.");
        sb.AppendLine($"   - Giới hạn hiện hành: tối đa {transferLimits.MaxTransfersPerAgreement} lần chuyển/hợp đồng, đổi lịch tối đa {transferLimits.MaxTransferReschedules} lần (trước {transferLimits.TransferRescheduleCutoffHours} giờ), trung chuyển tối đa {transferLimits.MaxTransferTransitDays} ngày.");
        sb.AppendLine("   - Nếu hợp đồng hoặc loại kho cũ chưa được cấu hình đầy đủ chính sách/biểu phí vệ sinh, hệ thống sẽ từ chối báo giá tự động — khách cần liên hệ nhân viên hoặc gửi ticket để xác nhận.");
        sb.AppendLine("5. Quy trình Gửi Support Ticket (Hỗ trợ & Sự cố):");
        sb.AppendLine($"   - Khi gặp sự cố (hỏng khóa/cửa, sự cố kho, thanh toán, bảo trì, đồ lưu trữ...) hoặc cần nhân viên kiểm tra trực tiếp, khách đăng nhập và vào mục Hỗ trợ / Support Tickets để tạo ticket.");
        sb.AppendLine($"   - Các danh mục ticket hiện có: {string.Join(", ", TicketCategoryConstants.All)}. Mức ưu tiên: {string.Join(", ", TicketPriorityConstants.All)}.");
        sb.AppendLine("   - Khi tạo ticket, khách chọn cơ sở, hợp đồng/ô kho liên quan (nếu có), nhập tiêu đề, mô tả chi tiết và đính kèm ảnh minh chứng để Nhân viên/Quản lý tiếp nhận và phản hồi.");
        sb.AppendLine("   - Lưu ý: Hệ thống không công bố SLA thời gian xử lý cụ thể; AI không được hứa hẹn thời gian giải quyết.");
        sb.AppendLine("6. Khiếu nại bồi thường hàng hóa (Compensation Claim):");
        sb.AppendLine("   - Nếu hàng hóa lưu kho bị hư hại nghi do sự cố từ phía cơ sở, khách có thể gửi yêu cầu bồi thường độc lập gắn hợp đồng/ticket kèm chứng cứ. Nhân viên lập biên bản hiện trường, Quản lý cơ sở xác minh & đánh giá thủ công, và Quản lý vận hành kinh doanh phê duyệt độc lập.");
        sb.AppendLine("   - CẢNH BÁO CHÍNH SÁCH CHƯA BAN HÀNH: Hệ thống hiện CHƯA ban hành công thức tính tự động, mức trần bồi thường, tỷ lệ miễn trừ hay văn bản điều khoản pháp lý cuối cùng cho bồi thường hàng hóa. Không được tự tính hoặc cam kết mức bồi thường.");
    }

    private static string ParseBasicCleaningIncluded(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
            return "chưa khai báo";

        try
        {
            using var doc = JsonDocument.Parse(content);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("basic_cleaning_included", out var prop) &&
                (prop.ValueKind == JsonValueKind.True || prop.ValueKind == JsonValueKind.False))
            {
                return prop.GetBoolean()
                    ? "true (vệ sinh cơ bản đã bao gồm trong hợp đồng, phí vệ sinh kho cũ = 0 VNĐ)"
                    : "false (áp dụng biểu phí vệ sinh kho cũ riêng theo loại kho cũ)";
            }
        }
        catch (JsonException)
        {
            // Ignore malformed policy JSON safely.
        }

        return "chưa khai báo";
    }

    private static string TryExtractUnitTypeLabel(
        string code,
        string? conditions,
        Dictionary<long, UnitTypeDto> unitTypeById)
    {
        long? unitTypeId = null;
        if (!string.IsNullOrWhiteSpace(conditions))
        {
            try
            {
                using var doc = JsonDocument.Parse(conditions);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("unit_type_id", out var el) &&
                    el.ValueKind == JsonValueKind.Number &&
                    el.TryGetInt64(out var parsedId))
                {
                    unitTypeId = parsedId;
                }
            }
            catch (JsonException)
            {
                // Ignore malformed JSON.
            }
        }

        if (!unitTypeId.HasValue &&
            code.StartsWith(OperationsConstants.OldUnitCleaningFeeCodePrefix, StringComparison.OrdinalIgnoreCase) &&
            long.TryParse(code[OperationsConstants.OldUnitCleaningFeeCodePrefix.Length..], out var suffixId))
        {
            unitTypeId = suffixId;
        }

        if (unitTypeId.HasValue && unitTypeById.TryGetValue(unitTypeId.Value, out var ut))
        {
            return $" | Áp dụng cho loại kho: {ut.Name} ({ut.Code})";
        }

        return string.Empty;
    }

    private static string FormatVnd(decimal amount) =>
        $"{amount.ToString("N0", ViCulture)} {PaymentConstants.CurrencyVnd}";
}
