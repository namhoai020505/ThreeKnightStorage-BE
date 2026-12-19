using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Customer.Rentals;
using ThreeKnightStorage.Contracts.Staff;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Interfaces;

public interface IFacilityStaffService
{
    // Flow 3 Access Events Monitoring
    Task<PagedResult<StaffAccessEventDto>> GetAccessEventsAsync(
        long employeeUserId,
        long? facilityId = null,
        long? agreementId = null,
        long? unitId = null,
        string? result = null,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        int page = PaginationConstants.DefaultPageNumber,
        int pageSize = PaginationConstants.DefaultPageSize,
        CancellationToken cancellationToken = default);

    Task<StaffAccessEventDto> RecordAccessEventAsync(
        long employeeUserId,
        CreateStaffAccessEventRequest request,
        CancellationToken cancellationToken = default);

    Task<StaffLockAccessResponseDto> LockAgreementAccessV1Async(
        long employeeUserId,
        long agreementId,
        LockAccessRequest request,
        CancellationToken cancellationToken = default);

    // ==========================================
    // 0. STAFF ASSIGNED FACILITY INFO
    // ==========================================
    Task<StaffFacilityInfoDto> GetMyFacilityAsync(long employeeUserId, CancellationToken cancellationToken = default);

    // ==========================================
    // 1. UNIT AVAILABILITY & DETAILS (Nhóm 1)
    // ==========================================
    Task<IReadOnlyList<StaffUnitGridDto>> GetUnitsAsync(
        long employeeUserId,
        long? facilityId = null,
        string? status = null,
        long? unitTypeId = null,
        string? sizeCategory = null,
        CancellationToken cancellationToken = default);

    Task<StaffUnitDetailDto> GetUnitDetailAsync(
        long employeeUserId,
        long unitId,
        CancellationToken cancellationToken = default);

    // ==========================================
    // ==========================================
    // 2. WALK-IN BOOKING AT COUNTER (Nhom 2) - [DA VO HIEU HOA]
    // ==========================================

    Task<StaffWalkInBookingResponse> CreateWalkInBookingAsync(
        long employeeUserId,
        StaffWalkInBookingRequest request,
        CancellationToken cancellationToken = default);
    // 3. QR VERIFY & CONFIRM ACTION (Nhóm 3)
    // ==========================================
    Task<StaffQrVerifyResponse> VerifyQrAsync(
        long employeeUserId,
        StaffQrVerifyRequest request,
        CancellationToken cancellationToken = default);

