using System.Security.Cryptography;

namespace ThreeKnightStorage.Domain.Constants;

public static class CompensationClaimStatusConstants
{
    // Implemented intake, evidence gathering, and manual assessment states (role-neutral).
    public const string Submitted = "submitted";
    public const string EvidenceGathering = "evidence_gathering";
    public const string UnderAssessment = "under_assessment";
    public const string AwaitingFinalApproval = "awaiting_final_approval";
    public const string Withdrawn = "withdrawn";

    // Independent final financial approval & payout states (Option A: BusinessOperationsManager).
    public const string Escalated = "escalated";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string PartiallySettled = "partially_settled";
    public const string Settled = "settled";

    public static readonly string[] All =
    [
        Submitted,
        EvidenceGathering,
        UnderAssessment,
        AwaitingFinalApproval,
        Escalated,
        Approved,
        Rejected,
        PartiallySettled,
        Settled,
        Withdrawn
    ];

    public static readonly string[] OpenForEvidence =
    [
        Submitted,
        EvidenceGathering,
        UnderAssessment,
        AwaitingFinalApproval,
        Escalated
    ];

    public static readonly string[] OpenForIncidentReport =
    [
        Submitted,
        EvidenceGathering,
        UnderAssessment
    ];

    public static readonly string[] OpenForAssessment =
    [
        Submitted,
        EvidenceGathering,
        UnderAssessment,
        AwaitingFinalApproval
    ];

    public static readonly string[] Withdrawable =
    [
        Submitted,
        EvidenceGathering,
        UnderAssessment,
        AwaitingFinalApproval
    ];

    public static readonly string[] OpenForFinalDecision =
    [
        AwaitingFinalApproval,
        Escalated
    ];

    public static readonly string[] OpenForPayout =
    [
        Approved,
        PartiallySettled
    ];
}

public static class CompensationFinalDecisionConstants
{
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string ReturnForReassessment = "return_for_reassessment";

    public static readonly string[] All =
    [
        Approved,
        Rejected,
        ReturnForReassessment
    ];
}

public static class CompensationLiabilityFindingConstants
{
    public const string UnderInvestigation = "under_investigation";
    public const string FacilityFault = "facility_fault";
    public const string SharedFault = "shared_fault";
    public const string CustomerFault = "customer_fault";
    public const string ThirdPartyOrExternal = "third_party_or_external";
    public const string Inconclusive = "inconclusive";

    public static readonly string[] All =
    [
        UnderInvestigation,
        FacilityFault,
        SharedFault,
        CustomerFault,
        ThirdPartyOrExternal,
        Inconclusive
    ];
}

public static class CompensationOffsetConsentStatusConstants
{
    public const string None = "none";
    public const string PendingCustomerConsent = "pending_customer_consent";
    public const string Consented = "consented";
    public const string Declined = "declined";

    public static readonly string[] All =
    [
        None,
        PendingCustomerConsent,
        Consented,
        Declined
    ];
}

public static class CompensationEvidenceDocumentTypeConstants
{
    public const string IncidentReport = "incident_report";
    public const string Photo = "photo";
    public const string Video = "video";
    public const string Receipt = "receipt";
    public const string PurchaseInvoice = "purchase_invoice";
    public const string InspectionRecord = "inspection_record";
    public const string OffsetConsentProof = "offset_consent_proof";
    public const string PayoutProof = "payout_proof";
    public const string Other = "other";

    public static readonly string[] All =
    [
        IncidentReport,
        Photo,
        Video,
        Receipt,
        PurchaseInvoice,
        InspectionRecord,
        OffsetConsentProof,
        PayoutProof,
        Other
    ];
}

public static class CompensationClaimItemSourceConstants
{
    public const string StoredItem = "stored_item";
    public const string ClaimOnly = "claim_only";

    public static readonly string[] All =
    [
        StoredItem,
        ClaimOnly
    ];
}

public static class CompensationClaimRulesConstants
{
    public const string DefaultCurrency = "VND";
    public const int CurrencyLength = 3;
    public const int MaxTitleLength = 200;
    public const int MaxDescriptionLength = 2000;
    public const int MaxSummaryLength = 500;
    public const int MaxNoteLength = 1000;
    public const int MaxItemNameLength = 255;
    public const int MaxCategoryLength = 100;
    public const int MaxFileNameLength = 255;
    public const int MaxMimeTypeLength = 120;
    public const int MaxUrlLength = 500;
    public const int MaxSha256Length = 128;
    public const int MaxPayoutReferenceLength = 120;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string GenerateClaimNo(DateTimeOffset? utcNow = null)
    {
        var stamp = (utcNow ?? DateTimeOffset.UtcNow).ToString("yyyyMMdd");
        Span<byte> randomBytes = stackalloc byte[6];
        RandomNumberGenerator.Fill(randomBytes);
        Span<char> suffix = stackalloc char[6];
        for (var i = 0; i < suffix.Length; i++)
        {
            suffix[i] = CodeAlphabet[randomBytes[i] % CodeAlphabet.Length];
        }

        return $"CLM-{stamp}-{new string(suffix)}";
    }

    public static string BuildAuditScopeKey(long claimId, long agreementId) =>
        $"claim:{claimId}:agreement:{agreementId}";
}
