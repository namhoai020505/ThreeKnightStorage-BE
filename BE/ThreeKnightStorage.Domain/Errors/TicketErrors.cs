using ThreeKnightStorage.Domain.Common;

namespace ThreeKnightStorage.Domain.Errors;

public static class TicketErrors
{
    public static readonly Error TicketNotFound =
        Error.NotFound("Ticket.NotFound", "Support ticket was not found or does not belong to you.");

    public static readonly Error FacilityNotFound =
        Error.NotFound("Ticket.FacilityNotFound", "Facility was not found.");

    public static readonly Error AgreementNotFound =
        Error.NotFound("Ticket.AgreementNotFound", "Rental agreement was not found or does not belong to specified customer/facility.");

    public static readonly Error StorageUnitNotFound =
        Error.NotFound("Ticket.StorageUnitNotFound", "Storage unit was not found in this facility.");

    public static readonly Error StorageUnitNotBelongToAgreement =
        Error.Validation("Ticket.StorageUnitNotBelongToAgreement", "Storage unit does not belong to the specified rental agreement.");

    public static readonly Error InvalidCategory =
        Error.Validation("Ticket.InvalidCategory", "Invalid ticket category specified.");

    public static readonly Error InvalidPriority =
        Error.Validation("Ticket.InvalidPriority", "Invalid ticket priority specified.");

    public static readonly Error TicketClosed =
        Error.Validation("Ticket.TicketClosed", "Cannot perform this action on a ticket that is closed or cancelled.");

    public static readonly Error InvalidRatingScore =
        Error.Validation("Ticket.InvalidRatingScore", "Rating score must be an integer between 1 and 5.");

    public static readonly Error TicketAlreadyRated =
        Error.Conflict("Ticket.AlreadyRated", "This support ticket has already been confirmed and rated.");

    public static readonly Error TicketNotResolved =
        Error.Validation("Ticket.NotResolved", "Ticket must be resolved by staff before customer can confirm and rate.");

    public static readonly Error EmptyMessage =
        Error.Validation("Ticket.EmptyMessage", "Message body cannot be empty.");

    public static readonly Error CheckInTargetRequired =
        Error.Validation("Ticket.CheckInTargetRequired", "Either AgreementId or ReservationId is required to request urgent check-in assistance.");

    public static readonly Error CheckInTargetMismatch =
        Error.Validation("Ticket.CheckInTargetMismatch", "Specified agreement does not belong to the specified reservation.");

    public static readonly Error ReservationNotFound =
        Error.NotFound("Ticket.ReservationNotFound", "Reservation was not found or does not belong to the authenticated customer.");

    public static readonly Error AlreadyCheckedIn =
        Error.Conflict("Ticket.AlreadyCheckedIn", "This rental agreement or reservation has already completed check-in.");

    public static readonly Error CheckInNotEligible =
        Error.Conflict("Ticket.CheckInNotEligible", "This rental agreement or reservation is not eligible for check-in assistance.");

    public static readonly Error StaffCurrentlyOnShift =
        Error.Conflict("Ticket.StaffCurrentlyOnShift", "A staff member is currently checked in on shift at this facility. Please proceed directly to the counter for in-person check-in.");

    public const string UrgentCheckInCooldownCode = "Ticket.UrgentCheckInCooldownActive";
    public const string UrgentCheckInDailyLimitCode = "Ticket.UrgentCheckInDailyLimitReached";

    public static readonly Error UrgentCheckInAlreadyOpen =
        Error.TooManyRequests("Ticket.UrgentCheckInAlreadyOpen", "An urgent check-in assistance request is already open for this booking. Please wait for facility staff/manager response.");

    public static Error UrgentCheckInCooldownActiveFor(int cooldownMinutes) =>
        Error.TooManyRequests(
            UrgentCheckInCooldownCode,
            $"You already sent an urgent check-in assistance request recently. Please wait {cooldownMinutes} minutes before sending another one.");

    public static Error UrgentCheckInDailyLimitReachedFor(int maxPerDay) =>
        Error.TooManyRequests(
            UrgentCheckInDailyLimitCode,
            $"You have reached the maximum of {maxPerDay} urgent check-in assistance requests in the last 24 hours.");
}
