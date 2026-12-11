using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Contracts.Customer.Rentals;

public record CreateStoredItemDto(
    string ItemName,
    string Category,
    string? Description,
    int Quantity = 1,
    decimal? EstimatedValue = null,
    string? RiskClassification = null,
    string? PhotoUrl = null,
    string? LocationNote = null
);

public record DeclareStoredItemsRequest(
    List<CreateStoredItemDto> Items
);

public record UpdateStoredItemRequest(
    string ItemName,
    string Category,
    string? Description,
    int Quantity,
    decimal? EstimatedValue,
    string? RiskClassification,
    string? PhotoUrl,
    string? LocationNote = null
);

public record VerifyStoredItemRequest(
    long? InspectionId = null,
    string? VerificationNote = null
);

public record StoredItemDto(
    long Id,
    long AgreementId,
    string ItemName,
    string Category,
    string? Description,
    int Quantity,
    decimal? EstimatedValue,
    string RiskClassification,
    string? PhotoUrl,
    DateTimeOffset DeclaredAt,
    DateTimeOffset UpdatedAt,
    string? LocationNote = null,
    string DeclarationSource = StoredItemDeclarationSourceConstants.CustomerDeclared,
    string VerificationStatus = StoredItemVerificationStatusConstants.Unverified,
    long? VerifiedBy = null,
    string? VerifiedByName = null,
    DateTimeOffset? VerifiedAt = null,
    string? VerificationNote = null,
    long? VerifiedInspectionId = null
);

public record RentalStoredItemsResponseDto(
    long AgreementId,
    int TotalItemsCount,
    decimal TotalEstimatedValue,
    IReadOnlyList<StoredItemDto> Items
);

public record StoredItemHistoryEntryDto(
    long AuditLogId,
    long StoredItemId,
    long AgreementId,
    string Action,
    long? ActorUserId,
    string? ActorRole,
    string? ActorName,
    string? OldValuesJson,
    string? NewValuesJson,
    DateTimeOffset OccurredAt
);

public record TicketStoredItemsSnapshotDto(
    long AuditLogId,
    long TicketId,
    long AgreementId,
    DateTimeOffset CapturedAt,
    int TotalItemsCount,
    decimal TotalEstimatedValue,
    IReadOnlyList<StoredItemDto> Items
);
