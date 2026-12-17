namespace ThreeKnightStorage.Domain.Constants;

public static class NotificationRoutes
{
    public const string Base = "api/notifications";
    public const string V1Base = "api/v1/notifications";
    public const string UnreadCount = "unread-count";
    public const string MarkRead = "{id:long}/read";
    public const string MarkAllRead = "read-all";
}

public static class NotificationDefaults
{
    public const int DefaultPageNumber = 1;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int MaxSubjectLength = 255;
    public const int MaxDeduplicationKeyLength = 255;
    public const string DefaultCultureName = "vi-VN";
    public const string DefaultDateFormat = "dd/MM/yyyy";
    public const string DefaultCurrencySuffix = " đ";
    public const string SystemWideLabel = "Toàn hệ thống";

    public static readonly string[] DefaultDestinationFacilityTransferRoles =
    [
        RoleConstants.FacilityManager,
        RoleConstants.FacilityStaff
    ];

    public static readonly string[] DefaultSourceFacilityTransferApprovalRoles =
    [
        RoleConstants.FacilityManager
    ];

    public static readonly string[] DefaultFacilityOperationsRoles =
    [
        RoleConstants.FacilityManager,
        RoleConstants.FacilityStaff
    ];
}

public static class NotificationTemplateCodes
{
    // Flow 4: Pricing, Fees, Policies & Promotions
    public const string PriceRateUpdated = "price_rate_updated";
    public const string PriceRateUpdatedInternal = "price_rate_updated_internal";
    public const string RateChangeRequestSubmitted = "rate_change_request_submitted";
    public const string RateChangeRequestApproved = "rate_change_request_approved";
    public const string RateChangeRequestRejected = "rate_change_request_rejected";
    public const string FeeRuleUpdated = "fee_rule_updated";
    public const string FeeRuleUpdatedInternal = "fee_rule_updated_internal";
    public const string PriceRangeUpdatedInternal = "price_range_updated_internal";
    public const string PolicyVersionPublishedCustomer = "policy_version_published_customer";
    public const string PolicyVersionPublishedInternal = "policy_version_published_internal";
    public const string PromotionLaunched = "promotion_launched";
    public const string PromotionLaunchedInternal = "promotion_launched_internal";

    // Flow 3/5: Transfers (cross-facility & same-facility)
    public const string IncomingCrossFacilityTransferRequested = "incoming_cross_facility_transfer_requested";
    public const string OutgoingTransferApprovalNeeded = "outgoing_transfer_approval_needed";
    public const string TransferFeesAcceptedSource = "transfer_fees_accepted_source";
    public const string IncomingCrossFacilityTransferApproved = "incoming_cross_facility_transfer_approved";
    public const string IncomingCrossFacilityTransferRejected = "incoming_cross_facility_transfer_rejected";
    public const string IncomingCrossFacilityTransferCancelled = "incoming_cross_facility_transfer_cancelled";
    public const string IncomingCrossFacilityTransferCompleted = "incoming_cross_facility_transfer_completed";
    public const string TransferApprovedCustomer = "transfer_approved_customer";
    public const string TransferRejectedCustomer = "transfer_rejected_customer";
    public const string TransferExpiredCustomer = "transfer_expired_customer";

    // Flow 1 & 2: Payment, Reservation & Check-in
    public const string PaymentConfirmed = "payment_confirmed";
    public const string FacilityReservationPaid = "facility_reservation_paid";
    public const string PaymentPartialReceived = "payment_partial_received";
    public const string PaymentLateReconciliation = "payment_late_reconciliation";
    public const string CheckInCompleted = "check_in_completed";

    // Flow 5 & 6: Operations, Move-out, Overdue, Renewal, Refund
    public const string MoveOutRequestedFacility = "move_out_requested_facility";
    public const string MoveOutInspectionAssignedStaff = "move_out_inspection_assigned_staff";
    public const string MoveOutInspectionCompleted = "move_out_inspection_completed";
    public const string PenaltyInvoiceCreated = "penalty_invoice_created";
    public const string RentalRenewalCompleted = "rental_renewal_completed";
    public const string AccessLockedOverdue = "access_locked_overdue";
    public const string UnitReassignedCustomer = "unit_reassigned_customer";
    public const string RefundDecidedCustomer = "refund_decided_customer";
    public const string RefundPayoutCompleted = "REFUND_PAYOUT_COMPLETED";

    // Flow 7: Support Tickets & Charge Proposals
    public const string SupportTicketCreatedFacility = "support_ticket_created_facility";
    public const string UrgentCheckInAssistanceFacility = "urgent_check_in_assistance_facility";
    public const string SupportTicketAssignedStaff = "support_ticket_assigned_staff";
    public const string SupportTicketResolvedCustomer = "support_ticket_resolved_customer";
    public const string TicketChargeInvoiceCreated = "ticket_charge_invoice";
}

public static class NotificationPayloadFields
{
    public const string Type = "type";
    public const string Body = "body";
    public const string Message = "message";
    public const string Data = "data";
}
