using System;

namespace ThreeKnightStorage.Domain.Entities;

public partial class CompensationClaimEvidence
{
    public long Id { get; set; }

    public long ClaimId { get; set; }

    public long UploadedBy { get; set; }

    public string UploadedByRole { get; set; } = null!;

    public string DocumentType { get; set; } = null!;

    public string Title { get; set; } = null!;

    public string? Description { get; set; }

    public string FileName { get; set; } = null!;

    public string MimeType { get; set; } = null!;

    public long? FileSizeBytes { get; set; }

    public string ObjectUrl { get; set; } = null!;

    public string? Sha256 { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public virtual CompensationClaim Claim { get; set; } = null!;

    public virtual User UploadedByNavigation { get; set; } = null!;
}
