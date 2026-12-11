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

    public async Task<RentalStoredItemsResponseDto> DeclareStoredItemsAsync(
        long customerId,
        long agreementId,
        DeclareStoredItemsRequest request,
        CancellationToken cancellationToken = default)
    {
        var agreement = await _dbContext.RentalAgreements
            .FirstOrDefaultAsync(a => a.Id == agreementId && a.CustomerId == customerId, cancellationToken);

        if (agreement == null)
            throw AppException.FromError(StoredItemErrors.AgreementNotFound);

        EnsureAgreementAllowsDeclaration(agreement.Status);

        if (request.Items == null || !request.Items.Any())
            throw AppException.FromError(StoredItemErrors.EmptyItemsList);

        var itemsToAdd = new List<StoredItem>();
        var now = DateTimeOffset.UtcNow;

        foreach (var itemDto in request.Items)
        {
            var (category, riskClassification) = ValidateAndNormalizeItemFields(
                itemDto.ItemName,
                itemDto.Category,
                itemDto.Description,
                itemDto.LocationNote,
                itemDto.Quantity,
                itemDto.EstimatedValue,
                itemDto.RiskClassification);

            itemsToAdd.Add(new StoredItem
            {
                AgreementId = agreementId,
                ItemName = itemDto.ItemName.Trim(),
                Category = category,
                Description = itemDto.Description?.Trim(),
                LocationNote = itemDto.LocationNote?.Trim(),
                Quantity = itemDto.Quantity,
                EstimatedValue = itemDto.EstimatedValue,
                RiskClassification = riskClassification,
                PhotoUrl = itemDto.PhotoUrl?.Trim(),
                DeclarationSource = StoredItemDeclarationSourceConstants.CustomerDeclared,
                VerificationStatus = StoredItemVerificationStatusConstants.Unverified,
                VerifiedBy = null,
                VerifiedAt = null,
                VerificationNote = null,
                VerifiedInspectionId = null,
                DeclaredAt = now,
                UpdatedAt = now
            });
        }

        _dbContext.StoredItems.AddRange(itemsToAdd);
        await _dbContext.SaveChangesAsync(cancellationToken);

        // Append immutable audit trail entries for each declared item (reusing core.audit_logs).
        var agreementScopeKey = StoredItemAuditConstants.BuildAgreementScopeKey(agreementId);
        foreach (var added in itemsToAdd)
        {
            _dbContext.AuditLogs.Add(new AuditLog
            {
                ActorUserId = customerId,
                ActorRole = RoleConstants.Customer,
                EntitySchema = AdminConstants.DefaultAuditSchema,
                EntityType = AuditEntityTypeConstants.StoredItem,
                EntityId = added.Id.ToString(),
                Action = AuditActionConstants.Create,
                OldValues = null,
                NewValues = SerializeItemAuditState(added),
                RequestId = agreementScopeKey,
                OccurredAt = now
            });
        }
        await _dbContext.SaveChangesAsync(cancellationToken);

        return await GetDeclaredStoredItemsAsync(customerId, agreementId, cancellationToken: cancellationToken);
    }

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

    public async Task<StoredItemDto> UpdateStoredItemAsync(
        long customerId,
        long agreementId,
        long itemId,
        UpdateStoredItemRequest request,
        CancellationToken cancellationToken = default)
    {
        var agreement = await _dbContext.RentalAgreements
            .FirstOrDefaultAsync(a => a.Id == agreementId && a.CustomerId == customerId, cancellationToken);

        if (agreement == null)
            throw AppException.FromError(StoredItemErrors.AgreementNotFound);

        EnsureAgreementAllowsDeclaration(agreement.Status);

        var item = await _dbContext.StoredItems
            .FirstOrDefaultAsync(i => i.Id == itemId && i.AgreementId == agreementId, cancellationToken);

        if (item == null)
            throw AppException.FromError(StoredItemErrors.ItemNotFound);

        var (category, riskClassification) = ValidateAndNormalizeItemFields(
            request.ItemName,
            request.Category,
            request.Description,
            request.LocationNote,
            request.Quantity,
            request.EstimatedValue,
            request.RiskClassification);

        var oldValuesJson = SerializeItemAuditState(item);
        var now = DateTimeOffset.UtcNow;

        item.ItemName = request.ItemName.Trim();
        item.Category = category;
        item.Description = request.Description?.Trim();
        item.LocationNote = request.LocationNote?.Trim();
        item.Quantity = request.Quantity;
        item.EstimatedValue = request.EstimatedValue;
        item.RiskClassification = riskClassification;
        item.PhotoUrl = request.PhotoUrl?.Trim();

        // Any customer edit is explicitly customer-declared and unverified until a staff physical inspection verifies it.
        item.DeclarationSource = StoredItemDeclarationSourceConstants.CustomerDeclared;
        item.VerificationStatus = StoredItemVerificationStatusConstants.Unverified;
        item.VerifiedBy = null;
        item.VerifiedAt = null;
        item.VerificationNote = null;
        item.VerifiedInspectionId = null;
        item.UpdatedAt = now;

        _dbContext.AuditLogs.Add(new AuditLog
        {
            ActorUserId = customerId,
            ActorRole = RoleConstants.Customer,
            EntitySchema = AdminConstants.DefaultAuditSchema,
            EntityType = AuditEntityTypeConstants.StoredItem,
            EntityId = item.Id.ToString(),
            Action = AuditActionConstants.Update,
            OldValues = oldValuesJson,
            NewValues = SerializeItemAuditState(item),
            RequestId = StoredItemAuditConstants.BuildAgreementScopeKey(agreementId),
            OccurredAt = now
        });

        await _dbContext.SaveChangesAsync(cancellationToken);

        return MapToDto(item);
    }

    public async Task DeleteStoredItemAsync(
        long customerId,
        long agreementId,
        long itemId,
        CancellationToken cancellationToken = default)
    {
        var agreement = await _dbContext.RentalAgreements
            .FirstOrDefaultAsync(a => a.Id == agreementId && a.CustomerId == customerId, cancellationToken);

        if (agreement == null)
            throw AppException.FromError(StoredItemErrors.AgreementNotFound);

        EnsureAgreementAllowsDeclaration(agreement.Status);

        var item = await _dbContext.StoredItems
            .FirstOrDefaultAsync(i => i.Id == itemId && i.AgreementId == agreementId, cancellationToken);

        if (item == null)
            throw AppException.FromError(StoredItemErrors.ItemNotFound);

        var oldValuesJson = SerializeItemAuditState(item);
        var now = DateTimeOffset.UtcNow;

        _dbContext.AuditLogs.Add(new AuditLog
        {
            ActorUserId = customerId,
            ActorRole = RoleConstants.Customer,
            EntitySchema = AdminConstants.DefaultAuditSchema,
            EntityType = AuditEntityTypeConstants.StoredItem,
            EntityId = item.Id.ToString(),
            Action = AuditActionConstants.Delete,
            OldValues = oldValuesJson,
            NewValues = null,
            RequestId = StoredItemAuditConstants.BuildAgreementScopeKey(agreementId),
            OccurredAt = now
        });

        _dbContext.StoredItems.Remove(item);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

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

    private static void EnsureAgreementAllowsDeclaration(string status)
    {
        if (!string.Equals(status, RentalAgreementStatusConstants.Active, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(status, RentalAgreementStatusConstants.ExpiringSoon, StringComparison.OrdinalIgnoreCase))
        {
            throw AppException.FromError(StoredItemErrors.AgreementNotActive);
        }
    }

    private static (string Category, string RiskClassification) ValidateAndNormalizeItemFields(
        string itemName,
        string? rawCategory,
        string? description,
        string? locationNote,
        int quantity,
        decimal? estimatedValue,
        string? rawRiskClassification)
    {
        if (string.IsNullOrWhiteSpace(itemName))
            throw AppException.FromError(StoredItemErrors.EmptyItemName);

        if (quantity <= 0)
            throw AppException.FromError(StoredItemErrors.InvalidQuantity);

        if (estimatedValue.HasValue && estimatedValue < 0)
            throw AppException.FromError(StoredItemErrors.InvalidEstimatedValue);

        CheckProhibitedContent(itemName, $"{description} {locationNote}");

        var category = NormalizeCategory(rawCategory);
        if (!StoredItemCategoryConstants.All.Contains(category))
            throw AppException.FromError(StoredItemErrors.InvalidCategory);

        var riskClassification = string.IsNullOrWhiteSpace(rawRiskClassification)
            ? ItemRiskClassificationConstants.Standard
            : rawRiskClassification.ToLowerInvariant();

        if (!ItemRiskClassificationConstants.All.Contains(riskClassification))
            throw AppException.FromError(StoredItemErrors.InvalidRiskClassification);

        return (category, riskClassification);
    }

    private static void CheckProhibitedContent(string name, string? description)
    {
        var combinedText = $"{name} {description}".ToLowerInvariant();
        foreach (var keyword in StoredItemRulesConstants.ProhibitedKeywords)
        {
            if (combinedText.Contains(keyword))
            {
                throw AppException.FromError(StoredItemErrors.ProhibitedItem);
            }
        }
    }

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
