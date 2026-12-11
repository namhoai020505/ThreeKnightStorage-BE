using System;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Domain.Entities;

public partial class StoredItem
{
    public long Id { get; set; }

    public long AgreementId { get; set; }

    public string ItemName { get; set; } = null!;

    public string? Category { get; set; }

    public string? Description { get; set; }

    public int Quantity { get; set; } = 1;

    public decimal? EstimatedValue { get; set; }

    public string RiskClassification { get; set; } = ItemRiskClassificationConstants.Standard;

    public string? PhotoUrl { get; set; }

    public string? LocationNote { get; set; }

    public string DeclarationSource { get; set; } = StoredItemDeclarationSourceConstants.CustomerDeclared;

    public string VerificationStatus { get; set; } = StoredItemVerificationStatusConstants.Unverified;

    public long? VerifiedBy { get; set; }

    public DateTimeOffset? VerifiedAt { get; set; }

    public string? VerificationNote { get; set; }

    public long? VerifiedInspectionId { get; set; }

    public DateTimeOffset DeclaredAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public virtual RentalAgreement RentalAgreement { get; set; } = null!;

    public virtual User? VerifiedByNavigation { get; set; }

    public virtual Inspection? VerifiedInspection { get; set; }
}
