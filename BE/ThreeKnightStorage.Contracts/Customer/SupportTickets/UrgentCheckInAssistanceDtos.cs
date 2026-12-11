namespace ThreeKnightStorage.Contracts.Customer.SupportTickets;

public record CreateUrgentCheckInAssistanceRequest(
    long? AgreementId = null,
    long? ReservationId = null,
    string? Note = null,
    string? ContactPhone = null
);

public record UrgentCheckInAssistanceResponseDto(
    SupportTicketSummaryDto Ticket,
    long FacilityId,
    string FacilityName,
    long? AgreementId,
    long? ReservationId,
    bool HasActiveStaffOnShiftNow,
    bool HasAssignedShiftToday,
    int CooldownMinutes,
    DateTimeOffset NextAllowedAt
);
