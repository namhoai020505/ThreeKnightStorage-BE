using ThreeKnightStorage.Domain.Common;

namespace ThreeKnightStorage.Domain.Errors;

public static class ShiftSwapErrors
{
    public static readonly Error NotFound = Error.NotFound(
        "ShiftSwap.NotFound",
        "Shift swap request was not found.");

    public static readonly Error CannotSwapWithSelf = Error.Validation(
        "ShiftSwap.CannotSwapWithSelf",
        "Cannot create a shift swap request with yourself. A peer staff member is required.");

    public static readonly Error SameShiftNotAllowed = Error.Validation(
        "ShiftSwap.SameShiftNotAllowed",
        "Requester shift and target shift must be two distinct shifts.");

    public static readonly Error DifferentFacilityNotAllowed = Error.Validation(
        "ShiftSwap.DifferentFacilityNotAllowed",
        "Both shifts and both staff members must belong to the same facility.");

    public static readonly Error TargetEmployeeNotInFacility = Error.Validation(
        "ShiftSwap.TargetEmployeeNotInFacility",
        "Target staff member does not have an active assignment at this facility.");

    public static readonly Error ShiftNotEligibleForSwap = Error.Conflict(
        "ShiftSwap.ShiftNotEligibleForSwap",
        "Only upcoming non-cancelled, non-completed shifts can be swapped.");

    public static readonly Error AssignmentNotScheduled = Error.Conflict(
        "ShiftSwap.AssignmentNotScheduled",
        "Both shift assignments must be in 'scheduled' status to perform a 1-1 shift swap.");

    public static readonly Error EmployeeAlreadyAssignedToTargetShift = Error.Conflict(
        "ShiftSwap.EmployeeAlreadyAssignedToTargetShift",
        "One of the staff members is already assigned to the other shift.");

    public const string CutoffDeadlinePassedCode = "ShiftSwap.CutoffDeadlinePassed";

    public static readonly Error CutoffDeadlinePassed = CutoffDeadlinePassedFor(Constants.ShiftSwapConstants.DefaultCutoffHours);

    public static Error CutoffDeadlinePassedFor(int cutoffHours) => Error.Validation(
        CutoffDeadlinePassedCode,
        $"Shift swap requests must be submitted at least {cutoffHours} hours before the start time of both shifts.");

    public static readonly Error OpenSwapAlreadyExists = Error.Conflict(
        "ShiftSwap.OpenSwapAlreadyExists",
        "An active shift swap request already exists for one of these shift assignments.");

    public static readonly Error NotTargetEmployee = Error.Forbidden(
        "ShiftSwap.NotTargetEmployee",
        "Only the target peer staff member can accept or reject this shift swap request.");

    public static readonly Error NotRequesterEmployee = Error.Forbidden(
        "ShiftSwap.NotRequesterEmployee",
        "Only the requester staff member can cancel this shift swap request.");

    public static readonly Error PeerApprovalRequired = Error.Conflict(
        "ShiftSwap.PeerApprovalRequired",
        "Manager cannot approve a shift swap request before the target peer accepts it.");

    public static readonly Error InvalidSwapState = Error.Conflict(
        "ShiftSwap.InvalidSwapState",
        "Shift swap request is not in a valid status for this action.");

    public static readonly Error NoteTooLong = Error.Validation(
        "ShiftSwap.NoteTooLong",
        "Reason or response note cannot exceed 500 characters.");
}
