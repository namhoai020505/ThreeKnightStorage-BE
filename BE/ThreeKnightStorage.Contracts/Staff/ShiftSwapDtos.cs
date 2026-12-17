namespace ThreeKnightStorage.Contracts.Staff;

public record CreateShiftSwapRequest(
    long RequesterShiftId,
    long TargetShiftId,
    long TargetEmployeeId,
    string? Reason = null
);

public record RespondShiftSwapRequest(
    bool Accept,
    string? Note = null
);

public record ManagerDecideShiftSwapRequest(
    string Decision,
    string? Note = null
);

public record ShiftSwapCandidateDto(
    long EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    long ShiftId,
    string ShiftName,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    string DutyRole
);

public record ShiftSwapRequestDto(
    long Id,
    long FacilityId,
    string FacilityName,
    long RequesterEmployeeId,
    string RequesterEmployeeCode,
    string RequesterEmployeeName,
    long RequesterShiftId,
    string RequesterShiftName,
    DateTimeOffset RequesterShiftStartsAt,
    DateTimeOffset RequesterShiftEndsAt,
    long TargetEmployeeId,
    string TargetEmployeeCode,
    string TargetEmployeeName,
    long TargetShiftId,
    string TargetShiftName,
    DateTimeOffset TargetShiftStartsAt,
    DateTimeOffset TargetShiftEndsAt,
    string Status,
    string? Reason,
    DateTimeOffset? PeerRespondedAt,
    string? PeerResponseNote,
    long? ManagerReviewedBy,
    string? ManagerReviewedByName,
    DateTimeOffset? ManagerReviewedAt,
    string? ManagerDecisionNote,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt
);
