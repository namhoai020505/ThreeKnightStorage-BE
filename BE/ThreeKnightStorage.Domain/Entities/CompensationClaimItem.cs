using System;

namespace ThreeKnightStorage.Domain.Entities;

public partial class CompensationClaimItem
{
    public long Id { get; set; }

    public long ClaimId { get; set; }

    public long? StoredItemId { get; set; }

    public string ItemSource { get; set; } = null!;

    public string ItemNameSnapshot { get; set; } = null!;

    public string? CategorySnapshot { get; set; }

    public int QuantityClaimed { get; set; }

    public string VerificationStatusSnapshot { get; set; } = null!;

    public string DeclarationSourceSnapshot { get; set; } = null!;

    public decimal? DeclaredEstimatedValueSnapshot { get; set; }

    public string? DamageDescription { get; set; }

    // Optional manual item-level figure provided by customer; NEVER auto-summed to override claim amounts.
    public decimal? RequestedItemAmount { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public virtual CompensationClaim Claim { get; set; } = null!;

    public virtual StoredItem? StoredItem { get; set; }
}
