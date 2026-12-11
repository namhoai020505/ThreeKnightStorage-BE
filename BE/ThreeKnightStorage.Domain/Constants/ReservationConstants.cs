namespace ThreeKnightStorage.Domain.Constants;

public static class ReservationStatusConstants
{
    public const string Pending = "pending";
    public const string AwaitingDeposit = "awaiting_deposit";
    public const string Confirmed = "confirmed";
    public const string CheckedIn = "checked_in";
    public const string Converted = "converted";
    public const string Completed = "completed";
    public const string NoShow = "no_show";
    public const string Cancelled = "cancelled";
    public const string Expired = "expired";
}

public static class AllocationStatusConstants
{
    public const string Active = "active";
    public const string Consumed = "consumed";
    public const string Released = "released";
    public const string Cancelled = "released";
    public const string Expired = "expired";
    public const string Completed = "released";
}

public static class AllocationKindConstants
{
    public const string Reservation = "reservation_hold";
    public const string ReservationHold = "reservation_hold";
    public const string Agreement = "rental";
    public const string Rental = "rental";
    public const string Transfer = "transfer";
}

public static class StorageUnitStatusConstants
{
    public const string Available = "available";
    public const string Reserved = "reserved";
    public const string Occupied = "occupied";
    public const string PendingInspection = "pending_inspection";
    public const string Maintenance = "maintenance";
    public const string UnderMaintenance = "maintenance";
    public const string UnderMaintenanceValue = "under_maintenance";
    public const string Cleaning = "cleaning";
    public const string Damaged = "damaged";
    public const string OutOfService = "out_of_service";
    public const string InUse = "occupied";
}

public static class ReservationRealtimeReasonConstants
{
    public const string HoldCreated = "reservation_hold_created";
    public const string Cancelled = "reservation_cancelled";
    public const string HoldExpired = "reservation_hold_expired";
}

public static class SqlAllocationErrorCodeConstants
{
    /// <summary>SQL trigger trg_unit_allocation_no_overlap: overlapping active unit allocation.</summary>
    public const int AllocationOverlap = 51006;

    /// <summary>SQL trigger trg_unit_allocations_validate_scope: storage unit is not bookable.</summary>
    public const int UnitNotBookable = 51025;
}

