using ThreeKnightStorage.Domain.Common;

namespace ThreeKnightStorage.Domain.Errors;

public static class AdminErrors
{
    public static readonly Error UserNotFound =
        Error.NotFound("Admin.UserNotFound", "The specified user account was not found.");

    public static readonly Error EmailAlreadyExists =
        Error.Conflict("Admin.EmailAlreadyExists", "A user account with this email address already exists.");

    public static readonly Error CannotDeactivateSelf =
        Error.Validation("Admin.CannotDeactivateSelf", "Administrators cannot deactivate or lock their own account.");

    public static readonly Error CannotDemoteSelf =
        Error.Validation("Admin.CannotDemoteSelf", "Administrators cannot remove the system administrator role from their own account.");

    public static readonly Error InvalidRole =
        Error.Validation("Admin.InvalidRole", "One or more specified roles are invalid or not permitted for this operation.");

    public static readonly Error InvalidStatus =
        Error.Validation("Admin.InvalidStatus", "Invalid account status specified. Supported statuses are 'active', 'locked', 'disabled'.");

    public static readonly Error EmployeeProfileNotFound =
        Error.NotFound("Admin.EmployeeProfileNotFound", "The employee profile for the specified user was not found.");

    public static readonly Error FacilityNotFound =
        Error.NotFound("Admin.FacilityNotFound", "The target facility was not found.");

    public static readonly Error AssignmentNotFound =
        Error.NotFound("Admin.AssignmentNotFound", "The staff facility assignment record was not found.");

        public static readonly Error AssignmentAlreadyRevoked =
        Error.Conflict("Admin.AssignmentAlreadyRevoked", "The staff facility assignment has already been revoked or ended.");

    public static readonly Error AssignmentAlreadyExists =
        Error.Conflict("Admin.AssignmentAlreadyExists", "The employee already has an active assignment for this facility.");

    public static readonly Error InvalidAssignmentRole =
        Error.Validation("Admin.InvalidAssignmentRole", "Invalid assignment role. Only 'facility_staff' or 'facility_manager' are allowed.");

    public static readonly Error InvalidAssignmentDates =
        Error.Validation("Admin.InvalidAssignmentDates", "The end date of the assignment must be after the start date.");

    public static readonly Error PasswordRequired =
        Error.Validation("Admin.PasswordRequired", "A strong password is required for internal account creation (min 6 characters).");

    public static readonly Error EmployeeCodeAlreadyExists =
        Error.Conflict("Admin.EmployeeCodeAlreadyExists", "An employee profile with this employee code already exists.");

    public static readonly Error EmployeeInactive =
        Error.Validation("Admin.EmployeeInactive", "Cannot assign an inactive, locked, or terminated employee to a facility.");

    public static readonly Error FacilityNotActive =
        Error.Validation("Admin.FacilityNotActive", "Cannot assign staff to an inactive or non-operational facility.");

    public static readonly Error InvalidInitialFacilityRole =
        Error.Validation("Admin.InvalidInitialFacilityRole", "Initial facility assignment is only applicable for facility_staff or facility_manager roles.");

    // ==========================================
    // Facility Management
    // ==========================================

    public static readonly Error DuplicateFacilityCode =
        Error.Conflict("Admin.DuplicateFacilityCode", "A facility with this code already exists.");

    public static readonly Error InvalidFacilityStatus =
        Error.Validation("Admin.InvalidFacilityStatus", "Invalid facility status. Allowed values: active, inactive, maintenance.");

    public static readonly Error InvalidTimezone =
        Error.Validation("Admin.InvalidTimezone", "The specified timezone is not a valid time zone identifier.");

    public static readonly Error FacilityHasActiveOperations =
        Error.Conflict("Admin.FacilityHasActiveOperations", "Cannot deactivate a facility while active rentals, reserved units, or transfers in transit remain. Use suspended_new_bookings instead.");
}