    Task<StaffConfirmQrActionResultDto> ConfirmQrActionAsync(
        long employeeUserId,
        StaffConfirmQrActionRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StaffTransferHandoverDto>> GetTransferHandoversAsync(
        long employeeUserId,
        long? facilityId = null,
        CancellationToken cancellationToken = default);

    // V1 Flow 2 Counter Check-In & Handover
    Task<IReadOnlyList<StaffReservationLookupDto>> LookupReservationsV1Async(
        long employeeUserId,
        long? facilityId = null,
        string? query = null,
        string? status = "confirmed",
        CancellationToken cancellationToken = default);

    Task<VerifyCheckInQrResponse> VerifyCheckInQrAsync(
        long employeeUserId,
        VerifyCheckInQrRequest request,
        CancellationToken cancellationToken = default);

    Task<AssignReservationUnitResponse> AssignReservationUnitV1Async(
        long employeeUserId,
        long reservationId,
        AssignReservationUnitRequest request,
        CancellationToken cancellationToken = default);

    Task<ConfirmCheckInResponse> ConfirmCheckInAsync(
        long employeeUserId,
        ConfirmCheckInRequest request,
        CancellationToken cancellationToken = default);

    // ==========================================
    // 4. LOGISTICS & MAINTENANCE TICKETS (Nhóm 4)
    // ==========================================
    Task<IReadOnlyList<StaffLogisticsTicketDto>> GetLogisticsTicketsAsync(
        long employeeUserId,
        long? facilityId = null,
        string? category = null,
        string? status = null,
        bool? onlyAssignedToMe = null,
        CancellationToken cancellationToken = default);

    Task AssignTicketToStaffAsync(
        long employeeUserId,
        long ticketId,
        CancellationToken cancellationToken = default);

    Task<TicketChargeProposalDto> ProposeTicketChargeAsync(
        long employeeUserId,
        long ticketId,
        StaffProposeChargeRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StaffEffectiveFeeRuleDto>> GetEffectiveIncidentFeeRulesAsync(
        long employeeUserId,
        long? facilityId = null,
        CancellationToken cancellationToken = default);

    Task<StaffCompleteTicketResultDto> CompleteTicketAsync(
        long employeeUserId,
        long ticketId,
        StaffCompleteTicketRequest request,
        CancellationToken cancellationToken = default);

    // MODULE 3: Staff submits ticket report (Resolved / Severe_Need_Relocation)
    Task<StaffTicketReportResultDto> SubmitTicketReportAsync(
        long employeeUserId,
        long ticketId,
        StaffSubmitTicketReportRequest request,
        CancellationToken cancellationToken = default);

    Task<StaffLogisticsTicketDto> CreateCheckInIncidentTicketAsync(
        long employeeUserId,
        StaffCreateCheckInIncidentTicketRequest request,
        CancellationToken cancellationToken = default);

    // ==========================================
    // 5. SHIFTS & WORK SCHEDULE
    // ==========================================
    Task<IReadOnlyList<StaffShiftScheduleDto>> GetStaffShiftsAsync(
        long employeeUserId,
        long? facilityId = null,
        DateTimeOffset? fromDate = null,
        DateTimeOffset? toDate = null,
        CancellationToken cancellationToken = default);

    Task<StaffShiftScheduleDto> CheckInShiftAsync(long employeeUserId, long shiftId, CancellationToken cancellationToken = default);
    Task<StaffShiftScheduleDto> CheckOutShiftAsync(long employeeUserId, long shiftId, CancellationToken cancellationToken = default);

    // ==========================================
    // 6. INSPECTION & DEPOSIT SETTLEMENT (MODULE 4)
    // ==========================================
    Task<IReadOnlyList<StaffAssignedInspectionDto>> GetAssignedInspectionsAsync(
        long employeeUserId,
        long? facilityId = null,
        string? status = null,
        DateOnly? date = null,
        CancellationToken cancellationToken = default);

    Task<StaffInspectionResultDto> SubmitInspectionReportAsync(
        long employeeUserId,
        long inspectionId,
        StaffSubmitInspectionReportRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StaffRefundQueueItemDto>> GetPendingRefundsQueueAsync(
        long employeeUserId,
        long? facilityId = null,
        CancellationToken cancellationToken = default);

    Task<StaffRefundQueueItemDto> ConfirmRefundPaymentAsync(
        long employeeUserId,
        StaffConfirmRefundPaymentRequest request,
        CancellationToken cancellationToken = default);

    Task<StaffCounterCashPayoutResultDto> ProcessCounterCashPayoutAsync(
        long employeeUserId,
        long refundId,
        StaffCounterCashPayoutRequest request,
        CancellationToken cancellationToken = default);

    Task<AgreementHandoverComparisonDto> GetAgreementHandoverComparisonAsync(
        long employeeUserId,
        long agreementId,
        CancellationToken cancellationToken = default);

    // ==========================================
    // STORED ITEMS PHYSICAL VERIFICATION & HISTORY
    // ==========================================
    Task<RentalStoredItemsResponseDto> GetAgreementStoredItemsAsync(
        long employeeUserId,
        long agreementId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StoredItemHistoryEntryDto>> GetAgreementStoredItemHistoryAsync(
        long employeeUserId,
        long agreementId,
        long? itemId = null,
        CancellationToken cancellationToken = default);

    Task<StoredItemDto> VerifyStoredItemAsync(
        long employeeUserId,
        long agreementId,
        long itemId,
        VerifyStoredItemRequest request,
        CancellationToken cancellationToken = default);

    // ==========================================
    // SHIFT SWAP (1-1 PEER SWAP)
    // ==========================================
    Task<IReadOnlyList<ShiftSwapCandidateDto>> GetShiftSwapCandidatesAsync(
        long employeeUserId,
        long requesterShiftId,
        bool sameDayOnly = true,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ShiftSwapRequestDto>> GetShiftSwapRequestsAsync(
        long employeeUserId,
        long? facilityId = null,
        string? status = null,
        CancellationToken cancellationToken = default);

    Task<ShiftSwapRequestDto> CreateShiftSwapRequestAsync(
        long employeeUserId,
        CreateShiftSwapRequest request,
        CancellationToken cancellationToken = default);

    Task<ShiftSwapRequestDto> RespondShiftSwapRequestAsync(
        long employeeUserId,
        long swapRequestId,
        RespondShiftSwapRequest request,
        CancellationToken cancellationToken = default);

    Task<ShiftSwapRequestDto> CancelShiftSwapRequestAsync(
        long employeeUserId,
        long swapRequestId,
        CancellationToken cancellationToken = default);

    // ==========================================
    // LEGACY METHODS (Kept for compatibility)
    // ==========================================
    Task<IReadOnlyList<StaffTaskDto>> GetStaffTasksAsync(long employeeUserId, long? facilityId = null, CancellationToken cancellationToken = default);
    Task<StaffTaskDto> UpdateStaffTaskStatusAsync(long employeeUserId, long taskId, UpdateStaffTaskStatusRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StaffReservationLookupDto>> LookupReservationsAsync(long employeeUserId, string? query, long? facilityId = null, CancellationToken cancellationToken = default);
    Task AssignUnitToReservationAsync(long employeeUserId, long reservationId, AssignUnitToReservationRequest request, CancellationToken cancellationToken = default);
    Task<StaffHandoverResultDto> CreateHandoverAsync(long employeeUserId, CreateStaffHandoverRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StaffMoveOutSummaryDto>> GetMoveOutsAsync(long employeeUserId, long? facilityId = null, DateOnly? date = null, CancellationToken cancellationToken = default);
    Task<InspectMoveOutResultDto> InspectMoveOutAsync(long employeeUserId, long moveOutId, InspectMoveOutRequest request, CancellationToken cancellationToken = default);
    [Obsolete("Use GetLogisticsTicketsAsync instead.")]
    Task<IReadOnlyList<StaffSupportTicketDto>> GetFacilityTicketsAsync(long? facilityId = null, string? status = null, CancellationToken cancellationToken = default);
    Task AssignTicketToMeAsync(long employeeUserId, long ticketId, CancellationToken cancellationToken = default);
    Task<StaffTicketMessageDto> AddStaffTicketMessageAsync(long employeeUserId, long ticketId, AddStaffTicketMessageRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StaffTicketMessageDto>> GetTicketMessagesAsync(long employeeUserId, long ticketId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StaffTicketMessageDto>> GetTicketMessagesAsync(long ticketId, CancellationToken cancellationToken = default);
    Task<TicketChargeProposalDto> ProposeTicketChargeAsync(long employeeUserId, long ticketId, ProposeTicketChargeRequest request, CancellationToken cancellationToken = default);
    Task ResolveTicketAsync(long employeeUserId, long ticketId, ResolveTicketRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StaffFacilityUnitDto>> GetFacilityUnitsAsync(long employeeUserId, long facilityId, CancellationToken cancellationToken = default);
    Task UpdateUnitStatusAsync(long employeeUserId, long unitId, UpdateUnitStatusRequest request, CancellationToken cancellationToken = default);
    Task<MaintenanceWorkOrderDto> CreateMaintenanceOrderAsync(long employeeUserId, long unitId, CreateMaintenanceWorkOrderRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OverdueAgreementDto>> GetOverdueAgreementsAsync(long employeeUserId, long? facilityId = null, CancellationToken cancellationToken = default);
    Task LockAgreementAccessAsync(long employeeUserId, long agreementId, LockAccessRequest request, CancellationToken cancellationToken = default);
}
