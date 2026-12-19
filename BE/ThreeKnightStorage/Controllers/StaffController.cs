using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Customer.Rentals;
using ThreeKnightStorage.Contracts.Staff;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Controllers;

[ApiController]
[Route("api/staff")]
[Authorize(Roles = RoleConstants.StaffOrManager)]
public class StaffController : ControllerBase
{
    private readonly IFacilityStaffService _staffService;

    public StaffController(IFacilityStaffService staffService)
    {
        _staffService = staffService;
    }

    /// <summary>
    /// Lấy thông tin cơ sở kho mà nhân viên đang được phân công làm việc.
    /// </summary>
    [HttpGet("my-facility")]
    [ProducesResponseType(typeof(ApiResponse<StaffFacilityInfoDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMyFacility(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.GetMyFacilityAsync(userId, cancellationToken);
        return Ok(ApiResponse<StaffFacilityInfoDto>.Ok(result, "Retrieved assigned facility successfully."));
    }

    // ==========================================
    // 🏢 NHÓM 1: XEM HIỆN TRẠNG SƠ ĐỒ KHO (Unit Availability)
    // ==========================================

    /// <summary>
    /// Lấy danh sách & sơ đồ tất cả ô kho tại cơ sở của Staff (lọc theo trạng thái, loại kho, kích thước).
    /// </summary>
    [HttpGet("units")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<StaffUnitGridDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetUnits(
        [FromQuery] long? facilityId,
        [FromQuery] string? status,
        [FromQuery] long? unitTypeId,
        [FromQuery] string? sizeCategory,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var list = await _staffService.GetUnitsAsync(userId, facilityId, status, unitTypeId, sizeCategory, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<StaffUnitGridDto>>.Ok(list, "Retrieved facility units successfully."));
    }

    /// <summary>
    /// Xem chi tiết 1 ô kho cụ thể (kích thước, giá thuê, tình trạng hiện tại, thông tin hợp đồng đang thuê).
    /// </summary>
    [HttpGet("units/{unitId:long}")]
    [ProducesResponseType(typeof(ApiResponse<StaffUnitDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetUnitDetail(
        [FromRoute] long unitId,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.GetUnitDetailAsync(userId, unitId, cancellationToken);
        return Ok(ApiResponse<StaffUnitDetailDto>.Ok(result, "Retrieved unit detail successfully."));
    }

    /// <summary>
    /// Cập nhật trạng thái vật lý của ô kho (available, under_maintenance, cleaning, damaged...).
    /// </summary>
    [HttpPut("facilities/{facilityId:long}/units/{unitId:long}/physical-status")]
    [HttpPut("units/{unitId:long}/status")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateUnitStatus(
        [FromRoute] long unitId,
        [FromRoute] long? facilityId,
        [FromBody] UpdateUnitStatusRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        await _staffService.UpdateUnitStatusAsync(userId, unitId, request, cancellationToken);
        return Ok(ApiResponse.Ok("Unit physical status updated successfully."));
    }

    // ==========================================
    // NHOM 2: DAT THUE KHO TAI QUAY (Walk-in Booking) - [DA VO HIEU HOA / CAT BO]
    // ==========================================
    /// <summary>
    /// [VÔ HIỆU HÓA] Bỏ tính năng tạo đơn thuê kho trực tiếp tại quầy của Staff. Khách hàng bắt buộc đặt trực tuyến.
    /// </summary>

    [HttpPost("walk-in-bookings")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    public IActionResult CreateWalkInBooking([FromBody] StaffWalkInBookingRequest request)
    {
        return StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Fail("Tính năng đăng ký thuê kho tại quầy của Staff đã được vô hiệu hóa. Khách hàng vui lòng đặt online qua website hoặc ứng dụng."));
    }

    // ==========================================
    // 📷 NHÓM 3: QUÉT QR (Check-in nhận kho / Check-out dọn kho / Ra vào)
    // ==========================================

    /// <summary>
    /// Staff quét mã QR của khách -> Hệ thống giải mã và trả về thông tin Hợp đồng/Yêu cầu chuyển kho kèm hành động tương ứng (VD: "Khách Nguyễn Văn A - Nhận kho HN", hoặc "Khách dọn kho HCM chuyển đi").
    /// </summary>
    [HttpPost("qr/verify")]
    [ProducesResponseType(typeof(ApiResponse<StaffQrVerifyResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> VerifyQr(
        [FromBody] StaffQrVerifyRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.VerifyQrAsync(userId, request, cancellationToken);
        return Ok(ApiResponse<StaffQrVerifyResponse>.Ok(result, "QR verified successfully."));
    }

    /// <summary>
    /// Sau khi kiểm tra xong, Staff bấm xác nhận trên màn hình quét QR để chốt trạng thái:
    /// • Nếu là Nhận kho: Kích hoạt hợp đồng, đổi kho sang Occupied.
    /// • Nếu là Dọn kho HCM (chuyển cơ sở): Đổi trạng thái chuyển kho sang MovedOut_InTransit, nhả kho HCM (hoặc tạo ticket dọn vệ sinh).
    /// </summary>
    [HttpPost("qr/confirm-action")]
    [ProducesResponseType(typeof(ApiResponse<StaffConfirmQrActionResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ConfirmQrAction(
        [FromBody] StaffConfirmQrActionRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.ConfirmQrActionAsync(userId, request, cancellationToken);
        return Ok(ApiResponse<StaffConfirmQrActionResultDto>.Ok(result, result.Message));
    }

    /// <summary>
    /// Lấy danh sách yêu cầu chuyển cơ sở cần bàn giao đi (tại cơ sở nguồn) hoặc bàn giao nhận kho mới (tại cơ sở đích).
    /// </summary>
    [HttpGet("transfer-handovers")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<StaffTransferHandoverDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetTransferHandovers(
        [FromQuery] long? facilityId,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var list = await _staffService.GetTransferHandoversAsync(userId, facilityId, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<StaffTransferHandoverDto>>.Ok(list, "Retrieved transfer handovers successfully."));
    }

    // ==========================================
    // 🛠️ NHÓM 4: HỖ TRỢ TICKET VỀ LOGISTICS (Dọn dẹp, Sửa chữa, Kiểm tra kho)
    // ==========================================

    /// <summary>
    /// Lấy danh sách các Ticket liên quan đến vận hành/logistics tại cơ sở (Dọn kho, sửa chữa, kiểm tra hư hại, hỗ trợ khách).
    /// </summary>
    [HttpGet("tickets")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<StaffLogisticsTicketDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetLogisticsTickets(
        [FromQuery] long? facilityId,
        [FromQuery] string? category,
        [FromQuery] string? status,
        [FromQuery] bool? onlyAssignedToMe,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var list = await _staffService.GetLogisticsTicketsAsync(userId, facilityId, category, status, onlyAssignedToMe, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<StaffLogisticsTicketDto>>.Ok(list, "Retrieved logistics tickets successfully."));
    }

    /// <summary>
    /// Staff hoặc lễ tân báo sự cố kho lúc Check-in tạo Ticket khẩn cấp đẩy lên Manager điều phối.
    /// </summary>
    [HttpPost("tickets")]
    [ProducesResponseType(typeof(ApiResponse<StaffLogisticsTicketDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateCheckInIncidentTicket(
        [FromBody] StaffCreateCheckInIncidentTicketRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.CreateCheckInIncidentTicketAsync(userId, request, cancellationToken);
        return Ok(ApiResponse<StaffLogisticsTicketDto>.Ok(result, "Tạo ticket sự cố kho thành công. Đã gửi thông báo khẩn cấp đến Quản lý cơ sở."));
    }

    /// <summary>
    /// Staff nhận xử lý Ticket (hoặc xem Ticket đã được hệ thống/Manager gán cho mình).
    /// </summary>
    [HttpPut("tickets/{id:long}/assign")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> AssignTicket(
        [FromRoute] long id,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        await _staffService.AssignTicketToStaffAsync(userId, id, cancellationToken);
        return Ok(ApiResponse.Ok("Ticket assigned to staff successfully."));
    }

    /// <summary>
    /// Staff gửi phản hồi hoặc ghi chú nội bộ cho Ticket.
    /// </summary>
    /// <summary>
    /// Lấy lịch sử tin nhắn / ghi chú nội bộ của ticket.
    /// </summary>
    [HttpGet("tickets/{id:long}/messages")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<StaffTicketMessageDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetTicketMessages(
        [FromRoute] long id,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.GetTicketMessagesAsync(userId, id, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<StaffTicketMessageDto>>.Ok(result, "Ticket messages retrieved successfully."));
    }

    [HttpPost("tickets/{id:long}/messages")]
    [HttpPost("support-tickets/{id:long}/messages")]
    [ProducesResponseType(typeof(ApiResponse<StaffTicketMessageDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AddTicketMessage(
        [FromRoute] long id,
        [FromBody] AddStaffTicketMessageRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.AddStaffTicketMessageAsync(userId, id, request, cancellationToken);
        return Ok(ApiResponse<StaffTicketMessageDto>.Ok(result, "Ticket message added successfully."));
    }

    /// <summary>
    /// Lấy danh sách biểu phí sự cố đang có hiệu lực áp dụng hôm nay (lost_key_fee, damage_fee, maintenance_fee)
    /// để nhân viên chọn nhanh khi đề xuất phụ phí hoặc nghiệm thu hư hại (không hiển thị biểu phí tương lai / đã hết hạn).
    /// </summary>
    [HttpGet("fee-rules")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<StaffEffectiveFeeRuleDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetEffectiveIncidentFeeRules(
        [FromQuery] long? facilityId,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.GetEffectiveIncidentFeeRulesAsync(userId, facilityId, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<StaffEffectiveFeeRuleDto>>.Ok(result, "Effective incident fee rules retrieved successfully."));
    }

    /// <summary>
    /// (Tùy chọn) Nếu lúc đi dọn kho hoặc sửa chữa phát hiện khách làm hỏng đồ/bẩn kho -> Staff chụp ảnh và đề xuất phí phạt/phí vệ sinh gửi Manager duyệt trừ cọc.
    /// </summary>
    [HttpPost("tickets/{id:long}/propose-charge")]
    [ProducesResponseType(typeof(ApiResponse<TicketChargeProposalDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ProposeTicketCharge(
        [FromRoute] long id,
        [FromBody] StaffProposeChargeRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.ProposeTicketChargeAsync(userId, id, request, cancellationToken);
        return Ok(ApiResponse<TicketChargeProposalDto>.Ok(result, "Ticket charge proposed successfully."));
    }

    /// <summary>
    /// Staff hoàn tất công việc (dọn xong / sửa xong).
    /// Lưu ý: Nếu đây là ticket "Dọn vệ sinh/Sửa chữa ô kho", khi Staff bấm complete, hệ thống tự động mở khóa ô kho đó từ Maintenance/Cleaning về lại Available để bán tiếp!
    /// </summary>
    [HttpPut("tickets/{id:long}/complete")]
    [ProducesResponseType(typeof(ApiResponse<StaffCompleteTicketResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CompleteTicket(
        [FromRoute] long id,
        [FromBody] StaffCompleteTicketRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.CompleteTicketAsync(userId, id, request, cancellationToken);
        return Ok(ApiResponse<StaffCompleteTicketResultDto>.Ok(result, "Ticket completed successfully."));
    }

    // ==========================================
    // 🗓️ NHÓM 5: CA TRỰC & LỊCH LÀM VIỆC (Staff Shifts Schedule)
    // ==========================================

    /// <summary>
    /// Lấy danh sách ca trực / lịch làm việc của nhân viên đang đăng nhập.
    /// </summary>
    [HttpGet("shifts")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<StaffShiftScheduleDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetShifts(
        [FromQuery] long? facilityId,
        [FromQuery] DateTimeOffset? fromDate,
        [FromQuery] DateTimeOffset? toDate,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.GetStaffShiftsAsync(userId, facilityId, fromDate, toDate, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<StaffShiftScheduleDto>>.Ok(result, "Staff shifts retrieved successfully."));
    }

    /// <summary>
    /// Điểm danh vào ca trực.
    /// </summary>
    [HttpPost("shifts/{shiftId:long}/check-in")]
    [ProducesResponseType(typeof(ApiResponse<StaffShiftScheduleDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CheckInShift(
        [FromRoute] long shiftId,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.CheckInShiftAsync(userId, shiftId, cancellationToken);
        return Ok(ApiResponse<StaffShiftScheduleDto>.Ok(result, "Shift checked in successfully."));
    }

    /// <summary>
    /// Điểm danh kết thúc ca trực.
    /// </summary>
    [HttpPost("shifts/{shiftId:long}/check-out")]
    [ProducesResponseType(typeof(ApiResponse<StaffShiftScheduleDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CheckOutShift(
        [FromRoute] long shiftId,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.CheckOutShiftAsync(userId, shiftId, cancellationToken);
        return Ok(ApiResponse<StaffShiftScheduleDto>.Ok(result, "Shift checked out successfully."));
    }

    /// <summary>
    /// Lấy danh sách đồng nghiệp cùng cơ sở có ca trực hợp lệ để đổi ngang 1-1 (mặc định lọc trong cùng ngày với ca muốn đổi).
    /// </summary>
    [HttpGet("shift-swaps/candidates")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ShiftSwapCandidateDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetShiftSwapCandidates(
        [FromQuery] long requesterShiftId,
        [FromQuery] bool sameDayOnly = true,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.GetShiftSwapCandidatesAsync(userId, requesterShiftId, sameDayOnly, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<ShiftSwapCandidateDto>>.Ok(result, "Retrieved eligible shift swap candidates successfully."));
    }

    /// <summary>
    /// Danh sách yêu cầu đổi ca 1-1 liên quan tới nhân viên hiện tại (gửi đi hoặc nhận được).
    /// </summary>
    [HttpGet("shift-swaps")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ShiftSwapRequestDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetShiftSwapRequests(
        [FromQuery] long? facilityId,
        [FromQuery] string? status,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.GetShiftSwapRequestsAsync(userId, facilityId, status, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<ShiftSwapRequestDto>>.Ok(result, "Retrieved shift swap requests successfully."));
    }

    /// <summary>
    /// Tạo yêu cầu đổi ca ngang 1-1 với đồng nghiệp cùng cơ sở (trước giờ vào cả 2 ca tối thiểu 12 giờ).
    /// </summary>
    [HttpPost("shift-swaps")]
    [ProducesResponseType(typeof(ApiResponse<ShiftSwapRequestDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateShiftSwapRequest(
        [FromBody] CreateShiftSwapRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.CreateShiftSwapRequestAsync(userId, request, cancellationToken);
        return StatusCode(StatusCodes.Status201Created,
            ApiResponse<ShiftSwapRequestDto>.Ok(result, "Shift swap request created successfully."));
    }

    /// <summary>
    /// Đồng nghiệp được nhờ đổi ca chấp thuận hoặc từ chối yêu cầu đổi ca ngang 1-1.
    /// </summary>
    [HttpPost("shift-swaps/{swapRequestId:long}/respond")]
    [ProducesResponseType(typeof(ApiResponse<ShiftSwapRequestDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RespondShiftSwapRequest(
        [FromRoute] long swapRequestId,
        [FromBody] RespondShiftSwapRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.RespondShiftSwapRequestAsync(userId, swapRequestId, request, cancellationToken);
        return Ok(ApiResponse<ShiftSwapRequestDto>.Ok(result, "Shift swap response recorded successfully."));
    }

    /// <summary>
    /// Nhân viên gửi yêu cầu hủy yêu cầu đổi ca khi chưa được Manager duyệt/từ chối.
    /// </summary>
    [HttpPost("shift-swaps/{swapRequestId:long}/cancel")]
    [ProducesResponseType(typeof(ApiResponse<ShiftSwapRequestDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CancelShiftSwapRequest(
        [FromRoute] long swapRequestId,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.CancelShiftSwapRequestAsync(userId, swapRequestId, cancellationToken);
        return Ok(ApiResponse<ShiftSwapRequestDto>.Ok(result, "Shift swap request cancelled successfully."));
    }

    // ==========================================
    // 📦 NHÓM 6: MOVE-OUTS, TASKS, RESERVATIONS & OPERATIONS
    // ==========================================

    /// <summary>
    /// Danh sách yêu cầu trả kho (Move-out requests) theo ngày và cơ sở.
    /// </summary>
    [HttpGet("move-outs")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<StaffMoveOutSummaryDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMoveOuts(
        [FromQuery] long? facilityId,
        [FromQuery] DateOnly? date,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var list = await _staffService.GetMoveOutsAsync(userId, facilityId, date, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<StaffMoveOutSummaryDto>>.Ok(list, "Move-out requests retrieved successfully."));
    }

    /// <summary>
    /// Nhân viên nghiệm thu trả kho (Move-out inspection).
    /// </summary>
    [HttpPost("move-outs/{id:long}/inspect")]
    [ProducesResponseType(typeof(ApiResponse<InspectMoveOutResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> InspectMoveOut(
        [FromRoute] long id,
        [FromBody] InspectMoveOutRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.InspectMoveOutAsync(userId, id, request, cancellationToken);
        return Ok(ApiResponse<InspectMoveOutResultDto>.Ok(result, "Move-out inspected successfully."));
    }

    /// <summary>
    /// Danh sách ô kho theo cơ sở cho Staff.
    /// </summary>
    [HttpGet("facilities/{facilityId:long}/units")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<StaffFacilityUnitDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetFacilityUnits(
        [FromRoute] long facilityId,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var list = await _staffService.GetFacilityUnitsAsync(userId, facilityId, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<StaffFacilityUnitDto>>.Ok(list, "Facility units retrieved successfully."));
    }

    /// <summary>
    /// Danh sách nhiệm vụ của nhân viên tại cơ sở.
    /// </summary>
    [HttpGet("tasks")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<StaffTaskDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetStaffTasks(
        [FromQuery] long? facilityId,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var list = await _staffService.GetStaffTasksAsync(userId, facilityId, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<StaffTaskDto>>.Ok(list, "Staff tasks retrieved successfully."));
    }

    /// <summary>
    /// Cập nhật tiến độ hoặc trạng thái nhiệm vụ.
    /// </summary>
    [HttpPut("tasks/{id:long}/status")]
    [ProducesResponseType(typeof(ApiResponse<StaffTaskDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateStaffTaskStatus(
        [FromRoute] long id,
        [FromBody] UpdateStaffTaskStatusRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.UpdateStaffTaskStatusAsync(userId, id, request, cancellationToken);
        return Ok(ApiResponse<StaffTaskDto>.Ok(result, "Staff task status updated successfully."));
    }

    /// <summary>
    /// Tra cứu đặt chỗ (reservation lookup).
    /// </summary>
    [HttpGet("reservations/lookup")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<StaffReservationLookupDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> LookupReservations(
        [FromQuery] string? query,
        [FromQuery] long? facilityId,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var list = await _staffService.LookupReservationsAsync(userId, query, facilityId, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<StaffReservationLookupDto>>.Ok(list, "Reservations retrieved successfully."));
    }

    /// <summary>
    /// Phan bo o kho cu the cho don dat cho.
    /// </summary>
    [HttpPost("reservations/{reservationId:long}/assign-unit")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> AssignUnitToReservation(
        [FromRoute] long reservationId,
        [FromBody] AssignUnitToReservationRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        await _staffService.AssignUnitToReservationAsync(userId, reservationId, request, cancellationToken);
        return Ok(ApiResponse.Ok("Unit assigned to reservation successfully."));
    }

    /// <summary>
    /// Tạo biên bản bàn giao kho (Handover).
    /// </summary>
    [HttpPost("handovers")]
    [ProducesResponseType(typeof(ApiResponse<StaffHandoverResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateHandover(
        [FromBody] CreateStaffHandoverRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.CreateHandoverAsync(userId, request, cancellationToken);
        return Ok(ApiResponse<StaffHandoverResultDto>.Ok(result, "Handover created successfully."));
    }

    /// <summary>
    /// Danh sách hợp đồng quá hạn tại cơ sở.
    /// </summary>
    [HttpGet("overdue-agreements")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<OverdueAgreementDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetOverdueAgreements(
        [FromQuery] long? facilityId,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var list = await _staffService.GetOverdueAgreementsAsync(userId, facilityId, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<OverdueAgreementDto>>.Ok(list, "Overdue agreements retrieved successfully."));
    }

    /// <summary>
    /// Khóa quyền truy cập cửa đối với hợp đồng quá hạn nợ.
    /// </summary>
    [HttpPost("agreements/{agreementId:long}/lock-access")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> LockAgreementAccess(
        [FromRoute] long agreementId,
        [FromBody] LockAccessRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        await _staffService.LockAgreementAccessAsync(userId, agreementId, request, cancellationToken);
        return Ok(ApiResponse.Ok("Agreement access locked successfully."));
    }

    /// <summary>
    /// Tạo yêu cầu bảo trì / sửa chữa ô kho.
    /// </summary>
    [HttpPost("units/{unitId:long}/maintenance-orders")]
    [ProducesResponseType(typeof(ApiResponse<MaintenanceWorkOrderDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateMaintenanceOrder(
        [FromRoute] long unitId,
        [FromBody] CreateMaintenanceWorkOrderRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.CreateMaintenanceOrderAsync(userId, unitId, request, cancellationToken);
        return Ok(ApiResponse<MaintenanceWorkOrderDto>.Ok(result, "Maintenance work order created successfully."));
    }

    // ==========================================
    // HELPER
    // ==========================================

    private bool TryGetUserId(out long userId)
    {
        userId = 0;
        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return !string.IsNullOrEmpty(claim) && long.TryParse(claim, out userId);
    }

    // ==========================================
    // MODULE 3: Báo Cáo Xử Lý Sự Cố Ticket
    // ==========================================

    /// <summary>
    /// Staff kiểm tra thực tế sự cố và gửi báo cáo (Resolved hoặc Severe_Need_Relocation).
    /// </summary>
    [HttpPost("tickets/{ticketId:long}/report")]
    [ProducesResponseType(typeof(ApiResponse<StaffTicketReportResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SubmitTicketReport(
        [FromRoute] long ticketId,
        [FromBody] StaffSubmitTicketReportRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.SubmitTicketReportAsync(userId, ticketId, request, cancellationToken);
        return Ok(ApiResponse<StaffTicketReportResultDto>.Ok(result, "Ticket report submitted successfully."));
    }

    // ==========================================
    // MODULE 4: Biên Bản Nghiệm Thu Trả Kho & Hoàn Cọc
    // ==========================================

    /// <summary>
    /// Danh sách nhiệm vụ kiểm tra/nghiệm thu ô kho (Move-out / Check-out) của Staff tại cơ sở.
    /// </summary>
    [HttpGet("inspections")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<StaffAssignedInspectionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAssignedInspections(
        [FromQuery] long? facilityId,
        [FromQuery] string? status,
        [FromQuery] DateOnly? date,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var list = await _staffService.GetAssignedInspectionsAsync(userId, facilityId, status, date, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<StaffAssignedInspectionDto>>.Ok(list, "Assigned inspections retrieved successfully."));
    }
    // ==========================================

    /// <summary>
    /// Staff gửi biên bản nghiệm thu hiện trạng ô kho (0đ, hỏng trong cọc, hoặc hỏng vượt cọc).
    /// </summary>
    [HttpPost("inspections/{inspectionId:long}/submit")]
    [ProducesResponseType(typeof(ApiResponse<StaffInspectionResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SubmitInspectionReport(
        [FromRoute] long inspectionId,
        [FromBody] StaffSubmitInspectionReportRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.SubmitInspectionReportAsync(userId, inspectionId, request, cancellationToken);
        return Ok(ApiResponse<StaffInspectionResultDto>.Ok(result, "Inspection report and deposit settlement processed successfully."));
    }

    /// <summary>
    /// Danh sách chờ hoàn cọc tại cơ sở (bao gồm hoàn tiền mặt tại quầy hoặc thông tin bank khách đã nhập).
    /// </summary>
    [HttpGet("refunds/queue")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<StaffRefundQueueItemDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPendingRefundsQueue(
        [FromQuery] long? facilityId,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.GetPendingRefundsQueueAsync(userId, facilityId, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<StaffRefundQueueItemDto>>.Ok(result, "Pending refunds queue retrieved successfully."));
    }

    /// <summary>
    /// Staff (hoặc Manager) xác nhận chi trả tiền mặt trực tiếp tại quầy cho khách hàng.
    /// Chỉ thực hiện khi khách nhận tiền mặt tại quầy (chưa chuyển sang luồng Manager chuyển khoản ngân hàng).
    /// </summary>
    [HttpPost("refunds/{refundId:long}/counter-cash-payout")]
    [ProducesResponseType(typeof(ApiResponse<StaffCounterCashPayoutResultDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CounterCashPayout(
        [FromRoute] long refundId,
        [FromBody] StaffCounterCashPayoutRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.ProcessCounterCashPayoutAsync(userId, refundId, request, cancellationToken);
        return Ok(ApiResponse<StaffCounterCashPayoutResultDto>.Ok(result, result.Message));
    }

    /// <summary>
    /// [Legacy Fallback] Xác nhận chi trả hoàn cọc.
    /// LƯU Ý: Nếu paymentMethod là bank_transfer, hệ thống từ chối (403 Forbidden) vì luồng chuyển khoản do Facility Manager trực tiếp thực hiện ngoài đời thực.
    /// </summary>
    [HttpPost("refunds/confirm-payment")]
    [ProducesResponseType(typeof(ApiResponse<StaffCounterCashPayoutResultDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ConfirmRefundPayment(
        [FromBody] StaffConfirmRefundPaymentRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        if (string.Equals(request.PaymentMethod, "bank_transfer", StringComparison.OrdinalIgnoreCase))
        {
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Fail("Nhân viên không có quyền chuyển khoản ngân hàng. Luồng chuyển khoản do Quản lý cơ sở (Facility Manager) trực tiếp thực hiện ngoài đời thực."));
        }

        var result = await _staffService.ProcessCounterCashPayoutAsync(
            userId, request.RefundId, new StaffCounterCashPayoutRequest { ProofImageUrl = request.ReceiptPhotoUrl, Note = request.Note }, cancellationToken);
        return Ok(ApiResponse<StaffCounterCashPayoutResultDto>.Ok(result, "Đã chi trả tiền mặt tại quầy và tất toán hợp đồng thành công."));
    }

    // ==========================================
    // MODULE 5: Đối chiếu ảnh hiện trạng bàn giao & trả kho (Handover Comparison)
    // ==========================================

    [HttpGet("agreements/{agreementId:long}/handover-comparison")]
    [ProducesResponseType(typeof(ApiResponse<AgreementHandoverComparisonDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAgreementHandoverComparison(
        [FromRoute] long agreementId,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(ApiResponse.Fail("Cannot identify user identity from token."));

        var result = await _staffService.GetAgreementHandoverComparisonAsync(userId, agreementId, cancellationToken);
        return Ok(ApiResponse<AgreementHandoverComparisonDto>.Ok(result, "Retrieved handover condition comparison successfully."));
    }
}
