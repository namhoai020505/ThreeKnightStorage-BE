using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Contracts.Customer.Rentals;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;

namespace ThreeKnightStorage.Infrastructure.Services;

public class CustomerStoredItemService : ICustomerStoredItemService
{
    private static readonly JsonSerializerOptions AuditJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly ThreeKnightStorageDbContext _dbContext;

    public CustomerStoredItemService(ThreeKnightStorageDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<RentalStoredItemsResponseDto> DeclareStoredItemsAsync(
        long customerId,
        long agreementId,
        DeclareStoredItemsRequest request,
        CancellationToken cancellationToken = default) =>
        throw AppException.FromError(StoredItemErrors.FeatureDecommissioned);

    public async Task<RentalStoredItemsResponseDto> GetDeclaredStoredItemsAsync(
        long customerId,
        long agreementId,
        string? search = null,
        string? category = null,
        CancellationToken cancellationToken = default)
    {
        var agreementExists = await _dbContext.RentalAgreements
            .AnyAsync(a => a.Id == agreementId && a.CustomerId == customerId, cancellationToken);

        if (!agreementExists)
            throw AppException.FromError(StoredItemErrors.AgreementNotFound);

        var query = _dbContext.StoredItems
            .AsNoTracking()
            .Include(i => i.VerifiedByNavigation!)
                .ThenInclude(u => u.EmployeeProfile)
            .Where(i => i.AgreementId == agreementId);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var searchKeyword = search.Trim().ToLower();
            query = query.Where(i =>
                i.ItemName.ToLower().Contains(searchKeyword) ||
                (i.Description != null && i.Description.ToLower().Contains(searchKeyword)) ||
                (i.LocationNote != null && i.LocationNote.ToLower().Contains(searchKeyword)));
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            var normalizedFilter = NormalizeCategory(category);
            query = query.Where(i => i.Category != null && i.Category.ToLower() == normalizedFilter);
        }

        var items = await query
            .OrderByDescending(i => i.DeclaredAt)
            .ToListAsync(cancellationToken);

        var itemDtos = items.Select(MapToDto).ToList();

        var totalCount = itemDtos.Sum(i => i.Quantity);
        var totalValue = itemDtos.Sum(i => (i.EstimatedValue ?? 0m) * i.Quantity);

        return new RentalStoredItemsResponseDto(
            AgreementId: agreementId,
            TotalItemsCount: totalCount,
            TotalEstimatedValue: totalValue,
            Items: itemDtos
        );
    }

    public Task<StoredItemDto> UpdateStoredItemAsync(
        long customerId,
        long agreementId,
        long itemId,
        UpdateStoredItemRequest request,
        CancellationToken cancellationToken = default) =>
        throw AppException.FromError(StoredItemErrors.FeatureDecommissioned);

    public Task DeleteStoredItemAsync(
        long customerId,
        long agreementId,
        long itemId,
        CancellationToken cancellationToken = default) =>
        throw AppException.FromError(StoredItemErrors.FeatureDecommissioned);

    public async Task<IReadOnlyList<StoredItemHistoryEntryDto>> GetStoredItemHistoryAsync(
        long customerId,
        long agreementId,
        long? itemId = null,
        CancellationToken cancellationToken = default)
    {
        var agreementExists = await _dbContext.RentalAgreements
            .AnyAsync(a => a.Id == agreementId && a.CustomerId == customerId, cancellationToken);

        if (!agreementExists)
            throw AppException.FromError(StoredItemErrors.AgreementNotFound);

        return await QueryAgreementStoredItemHistoryAsync(_dbContext, agreementId, itemId, cancellationToken);
    }

