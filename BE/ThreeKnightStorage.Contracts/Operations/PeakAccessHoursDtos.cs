namespace ThreeKnightStorage.Contracts.Operations;

public class PeakAccessHoursQueryParameters
{
    public long? FacilityId { get; set; }
    public DateTimeOffset? From { get; set; }
    public DateTimeOffset? To { get; set; }
    public string? Result { get; set; }
}

public record PeakAccessSlotDto(
    int SlotIndex,
    string Label,
    int StartHour,
    int EndHour,
    int GrantedCount,
    int DeniedCount,
    int ErrorCount,
    int TotalEvents,
    int CheckInCount,
    int CheckOutCount,
    int ShiftCount,
    int AssignedStaffCount,
    int ShiftAssignmentCount,
    int AttendedAssignmentCount
);

public record PeakAccessHoursResponseDto(
    long? FacilityId,
    string? FacilityName,
    string EffectiveTimezone,
    IReadOnlyList<long> ScopedFacilityIds,
    DateTimeOffset From,
    DateTimeOffset To,
    string ResultFilter,
    int SlotDurationHours,
    int TotalGrantedCount,
    int TotalDeniedCount,
    int TotalErrorCount,
    int TotalEvents,
    int TotalCheckInCount,
    int TotalCheckOutCount,
    PeakAccessSlotDto? PeakSlot,
    PeakAccessSlotDto? PeakCheckInSlot,
    PeakAccessSlotDto? PeakCheckOutSlot,
    IReadOnlyList<PeakAccessSlotDto> Slots
);
