namespace ThreeKnightStorage.Contracts.Customer.Facilities;

public record ShiftCoverageSlotDto(
    long ShiftId,
    string ShiftName,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    string ShiftStatus,
    int AssignedStaffCount,
    int ActiveCheckedInStaffCount
);

public record FacilityShiftCoverageDto(
    long FacilityId,
    string FacilityName,
    string FacilityTimezone,
    DateOnly Date,
    DateTimeOffset EvaluatedAt,
    bool HasAssignedShiftOnDate,
    int AssignedShiftCountOnDate,
    int AssignedStaffCountOnDate,
    bool HasActiveStaffOnShiftNow,
    int ActiveStaffOnShiftNowCount,
    string? WarningCode,
    string? WarningMessage,
    IReadOnlyList<ShiftCoverageSlotDto> ShiftsOnDate
);