    internal static async Task<IReadOnlyList<StoredItemHistoryEntryDto>> QueryAgreementStoredItemHistoryAsync(
        ThreeKnightStorageDbContext dbContext,
        long agreementId,
        long? itemId,
        CancellationToken cancellationToken)
    {
        var scopeKey = StoredItemAuditConstants.BuildAgreementScopeKey(agreementId);

        var query = dbContext.AuditLogs
            .AsNoTracking()
            .Include(l => l.ActorUser!)
                .ThenInclude(u => u.CustomerProfile)
            .Include(l => l.ActorUser!)
                .ThenInclude(u => u.EmployeeProfile)
            .Where(l => l.EntityType == AuditEntityTypeConstants.StoredItem
                     && l.RequestId == scopeKey);

        if (itemId.HasValue)
        {
            var targetId = itemId.Value.ToString();
            query = query.Where(l => l.EntityId == targetId);
        }

        var logs = await query
            .OrderByDescending(l => l.OccurredAt)
            .ThenByDescending(l => l.Id)
            .ToListAsync(cancellationToken);

        return logs.Select(l => new StoredItemHistoryEntryDto(
            AuditLogId: l.Id,
            StoredItemId: long.TryParse(l.EntityId, out var parsedId) ? parsedId : 0L,
            AgreementId: agreementId,
            Action: l.Action,
            ActorUserId: l.ActorUserId,
            ActorRole: l.ActorRole,
            ActorName: l.ActorUser?.EmployeeProfile?.FullName
                       ?? l.ActorUser?.CustomerProfile?.FullName
                       ?? l.ActorUser?.Email,
            OldValuesJson: l.OldValues,
            NewValuesJson: l.NewValues,
            OccurredAt: l.OccurredAt
        )).ToList();
    }

    internal static StoredItemDto MapToDto(StoredItem item) => MapToDto(item, verifiedByNameOverride: null);

    internal static StoredItemDto MapToDto(StoredItem item, string? verifiedByNameOverride) => new(
        Id: item.Id,
        AgreementId: item.AgreementId,
        ItemName: item.ItemName,
        Category: item.Category ?? StoredItemCategoryConstants.Other,
        Description: item.Description,
        Quantity: item.Quantity,
        EstimatedValue: item.EstimatedValue,
        RiskClassification: item.RiskClassification,
        PhotoUrl: item.PhotoUrl,
        DeclaredAt: item.DeclaredAt,
        UpdatedAt: item.UpdatedAt,
        LocationNote: item.LocationNote,
        DeclarationSource: string.IsNullOrWhiteSpace(item.DeclarationSource)
            ? StoredItemDeclarationSourceConstants.CustomerDeclared
            : item.DeclarationSource,
        VerificationStatus: string.IsNullOrWhiteSpace(item.VerificationStatus)
            ? StoredItemVerificationStatusConstants.Unverified
            : item.VerificationStatus,
        VerifiedBy: item.VerifiedBy,
        VerifiedByName: verifiedByNameOverride
                        ?? item.VerifiedByNavigation?.EmployeeProfile?.FullName
                        ?? item.VerifiedByNavigation?.Email,
        VerifiedAt: item.VerifiedAt,
        VerificationNote: item.VerificationNote,
        VerifiedInspectionId: item.VerifiedInspectionId
    );

    internal static string SerializeItemAuditState(StoredItem item) =>
        JsonSerializer.Serialize(new
        {
            id = item.Id,
            agreementId = item.AgreementId,
            itemName = item.ItemName,
            category = item.Category ?? StoredItemCategoryConstants.Other,
            description = item.Description,
            quantity = item.Quantity,
            estimatedValue = item.EstimatedValue,
            riskClassification = item.RiskClassification,
            photoUrl = item.PhotoUrl,
            locationNote = item.LocationNote,
            declarationSource = item.DeclarationSource,
            verificationStatus = item.VerificationStatus,
            verifiedBy = item.VerifiedBy,
            verifiedAt = item.VerifiedAt,
            verificationNote = item.VerificationNote,
            verifiedInspectionId = item.VerifiedInspectionId,
            declaredAt = item.DeclaredAt,
            updatedAt = item.UpdatedAt
        }, AuditJsonOptions);

    private static string NormalizeCategory(string? rawCategory)
    {
        if (string.IsNullOrWhiteSpace(rawCategory))
            return StoredItemCategoryConstants.Other;

        var cat = rawCategory.Trim().ToLowerInvariant();
        return cat switch
        {
            "business" => StoredItemCategoryConstants.Commercial,
            "seasonal" => StoredItemCategoryConstants.Personal,
            _ => cat
        };
    }
}
