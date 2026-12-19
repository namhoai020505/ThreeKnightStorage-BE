using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Customer.Rentals;
using ThreeKnightStorage.Contracts.Manager;
using ThreeKnightStorage.Contracts.Staff;
using ThreeKnightStorage.Domain.Common;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Domain.Policies;
using ThreeKnightStorage.Infrastructure.Common;
using ThreeKnightStorage.Infrastructure.Persistence;

namespace ThreeKnightStorage.Infrastructure.Services;

public partial class FacilityManagerService : IFacilityManagerService
{
    // ==========================================

    // 1. Quản Lý Hạ Tầng Ô Kho & Sơ Đồ

    // ==========================================



    public async Task<PagedResult<ManagerStorageUnitDto>> GetUnitsAsync(

        long facilityId,

        string? status,

        long? unitTypeId,

        string? search,

        int pageNumber,

        int pageSize,

        long currentUserId,

        bool isSystemAdmin,

        CancellationToken cancellationToken = default)

    {

        await EnsureFacilityAccessAsync(facilityId, currentUserId, isSystemAdmin, cancellationToken);



        pageNumber = pageNumber < 1 ? AdminConstants.DefaultPageNumber : pageNumber;

        pageSize = pageSize < 1 ? AdminConstants.DefaultPageSize 

            : Math.Min(pageSize, AdminConstants.MaxPageSize);



        var query = _dbContext.StorageUnits

            .AsNoTracking()

            .Include(u => u.UnitType)

            .Include(u => u.Area)

            .Where(u => u.FacilityId == facilityId)

            .AsQueryable();



        if (!string.IsNullOrWhiteSpace(status))

        {

            var s = status.Trim().ToLowerInvariant();

            query = query.Where(u => u.PhysicalStatus.ToLower() == s);

        }



        if (unitTypeId.HasValue)

        {

            query = query.Where(u => u.UnitTypeId == unitTypeId.Value);

        }



        int totalCount;
        List<StorageUnit> rawUnits;

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(u => u.UnitCode.ToLower().Contains(term) ||
                                     (u.FloorLabel != null && u.FloorLabel.ToLower().Contains(term)) ||
                                     (u.ZoneLabel != null && u.ZoneLabel.ToLower().Contains(term)) ||
                                     (u.Notes != null && u.Notes.ToLower().Contains(term)));

            var candidates = await query
                .OrderBy(u => u.UnitCode)
                .ToListAsync(cancellationToken);

            var filteredUnits = candidates.Where(u =>
                u.UnitCode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (u.FloorLabel != null && u.FloorLabel.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (u.ZoneLabel != null && u.ZoneLabel.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (ExtractNotesAndImageUrl(u.Notes).CleanNotes is { Length: > 0 } cn &&
                 cn.Contains(term, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            totalCount = filteredUnits.Count;
            rawUnits = filteredUnits
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .ToList();
        }
        else
        {
            totalCount = await query.CountAsync(cancellationToken);
            rawUnits = await query
                .OrderBy(u => u.UnitCode)
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);
        }

        var items = rawUnits.Select(u =>
        {
            var (cleanNotes, imageUrl) = ExtractNotesAndImageUrl(u.Notes);
            var len = u.CustomLengthM ?? u.UnitType.LengthM;
            var wid = u.CustomWidthM ?? u.UnitType.WidthM;
            var hei = u.CustomHeightM ?? u.UnitType.HeightM;
            var area = u.CustomAreaM2 ?? (u.CustomLengthM.HasValue && u.CustomWidthM.HasValue ? u.CustomLengthM.Value * u.CustomWidthM.Value : u.UnitType.AreaM2);
            var category = !string.IsNullOrWhiteSpace(u.StorageCategory) ? u.StorageCategory : u.UnitType.Name;
            var finalImg = !string.IsNullOrWhiteSpace(u.ImageUrl) ? u.ImageUrl : imageUrl;

            return new ManagerStorageUnitDto
            {
                Id = u.Id,
                FacilityId = u.FacilityId,
                UnitCode = u.UnitCode,
                UnitTypeId = u.UnitTypeId,
                UnitTypeCode = u.UnitType.Code,
                UnitTypeName = category,
                WidthM = wid,
                LengthM = len,
                HeightM = hei,
                AreaM2 = area,
                VolumeM3 = u.UnitType.VolumeM3 ?? (area * hei),
                CustomWidthM = u.CustomWidthM,
                CustomLengthM = u.CustomLengthM,
                CustomHeightM = u.CustomHeightM,
                CustomAreaM2 = u.CustomAreaM2,
                StorageCategory = category,
                CategoryName = category,
                CustomMonthlyRate = u.CustomMonthlyRate,
                BasePricePerSqm = u.BasePricePerSqm,
                CategorySurcharge = u.CategorySurcharge,
                AreaId = u.AreaId,
                AreaName = u.Area != null ? u.Area.Name : null,
                FloorLabel = u.FloorLabel,
                ZoneLabel = u.ZoneLabel,
                PhysicalStatus = u.PhysicalStatus,
                IsListed = u.IsListed,
                Notes = cleanNotes,
                ImageUrl = finalImg,
                CreatedAt = u.CreatedAt,
                UpdatedAt = u.UpdatedAt
            };
        }).ToList();



        return new PagedResult<ManagerStorageUnitDto>(items, totalCount, pageNumber, pageSize);

    }



    public async Task<ManagerStorageUnitDto> CreateUnitAsync(
        long facilityId,
        ManagerCreateStorageUnitRequest request,
        long currentUserId,
        bool isSystemAdmin,
        CancellationToken cancellationToken = default)
    {
        await EnsureFacilityAccessAsync(facilityId, currentUserId, isSystemAdmin, cancellationToken);

        var unitCode = ValidateAndNormalizeUnitCode(request.UnitCode);
        var codeExists = await _dbContext.StorageUnits
            .AnyAsync(u => u.FacilityId == facilityId && u.UnitCode.ToUpper() == unitCode, cancellationToken);
        if (codeExists)
            throw AppException.FromError(ManagerErrors.UnitCodeAlreadyExists);

        var status = string.IsNullOrWhiteSpace(request.PhysicalStatus)
            ? StorageUnitStatusConstants.Available
            : StorageUnitPolicy.NormalizeStatus(request.PhysicalStatus);

        if (!StorageUnitPolicy.IsKnownStatus(status))
            throw AppException.FromError(ManagerErrors.UnitInvalidStatus);
        if (StorageUnitPolicy.IsSystemManagedStatus(status))
            throw AppException.FromError(ManagerErrors.UnitSystemManagedStatusForbidden);
        if (!StorageUnitPolicy.IsAllowedOnCreate(status))
            throw AppException.FromError(ManagerErrors.UnitCreateStatusNotAllowed);

        var unitType = request.UnitTypeId > 0
            ? await _dbContext.UnitTypes.FirstOrDefaultAsync(ut => ut.Id == request.UnitTypeId, cancellationToken)
            : await _dbContext.UnitTypes.OrderBy(ut => ut.Id).FirstOrDefaultAsync(cancellationToken);

        unitType ??= await _dbContext.UnitTypes.OrderBy(ut => ut.Id).FirstOrDefaultAsync(cancellationToken)
            ?? throw AppException.FromError(ManagerErrors.UnitTypeNotFound);

        FacilityArea? area = null;
        if (request.AreaId.HasValue)
        {
            area = await _dbContext.FacilityAreas
                .FirstOrDefaultAsync(a => a.Id == request.AreaId.Value && a.FacilityId == facilityId, cancellationToken)
                ?? throw AppException.FromError(ManagerErrors.AreaNotFound);
        }

        var floorLabel = ValidateOptionalLabel(request.FloorLabel, "Tầng (FloorLabel)");
        var zoneLabel = ValidateOptionalLabel(request.ZoneLabel, "Khu vực (ZoneLabel)");
        var (cleanNotes, finalImg) = ValidateNotesAndImage(request.Notes, request.ImageUrl);

        var len = request.CustomLengthM ?? request.LengthM ?? unitType.LengthM;
        var wid = request.CustomWidthM ?? request.WidthM ?? unitType.WidthM;
        var hei = request.CustomHeightM ?? request.HeightM ?? unitType.HeightM;
        var areaM2 = ValidateDimensionsAndComputeArea(len, wid, hei, request.CustomAreaM2);

        var explicitCat = !string.IsNullOrWhiteSpace(request.StorageCategory)
            ? request.StorageCategory.Trim()
            : (!string.IsNullOrWhiteSpace(request.CategoryName) ? request.CategoryName.Trim() : null);

        if (explicitCat is not null && !StorageUnitPolicy.IsValidStorageCategory(explicitCat, _unitPolicySettings.MaxCategoryLength))
            throw AppException.FromError(ManagerErrors.UnitInvalidCategory);

        var catName = explicitCat ?? unitType.Name;
        var canonicalCat = StorageCategoryClassifier.ClassifyCanonicalGroup(catName);
        if (!StorageCategoryClassifier.IsUnitTypeMatchingCategory(unitType.Code, unitType.Name, canonicalCat))
        {
            var allTypes = await _dbContext.UnitTypes.Where(t => t.IsActive).ToListAsync(cancellationToken);
            var bestTypeId = StorageCategoryClassifier.FindBestMatchingUnitTypeId(allTypes, catName, areaM2);
            unitType = allTypes.FirstOrDefault(t => t.Id == bestTypeId) ?? unitType;
        }

        var (basePricePerSqm, categorySurcharge) = await ResolveUnitPricingComponentsAsync(catName, cancellationToken);
        var monthlyRate = ResolveAndValidateMonthlyRate(request.CustomMonthlyRate, areaM2, basePricePerSqm, categorySurcharge);
        var effectiveIsListed = !StorageUnitPolicy.RequiresUnlisted(status) && request.IsListed;
        var now = DateTimeOffset.UtcNow;

        var unit = new StorageUnit
        {
            FacilityId = facilityId,
            UnitCode = unitCode,
            UnitTypeId = unitType.Id,
            AreaId = request.AreaId,
            FloorLabel = floorLabel,
            ZoneLabel = zoneLabel,
            PhysicalStatus = status,
            IsListed = effectiveIsListed,
            Notes = cleanNotes,
            ImageUrl = finalImg,
            CustomLengthM = len,
            CustomWidthM = wid,
            CustomHeightM = hei,
            CustomAreaM2 = areaM2,
            StorageCategory = catName,
            CustomMonthlyRate = monthlyRate,
            BasePricePerSqm = basePricePerSqm,
            CategorySurcharge = categorySurcharge,
            CreatedAt = now,
            UpdatedAt = now
        };

        _dbContext.StorageUnits.Add(unit);
        await _dbContext.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("User {UserId} created unit {UnitCode} at facility {FacilityId} with custom size {Len}x{Wid} ({Area}m2), category {Cat}, monthly rate {Rate}.",
            currentUserId, unitCode, facilityId, len, wid, areaM2, catName, monthlyRate);

        return MapToManagerUnitDto(unit, unitType, area?.Name);
    }

    public async Task<ManagerStorageUnitDto> UpdateUnitAsync(
        long unitId,
        ManagerUpdateStorageUnitRequest request,
        long currentUserId,
        bool isSystemAdmin,
        CancellationToken cancellationToken = default)
    {
        var unit = await _dbContext.StorageUnits
            .Include(u => u.UnitType)
            .Include(u => u.Area)
            .Include(u => u.UnitMapPosition)
            .FirstOrDefaultAsync(u => u.Id == unitId, cancellationToken)
            ?? throw AppException.FromError(ManagerErrors.UnitNotFound);

        await EnsureFacilityAccessAsync(unit.FacilityId, currentUserId, isSystemAdmin, cancellationToken);

        var isOccupancyLocked = StorageUnitPolicy.IsSystemManagedStatus(unit.PhysicalStatus)
            || await HasActiveOccupancyLockAsync(unit.Id, cancellationToken);

        // 1. Validate status transition (INV-01, INV-02, INV-03)
        var previousStatus = unit.PhysicalStatus;
        var targetStatus = previousStatus;
        var statusChanged = false;

        if (!string.IsNullOrWhiteSpace(request.PhysicalStatus))
        {
            targetStatus = StorageUnitPolicy.NormalizeStatus(request.PhysicalStatus);
            if (!StorageUnitPolicy.IsKnownStatus(targetStatus))
                throw AppException.FromError(ManagerErrors.UnitInvalidStatus);

            statusChanged = !string.Equals(previousStatus, targetStatus, StringComparison.OrdinalIgnoreCase);
            if (statusChanged)
            {
                if (isOccupancyLocked)
                    throw AppException.FromError(ManagerErrors.UnitOccupiedCannotModify);
                if (StorageUnitPolicy.IsSystemManagedStatus(targetStatus))
                    throw AppException.FromError(ManagerErrors.UnitSystemManagedStatusForbidden);
                if (!StorageUnitPolicy.IsValidManagerTransition(previousStatus, targetStatus))
                    throw AppException.FromError(ManagerErrors.UnitInvalidStatusTransition(previousStatus, targetStatus));
            }
        }

        // 2. Resolve & validate target structural/commercial values
        var newCode = string.IsNullOrWhiteSpace(request.UnitCode)
            ? unit.UnitCode
            : ValidateAndNormalizeUnitCode(request.UnitCode);
        var codeChanged = !string.Equals(unit.UnitCode, newCode, StringComparison.OrdinalIgnoreCase);

        var targetUnitTypeId = request.UnitTypeId is > 0 ? request.UnitTypeId.Value : unit.UnitTypeId;
        var unitTypeChanged = targetUnitTypeId != unit.UnitTypeId;

        var areaChanged = request.AreaId.HasValue && request.AreaId.Value != unit.AreaId;
        var requestedFloor = request.FloorLabel is not null ? ValidateOptionalLabel(request.FloorLabel, "Tầng (FloorLabel)") : null;
        var requestedZone = request.ZoneLabel is not null ? ValidateOptionalLabel(request.ZoneLabel, "Khu vực (ZoneLabel)") : null;
        var floorChanged = request.FloorLabel is not null && !string.Equals(requestedFloor ?? string.Empty, unit.FloorLabel ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        var zoneChanged = request.ZoneLabel is not null && !string.Equals(requestedZone ?? string.Empty, unit.ZoneLabel ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        var reqLen = request.CustomLengthM ?? request.LengthM;
        var reqWid = request.CustomWidthM ?? request.WidthM;
        var reqHei = request.CustomHeightM ?? request.HeightM;
        var currentLen = unit.CustomLengthM ?? unit.UnitType.LengthM;
        var currentWid = unit.CustomWidthM ?? unit.UnitType.WidthM;
        var currentHei = unit.CustomHeightM ?? unit.UnitType.HeightM;
        var currentArea = unit.CustomAreaM2 ?? Math.Round(currentLen * currentWid, 2);

        var dimensionsChanged =
            (reqLen.HasValue && reqLen.Value != currentLen) ||
            (reqWid.HasValue && reqWid.Value != currentWid) ||
            (reqHei.HasValue && reqHei.Value != currentHei) ||
            (request.CustomAreaM2.HasValue && Math.Abs(request.CustomAreaM2.Value - currentArea) > _unitPolicySettings.AreaConsistencyToleranceM2);

        var explicitCat = !string.IsNullOrWhiteSpace(request.StorageCategory)
            ? request.StorageCategory.Trim()
            : (!string.IsNullOrWhiteSpace(request.CategoryName) ? request.CategoryName.Trim() : null);
        var currentCat = !string.IsNullOrWhiteSpace(unit.StorageCategory) ? unit.StorageCategory : unit.UnitType.Name;
        var categoryChanged = explicitCat is not null && !string.Equals(explicitCat, currentCat, StringComparison.OrdinalIgnoreCase);

        var rateExplicitlyChanged = request.CustomMonthlyRate.HasValue
            && (!unit.CustomMonthlyRate.HasValue || request.CustomMonthlyRate.Value != unit.CustomMonthlyRate.Value);

        // INV-02: Lock structural & commercial specs while occupied or reserved
        if (isOccupancyLocked && (codeChanged || unitTypeChanged || areaChanged || floorChanged || zoneChanged || dimensionsChanged || categoryChanged || rateExplicitlyChanged))
            throw AppException.FromError(ManagerErrors.UnitOccupiedSpecsLocked);

        if (codeChanged)
        {
            var codeExists = await _dbContext.StorageUnits
                .AnyAsync(u => u.FacilityId == unit.FacilityId && u.UnitCode.ToUpper() == newCode && u.Id != unitId, cancellationToken);
            if (codeExists)
                throw AppException.FromError(ManagerErrors.UnitCodeAlreadyExists);
        }

        var unitType = await _dbContext.UnitTypes
            .FirstOrDefaultAsync(ut => ut.Id == targetUnitTypeId, cancellationToken)
            ?? throw AppException.FromError(ManagerErrors.UnitTypeNotFound);

        FacilityArea? targetArea = unit.Area;
        if (request.AreaId.HasValue)
        {
            targetArea = await _dbContext.FacilityAreas
                .FirstOrDefaultAsync(a => a.Id == request.AreaId.Value && a.FacilityId == unit.FacilityId, cancellationToken)
                ?? throw AppException.FromError(ManagerErrors.AreaNotFound);
        }

        // INV-03: Listing coherence with out_of_service / damaged
        if (StorageUnitPolicy.RequiresUnlisted(targetStatus))
        {
            if (request.IsListed == true)
                throw AppException.FromError(ManagerErrors.UnitOutOfServiceCannotBeListed);
            unit.IsListed = false;
        }
        else if (request.IsListed.HasValue)
        {
            unit.IsListed = request.IsListed.Value;
        }

        if (explicitCat is not null && !StorageUnitPolicy.IsValidStorageCategory(explicitCat, _unitPolicySettings.MaxCategoryLength))
            throw AppException.FromError(ManagerErrors.UnitInvalidCategory);

        // Validate dimensions when supplied (or recompute area safely)
        var effectiveLen = reqLen ?? unit.CustomLengthM ?? unitType.LengthM;
        var effectiveWid = reqWid ?? unit.CustomWidthM ?? unitType.WidthM;
        var effectiveHei = reqHei ?? unit.CustomHeightM ?? unitType.HeightM;
        var effectiveArea = (reqLen.HasValue || reqWid.HasValue || reqHei.HasValue || request.CustomAreaM2.HasValue)
            ? ValidateDimensionsAndComputeArea(effectiveLen, effectiveWid, effectiveHei, request.CustomAreaM2)
            : (unit.CustomAreaM2 ?? Math.Round(effectiveLen * effectiveWid, 2));

        // Validate notes & image URL cleanly before mutating entity
        string? targetNotes = null;
        string? targetImg = null;
        var updateNotesOrImage = request.Notes is not null || request.ImageUrl is not null;
        if (updateNotesOrImage)
        {
            var (existingCleanNotes, existingImg) = ExtractNotesAndImageUrl(unit.Notes);
            var existingEffectiveImg = !string.IsNullOrWhiteSpace(unit.ImageUrl) ? unit.ImageUrl : existingImg;
            var (reqCleanNotes, reqExtractedImg) = request.Notes is not null
                ? ExtractNotesAndImageUrl(request.Notes)
                : (existingCleanNotes, null);

            var rawTargetNotes = request.Notes is not null ? reqCleanNotes : existingCleanNotes;
            var rawTargetImg = request.ImageUrl is not null
                ? (string.IsNullOrWhiteSpace(request.ImageUrl) ? null : request.ImageUrl.Trim())
                : (reqExtractedImg ?? existingEffectiveImg);

            (targetNotes, targetImg) = ValidateNotesAndImage(rawTargetNotes, rawTargetImg);
        }

        // INV-06: Two-way map AreaId sync with collision guard
        if (areaChanged && unit.UnitMapPosition is not null && request.AreaId.HasValue)
        {
            var existingInTargetArea = await _dbContext.UnitMapPositions
                .AsNoTracking()
                .Include(p => p.Unit)
                .Where(p => p.AreaId == request.AreaId.Value && p.UnitId != unit.Id)
                .ToListAsync(cancellationToken);

            var overlapping = existingInTargetArea.FirstOrDefault(other =>
                StorageUnitPolicy.DoRectanglesOverlap(
                    unit.UnitMapPosition.X, unit.UnitMapPosition.Y, unit.UnitMapPosition.Width, unit.UnitMapPosition.Height,
                    other.X, other.Y, other.Width, other.Height));
            if (overlapping is not null)
                throw AppException.FromError(ManagerErrors.MapLayoutOverlapDetected(newCode, overlapping.Unit.UnitCode));

            unit.UnitMapPosition.AreaId = request.AreaId.Value;
        }

        // Apply mutations
        var now = DateTimeOffset.UtcNow;
        unit.PhysicalStatus = targetStatus;
        unit.UnitCode = newCode;
        unit.UnitTypeId = targetUnitTypeId;
        if (request.AreaId.HasValue) unit.AreaId = request.AreaId.Value;
        if (request.FloorLabel is not null) unit.FloorLabel = requestedFloor;
        if (request.ZoneLabel is not null) unit.ZoneLabel = requestedZone;
        if (reqLen.HasValue) unit.CustomLengthM = reqLen;
        if (reqWid.HasValue) unit.CustomWidthM = reqWid;
        if (reqHei.HasValue) unit.CustomHeightM = reqHei;
        unit.CustomAreaM2 = effectiveArea;

        if (explicitCat is not null)
            unit.StorageCategory = explicitCat;

        var effectiveCat = !string.IsNullOrWhiteSpace(unit.StorageCategory) ? unit.StorageCategory : unitType.Name;
        var canonicalEffectiveCat = StorageCategoryClassifier.ClassifyCanonicalGroup(effectiveCat);
        if (!isOccupancyLocked && !StorageCategoryClassifier.IsUnitTypeMatchingCategory(unitType.Code, unitType.Name, canonicalEffectiveCat))
        {
            var allTypes = await _dbContext.UnitTypes.Where(t => t.IsActive).ToListAsync(cancellationToken);
            var bestTypeId = StorageCategoryClassifier.FindBestMatchingUnitTypeId(allTypes, effectiveCat, effectiveArea);
            if (allTypes.FirstOrDefault(t => t.Id == bestTypeId) is { } resolvedType)
            {
                unitType = resolvedType;
                unit.UnitTypeId = resolvedType.Id;
            }
        }

        // INV-04: Preserve existing CustomMonthlyRate on non-pricing edits (and never mutate while occupied/reserved)
        var shouldRecalculateRate = !isOccupancyLocked && (dimensionsChanged || categoryChanged || unitTypeChanged
            || !unit.CustomMonthlyRate.HasValue || unit.CustomMonthlyRate.Value <= 0m);

        if (request.CustomMonthlyRate.HasValue)
        {
            if (request.CustomMonthlyRate.Value <= 0m || request.CustomMonthlyRate.Value > _unitPolicySettings.MaxMonthlyRate)
                throw AppException.FromError(ManagerErrors.UnitInvalidMonthlyRate(_unitPolicySettings.MaxMonthlyRate));
            unit.CustomMonthlyRate = request.CustomMonthlyRate.Value;
        }
        else if (shouldRecalculateRate)
        {
            var (basePricePerSqm, categorySurcharge) = await ResolveUnitPricingComponentsAsync(effectiveCat, cancellationToken, unit.BasePricePerSqm, unit.CategorySurcharge);
            unit.BasePricePerSqm = basePricePerSqm;
            unit.CategorySurcharge = categorySurcharge;
            unit.CustomMonthlyRate = effectiveArea * basePricePerSqm + categorySurcharge;
        }

        if (updateNotesOrImage)
        {
            unit.Notes = targetNotes;
            unit.ImageUrl = targetImg;
        }

        if (statusChanged)
        {
            var rawReason = !string.IsNullOrWhiteSpace(request.StatusChangeReason)
                ? request.StatusChangeReason.Trim()
                : StorageUnitValidationConstants.DefaultManagerStatusChangeReason;
            var boundedReason = rawReason.Length <= _unitPolicySettings.MaxNotesLength
                ? rawReason
                : rawReason[.._unitPolicySettings.MaxNotesLength];

            _dbContext.UnitStatusHistories.Add(new UnitStatusHistory
            {
                StorageUnitId = unit.Id,
                OldStatus = previousStatus,
                NewStatus = targetStatus,
                Reason = boundedReason,
                ChangedBy = currentUserId,
                ChangedAt = now
            });
        }

        unit.UpdatedAt = now;
        await _dbContext.SaveChangesAsync(cancellationToken);

        return MapToManagerUnitDto(unit, unitType, targetArea?.Name);
    }

    public async Task DeleteUnitAsync(
        long unitId,
        long currentUserId,
        bool isSystemAdmin,
        CancellationToken cancellationToken = default)
    {
        var unit = await _dbContext.StorageUnits
            .Include(u => u.UnitAllocations)
            .Include(u => u.UnitMapPosition)
            .Include(u => u.UnitStatusHistories)
            .FirstOrDefaultAsync(u => u.Id == unitId, cancellationToken);

        if (unit == null)
        {
            throw AppException.FromError(ManagerErrors.UnitNotFound);
        }

        await EnsureFacilityAccessAsync(unit.FacilityId, currentUserId, isSystemAdmin, cancellationToken);

        if (unit.PhysicalStatus == StorageUnitStatusConstants.Occupied ||
            unit.PhysicalStatus == StorageUnitStatusConstants.Reserved ||
            unit.UnitAllocations.Any())
        {
            throw AppException.FromError(ManagerErrors.UnitCannotDeleteHasRentals);
        }

        var hasLinkedData = await _dbContext.SupportTickets.AnyAsync(t => t.StorageUnitId == unitId, cancellationToken)
            || await _dbContext.Inspections.AnyAsync(i => i.StorageUnitId == unitId, cancellationToken)
            || await _dbContext.MaintenanceWorkOrders.AnyAsync(m => m.StorageUnitId == unitId, cancellationToken)
            || await _dbContext.UnitTransferRequests.AnyAsync(ut => ut.FromUnitId == unitId || ut.ToUnitId == unitId, cancellationToken);

        if (hasLinkedData)
        {
            throw AppException.FromError(ManagerErrors.UnitCannotDeleteHasHistory);
        }

        if (unit.UnitStatusHistories.Any())
        {
            _dbContext.UnitStatusHistories.RemoveRange(unit.UnitStatusHistories);
        }

        if (unit.UnitMapPosition != null)
        {
            _dbContext.UnitMapPositions.Remove(unit.UnitMapPosition);
        }

        _dbContext.StorageUnits.Remove(unit);
        await _dbContext.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("User {UserId} deleted storage unit {UnitCode} (Id: {UnitId}) at facility {FacilityId}.",
            currentUserId, unit.UnitCode, unitId, unit.FacilityId);
    }

    public async Task<ManagerMapLayoutDto> GetMapLayoutAsync(

        long facilityId,

        long currentUserId,

        bool isSystemAdmin,

        CancellationToken cancellationToken = default)

    {

        await EnsureFacilityAccessAsync(facilityId, currentUserId, isSystemAdmin, cancellationToken);



        var facility = await _dbContext.Facilities

            .AsNoTracking()

            .FirstOrDefaultAsync(f => f.Id == facilityId, cancellationToken);

        if (facility == null)

        {

            throw AppException.FromError(ManagerErrors.FacilityNotFound);

        }



        var areas = await _dbContext.FacilityAreas

            .AsNoTracking()

            .Where(a => a.FacilityId == facilityId && a.AreaType == "zone")

            .OrderBy(a => a.DisplayOrder)

            .Select(a => new ManagerAreaLayoutDto

            {

                AreaId = a.Id,

                Code = a.Code,

                Name = a.Name,

                AreaType = a.AreaType,

                DisplayOrder = a.DisplayOrder,

                MapMetadata = a.MapMetadata

            })

            .ToListAsync(cancellationToken);



        var unitPositions = await _dbContext.UnitMapPositions

            .AsNoTracking()

            .Include(p => p.Unit)

            .Where(p => p.Unit.FacilityId == facilityId)

            .Select(p => new ManagerUnitMapPositionDto

            {

                UnitId = p.UnitId,

                UnitCode = p.Unit.UnitCode,

                AreaId = p.AreaId,

                X = p.X,

                Y = p.Y,

                Width = p.Width,

                Height = p.Height,

                RotationDegrees = p.RotationDegrees,

                PhysicalStatus = p.Unit.PhysicalStatus,

                Metadata = p.Metadata

            })

            .ToListAsync(cancellationToken);



        return new ManagerMapLayoutDto

        {

            FacilityId = facilityId,

            FacilityName = facility.Name,

            Areas = areas,

            UnitPositions = unitPositions

        };

    }



    public async Task<int> UpdateMapLayoutAsync(
        long facilityId,
        ManagerUpdateMapLayoutRequest request,
        long currentUserId,
        bool isSystemAdmin,
        CancellationToken cancellationToken = default)
    {
        await EnsureFacilityAccessAsync(facilityId, currentUserId, isSystemAdmin, cancellationToken);

        var positions = request.Positions ?? [];
        if (positions.Count == 0)
            return 0;

        // 1. Guard duplicate unit IDs inside the same batch
        var seenUnits = new HashSet<long>();
        foreach (var pos in positions)
        {
            if (!seenUnits.Add(pos.UnitId))
                throw AppException.FromError(ManagerErrors.MapLayoutDuplicateUnit(pos.UnitId));
        }

        // 2. Batch-load facility units, areas, positions, and active occupancy locks (zero N+1)
        var facilityUnits = await _dbContext.StorageUnits
            .Where(u => u.FacilityId == facilityId)
            .ToDictionaryAsync(u => u.Id, cancellationToken);

        var facilityAreas = await _dbContext.FacilityAreas
            .AsNoTracking()
            .Where(a => a.FacilityId == facilityId)
            .ToDictionaryAsync(a => a.Id, cancellationToken);

        var existingPositions = await _dbContext.UnitMapPositions
            .Where(p => p.Unit.FacilityId == facilityId)
            .ToDictionaryAsync(p => p.UnitId, cancellationToken);

        var incomingUnitIds = seenUnits.ToList();
        var activeAllocatedUnitIds = (await _dbContext.UnitAllocations
                .AsNoTracking()
                .Where(ua => incomingUnitIds.Contains(ua.StorageUnitId) && ua.Status == AllocationStatusConstants.Active)
                .Select(ua => ua.StorageUnitId)
                .Distinct()
                .ToListAsync(cancellationToken))
            .ToHashSet();

        // 3. Validate coordinates, scope, metadata JSON, and occupancy cross-area lock
        var normalizedMetadataByUnit = new Dictionary<long, string>(positions.Count);
        foreach (var pos in positions)
        {
            if (!facilityUnits.TryGetValue(pos.UnitId, out var unit))
                throw AppException.FromError(ManagerErrors.UnitNotFound);

            if (!facilityAreas.TryGetValue(pos.AreaId, out _))
                throw AppException.FromError(ManagerErrors.AreaNotFound);

            ValidateMapPositionBounds(pos, unit.UnitCode);
            normalizedMetadataByUnit[pos.UnitId] = ValidateAndNormalizeMetadataJson(pos.Metadata);

            var currentAreaId = existingPositions.TryGetValue(pos.UnitId, out var existingPos)
                ? existingPos.AreaId
                : unit.AreaId;

            var isChangingArea = currentAreaId.HasValue && currentAreaId.Value != pos.AreaId;
            if (isChangingArea && (StorageUnitPolicy.IsSystemManagedStatus(unit.PhysicalStatus) || activeAllocatedUnitIds.Contains(unit.Id)))
                throw AppException.FromError(ManagerErrors.UnitOccupiedCannotMoveArea);
        }

        // 4. Merge final map state and enforce zero rectangle overlap per AreaId (INV-06)
        var finalRectsByArea = new Dictionary<long, List<(long UnitId, string UnitCode, decimal X, decimal Y, decimal W, decimal H)>>();
        var incomingByUnitId = positions.ToDictionary(p => p.UnitId);

        foreach (var existing in existingPositions.Values)
        {
            if (incomingByUnitId.ContainsKey(existing.UnitId))
                continue;

            var code = facilityUnits.TryGetValue(existing.UnitId, out var u) ? u.UnitCode : $"#{existing.UnitId}";
            AddFinalRect(finalRectsByArea, existing.AreaId, (existing.UnitId, code, existing.X, existing.Y, existing.Width, existing.Height));
        }

        foreach (var pos in positions)
        {
            var code = facilityUnits[pos.UnitId].UnitCode;
            AddFinalRect(finalRectsByArea, pos.AreaId, (pos.UnitId, code, pos.X, pos.Y, pos.Width, pos.Height));
        }

        foreach (var areaRects in finalRectsByArea.Values)
        {
            for (var i = 0; i < areaRects.Count; i++)
            {
                var a = areaRects[i];
                for (var j = i + 1; j < areaRects.Count; j++)
                {
                    var b = areaRects[j];
                    if (StorageUnitPolicy.DoRectanglesOverlap(a.X, a.Y, a.W, a.H, b.X, b.Y, b.W, b.H))
                        throw AppException.FromError(ManagerErrors.MapLayoutOverlapDetected(a.UnitCode, b.UnitCode));
                }
            }
        }

        // 5. Persist positions & two-way sync StorageUnit.AreaId / FloorLabel / ZoneLabel
        var now = DateTimeOffset.UtcNow;
        foreach (var pos in positions)
        {
            var unit = facilityUnits[pos.UnitId];
            var area = facilityAreas[pos.AreaId];
            var metadata = normalizedMetadataByUnit[pos.UnitId];

            if (existingPositions.TryGetValue(pos.UnitId, out var existing))
            {
                existing.AreaId = pos.AreaId;
                existing.X = pos.X;
                existing.Y = pos.Y;
                existing.Width = pos.Width;
                existing.Height = pos.Height;
                existing.RotationDegrees = pos.RotationDegrees;
                existing.Metadata = metadata;
            }
            else
            {
                _dbContext.UnitMapPositions.Add(new UnitMapPosition
                {
                    UnitId = pos.UnitId,
                    AreaId = pos.AreaId,
                    X = pos.X,
                    Y = pos.Y,
                    Width = pos.Width,
                    Height = pos.Height,
                    RotationDegrees = pos.RotationDegrees,
                    Metadata = metadata
                });
            }

            if (unit.AreaId != pos.AreaId)
            {
                unit.AreaId = pos.AreaId;
                if (StorageUnitPolicy.TryParseZoneCode(area.Code, out var syncedFloor, out var syncedZone))
                {
                    unit.FloorLabel = syncedFloor;
                    unit.ZoneLabel = syncedZone;
                }
                unit.UpdatedAt = now;
            }
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        return positions.Count;
    }



    public async Task<IReadOnlyList<ManagerTransferRequestDto>> GetTransferRequestsAsync(

        long facilityId,

        long currentUserId,

        bool isSystemAdmin,

        CancellationToken cancellationToken = default)

    {

        await EnsureFacilityAccessAsync(facilityId, currentUserId, isSystemAdmin, cancellationToken);



        var requests = await _dbContext.UnitTransferRequests

            .AsNoTracking()

            .Include(r => r.Agreement)

                .ThenInclude(a => a.Customer)

                    .ThenInclude(c => c.User)

            .Include(r => r.FromUnit)

            .Include(r => r.ToUnit)

            .Include(r => r.RequestedUnitType)

            .Include(r => r.SupportTicket)

            .Where(r => r.FromUnit.FacilityId == facilityId || r.RequestedFacilityId == facilityId)

            .OrderByDescending(r => r.CreatedAt)

            .Select(r => new ManagerTransferRequestDto

            {

                Id = r.Id,

                AgreementId = r.AgreementId,

                AgreementNo = r.Agreement.AgreementNo,

                CustomerId = r.Agreement.CustomerId,

                CustomerName = r.Agreement.Customer.FullName,

                CustomerPhone = r.Agreement.Customer.User.PhoneNumber ?? string.Empty,

                FromUnitId = r.FromUnitId,

                FromUnitCode = r.FromUnit.UnitCode,

                RequestedUnitTypeId = r.RequestedUnitTypeId,

                RequestedUnitTypeName = r.RequestedUnitType.Name,

                RequestedFacilityId = r.RequestedFacilityId,

                MoveOutDate = r.MoveOutDate,

                MoveInDate = r.MoveInDate,

                DiffRentAmount = r.DiffRentAmount,

                DiffDepositAmount = r.DiffDepositAmount,

                ProcessingFee = r.ProcessingFee,

                CleaningFee = r.CleaningFee,

                ShippingFee = 0m,

                TotalPaidAmount = r.TotalPaidAmount,

                RescheduleCount = r.RescheduleCount,

                ToUnitId = r.ToUnitId,

                ToUnitCode = r.ToUnit != null ? r.ToUnit.UnitCode : null,

                RequestedEffectiveDate = r.RequestedEffectiveDate,

                Reason = r.Reason,

                Status = r.Status,

                RequestedBy = r.RequestedBy,

                SupportTicketId = r.SupportTicketId,

                SupportTicketNo = r.SupportTicket != null ? r.SupportTicket.TicketNo : null,

                TransferType = r.TransferType,

                AppliedPolicyVersionId = r.AppliedPolicyVersionId,

                CustomerAcceptedAt = r.CustomerAcceptedAt,

                ReviewedBy = r.ReviewedBy,

                ReviewedAt = r.ReviewedAt,

                CreatedAt = r.CreatedAt

            })

            .ToListAsync(cancellationToken);



        return requests;

    }



    public async Task<ManagerTransferRequestDto> DecideTransferRequestAsync(

        long transferRequestId,

        ManagerDecideTransferRequest request,

        long currentUserId,

        bool isSystemAdmin,

        CancellationToken cancellationToken = default)

    {

        var transferReq = await _dbContext.UnitTransferRequests

            .Include(r => r.Agreement)

                .ThenInclude(a => a.Customer)

                    .ThenInclude(c => c.User)

            .Include(r => r.FromUnit)

            .Include(r => r.ToUnit)

            .Include(r => r.RequestedUnitType)

            .Include(r => r.SupportTicket)

            .FirstOrDefaultAsync(r => r.Id == transferRequestId, cancellationToken);



        if (transferReq == null)

            throw new AppException(Error.NotFound("TransferRequest.NotFound", "Không tìm thấy yêu cầu chuyển kho."));



        await EnsureFacilityAccessAsync(transferReq.FromUnit.FacilityId, currentUserId, isSystemAdmin, cancellationToken);



        var currentStatus = (transferReq.Status ?? string.Empty).Trim().ToLowerInvariant();
        if (transferReq.ReviewedAt.HasValue
            || currentStatus is TransferRequestStatusConstants.Completed
                or TransferRequestStatusConstants.Rejected
                or TransferRequestStatusConstants.Cancelled
                or TransferRequestStatusConstants.CancelledOverdueMoveOut
                or TransferRequestStatusConstants.MovedOutInTransit)
            throw AppException.FromError(ManagerErrors.TransferRequestNotPending);

        var decision = (request.Decision ?? string.Empty).Trim().ToLowerInvariant();
        if (!ApprovalDecisionConstants.All.Contains(decision))
            throw AppException.FromError(ManagerErrors.InvalidDecision);

        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var expectedFacilityId = transferReq.RequestedFacilityId > 0
            ? transferReq.RequestedFacilityId
            : transferReq.FromUnit.FacilityId;

        if (decision == ProposalStatusConstants.Approved)
        {
            if (transferReq.TotalPaidAmount > 0m && !transferReq.CustomerAcceptedAt.HasValue)
                throw AppException.FromError(ManagerErrors.TransferNotAcceptedByCustomer);

            StorageUnit? targetUnit = null;

            if (request.TargetUnitId.HasValue && request.TargetUnitId.Value > 0)
            {
                targetUnit = await _dbContext.StorageUnits
                    .Include(u => u.UnitType)
                    .FirstOrDefaultAsync(u => u.Id == request.TargetUnitId.Value, cancellationToken);

                if (targetUnit == null)
                    throw new AppException(Error.NotFound("StorageUnit.NotFound", "Không tìm thấy ô kho chỉ định."));

                if (targetUnit.FacilityId != expectedFacilityId)
                    throw new AppException(Error.Validation("StorageUnit.DifferentFacility", "Ô kho chỉ định không thuộc cơ sở chuyển đổi."));

                var isSameReservedUnit = transferReq.ToUnitId == targetUnit.Id
                    && string.Equals(targetUnit.PhysicalStatus, StorageUnitStatusConstants.Reserved, StringComparison.OrdinalIgnoreCase);

                if (!isSameReservedUnit && !string.Equals(targetUnit.PhysicalStatus, StorageUnitStatusConstants.Available, StringComparison.OrdinalIgnoreCase))
                    throw new AppException(Error.Validation("StorageUnit.NotAvailable", "Ô kho chỉ định hiện không sẵn sàng (Available)."));
            }
            else
            {
                targetUnit = await _dbContext.StorageUnits
                    .Include(u => u.UnitType)
                    .Where(u => u.FacilityId == expectedFacilityId
                                && u.UnitTypeId == transferReq.RequestedUnitTypeId
                                && u.PhysicalStatus.ToLower() == StorageUnitStatusConstants.Available
                                && u.Id != transferReq.FromUnitId)
                    .FirstOrDefaultAsync(cancellationToken);

                if (targetUnit == null)
                {
                    targetUnit = await _dbContext.StorageUnits
                        .Include(u => u.UnitType)
                        .Where(u => u.FacilityId == expectedFacilityId
                                    && u.PhysicalStatus.ToLower() == StorageUnitStatusConstants.Available
                                    && u.Id != transferReq.FromUnitId)
                        .FirstOrDefaultAsync(cancellationToken);
                }

                if (targetUnit == null)
                    throw new AppException(Error.Validation("StorageUnit.NoneAvailable", "Không còn ô kho trống phù hợp tại cơ sở để thực hiện chuyển đổi."));
            }

            var billingPeriod = $"{TransferConstants.BillingPeriodPrefix}{transferReq.Id}";
            var transferInvoice = await _dbContext.Invoices
                .FirstOrDefaultAsync(i => (transferReq.TargetInvoiceId.HasValue && i.Id == transferReq.TargetInvoiceId.Value)
                                       || (i.AgreementId == transferReq.AgreementId
                                           && i.BillingPeriod == billingPeriod
                                           && i.Status != InvoiceStatusConstants.Voided),
                                     cancellationToken);

            var requiresPayment = transferReq.TotalPaidAmount > 0m;
            var isPaymentSettled = !requiresPayment
                || currentStatus == TransferRequestStatusConstants.Paid
                || (transferInvoice != null && transferInvoice.Status == InvoiceStatusConstants.Paid);

            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

            if (!isPaymentSettled)
            {
                var prevTargetStatusUnpaid = targetUnit.PhysicalStatus;
                if (!string.Equals(targetUnit.PhysicalStatus, StorageUnitStatusConstants.Reserved, StringComparison.OrdinalIgnoreCase))
                {
                    targetUnit.PhysicalStatus = StorageUnitStatusConstants.Reserved;
                    targetUnit.UpdatedAt = now;
                    _dbContext.UnitStatusHistories.Add(new UnitStatusHistory
                    {
                        StorageUnitId = targetUnit.Id,
                        OldStatus = prevTargetStatusUnpaid,
                        NewStatus = StorageUnitStatusConstants.Reserved,
                        Reason = $"Manager approved transfer #{transferReq.Id}; holding target unit pending customer payment.",
                        ChangedBy = currentUserId,
                        ChangedAt = now
                    });
                }

                if (transferInvoice == null)
                {
                    var generatedInvoice = new Invoice
                    {
                        InvoiceNo = $"{TransferConstants.InvoicePrefix}{now:yyyyMMdd}-{transferReq.Id:D6}",
                        CustomerId = transferReq.Agreement.CustomerId,
                        AgreementId = transferReq.AgreementId,
                        BillingPeriod = billingPeriod,
                        IssueDate = today,
                        DueDate = transferReq.MoveOutDate >= today ? transferReq.MoveOutDate : today,
                        Currency = PaymentConstants.CurrencyVnd,
                        SubtotalAmount = transferReq.TotalPaidAmount,
                        TotalAmount = transferReq.TotalPaidAmount,
                        Status = InvoiceStatusConstants.Open,
                        CreatedAt = now,
                        UpdatedAt = now
                    };
                    _dbContext.Invoices.Add(generatedInvoice);
                    await _dbContext.SaveChangesAsync(cancellationToken);

                    transferReq.TargetInvoiceId = generatedInvoice.Id;
                    if (transferReq.DiffRentAmount > 0)
                    {
                        _dbContext.InvoiceLines.Add(new InvoiceLine
                        {
                            InvoiceId = generatedInvoice.Id,
                            LineType = InvoiceLineTypeConstants.Rent,
                            Description = $"Chênh lệch tiền thuê còn lại #{transferReq.Id}",
                            Quantity = 1,
                            UnitPrice = transferReq.DiffRentAmount,
                            LineAmount = transferReq.DiffRentAmount,
                            Metadata = "{}"
                        });
                    }
                    if (transferReq.DiffDepositAmount > 0)
                    {
                        _dbContext.InvoiceLines.Add(new InvoiceLine
                        {
                            InvoiceId = generatedInvoice.Id,
                            LineType = InvoiceLineTypeConstants.Deposit,
                            Description = $"Chênh lệch tiền đặt cọc #{transferReq.Id}",
                            Quantity = 1,
                            UnitPrice = transferReq.DiffDepositAmount,
                            LineAmount = transferReq.DiffDepositAmount,
                            Metadata = "{}"
                        });
                    }
                    if (transferReq.ProcessingFee > 0)
                    {
                        _dbContext.InvoiceLines.Add(new InvoiceLine
                        {
                            InvoiceId = generatedInvoice.Id,
                            LineType = InvoiceLineTypeConstants.Fee,
                            Description = $"Phí xử lý chuyển cơ sở #{transferReq.Id}",
                            Quantity = 1,
                            UnitPrice = transferReq.ProcessingFee,
                            LineAmount = transferReq.ProcessingFee,
                            Metadata = "{}"
                        });
                    }
                    if (transferReq.CleaningFee > 0)
                    {
                        _dbContext.InvoiceLines.Add(new InvoiceLine
                        {
                            InvoiceId = generatedInvoice.Id,
                            LineType = InvoiceLineTypeConstants.Service,
                            Description = $"Phí vệ sinh kho cũ #{transferReq.Id}",
                            Quantity = 1,
                            UnitPrice = transferReq.CleaningFee,
                            LineAmount = transferReq.CleaningFee,
                            Metadata = "{}"
                        });
                    }
                }

                transferReq.ToUnitId = targetUnit.Id;
                transferReq.ToUnit = targetUnit;
                transferReq.Status = TransferRequestStatusConstants.PendingPayment;
                transferReq.ReviewedBy = currentUserId;
                transferReq.ReviewedAt = now;
                var approvedNote = !string.IsNullOrWhiteSpace(request.ReviewNotes)
                    ? $"{transferReq.Reason} | Phê duyệt: {request.ReviewNotes}"
                    : transferReq.Reason;
                transferReq.Reason = approvedNote.Length <= 255 ? approvedNote : approvedNote[..255];

                await _dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);

                await NotifyTransferApprovedAsync(transferReq, targetUnit, isPaymentSettled: false, cancellationToken);

                return new ManagerTransferRequestDto
                {
                    Id = transferReq.Id,
                    AgreementId = transferReq.AgreementId,
                    AgreementNo = transferReq.Agreement.AgreementNo,
                    CustomerId = transferReq.Agreement.CustomerId,
                    CustomerName = transferReq.Agreement.Customer.FullName,
                    CustomerPhone = transferReq.Agreement.Customer.User.PhoneNumber ?? string.Empty,
                    FromUnitId = transferReq.FromUnitId,
                    FromUnitCode = transferReq.FromUnit.UnitCode,
                    RequestedUnitTypeId = transferReq.RequestedUnitTypeId,
                    RequestedUnitTypeName = transferReq.RequestedUnitType.Name,
                    RequestedFacilityId = transferReq.RequestedFacilityId,
                    MoveOutDate = transferReq.MoveOutDate,
                    MoveInDate = transferReq.MoveInDate,
                    DiffRentAmount = transferReq.DiffRentAmount,
                    DiffDepositAmount = transferReq.DiffDepositAmount,
                    ProcessingFee = transferReq.ProcessingFee,
                    CleaningFee = transferReq.CleaningFee,
                    ShippingFee = 0m,
                    TotalPaidAmount = transferReq.TotalPaidAmount,
                    RescheduleCount = transferReq.RescheduleCount,
                    ToUnitId = transferReq.ToUnitId,
                    ToUnitCode = transferReq.ToUnit?.UnitCode,
                    RequestedEffectiveDate = transferReq.RequestedEffectiveDate,
                    Reason = transferReq.Reason,
                    Status = transferReq.Status,
                    RequestedBy = transferReq.RequestedBy,
                    SupportTicketId = transferReq.SupportTicketId,
                    SupportTicketNo = transferReq.SupportTicket?.TicketNo,
                    TransferType = transferReq.TransferType,
                    AppliedPolicyVersionId = transferReq.AppliedPolicyVersionId,
                    CustomerAcceptedAt = transferReq.CustomerAcceptedAt,
                    ReviewedBy = transferReq.ReviewedBy,
                    ReviewedAt = transferReq.ReviewedAt,
                    CreatedAt = transferReq.CreatedAt
                };
            }



            // Cross-facility transfer (even when 0 VND or pre-paid) requires 2-stage Staff handover:
            // Source Staff verifies old unit move-out -> MovedOut_InTransit -> Destination Staff hands over new unit & PIN -> Completed.
            var isCrossFacility = targetUnit.FacilityId != transferReq.Agreement.FacilityId;
            if (isCrossFacility)
            {
                var prevTargetStatusCross = targetUnit.PhysicalStatus;
                if (!string.Equals(targetUnit.PhysicalStatus, StorageUnitStatusConstants.Reserved, StringComparison.OrdinalIgnoreCase))
                {
                    targetUnit.PhysicalStatus = StorageUnitStatusConstants.Reserved;
                    targetUnit.UpdatedAt = now;
                    _dbContext.UnitStatusHistories.Add(new UnitStatusHistory
                    {
                        StorageUnitId = targetUnit.Id,
                        OldStatus = prevTargetStatusCross,
                        NewStatus = StorageUnitStatusConstants.Reserved,
                        Reason = $"Manager approved cross-facility transfer #{transferReq.Id}; holding target unit awaiting 2-stage staff handover.",
                        ChangedBy = currentUserId,
                        ChangedAt = now
                    });
                }

                transferReq.ToUnitId = targetUnit.Id;
                transferReq.ToUnit = targetUnit;
                transferReq.Status = currentStatus == TransferRequestStatusConstants.Paid
                    ? TransferRequestStatusConstants.Paid
                    : TransferRequestStatusConstants.Approved;
                transferReq.ReviewedBy = currentUserId;
                transferReq.ReviewedAt = now;
                var crossApprovedNote = !string.IsNullOrWhiteSpace(request.ReviewNotes)
                    ? $"{transferReq.Reason} | Phê duyệt: {request.ReviewNotes}"
                    : transferReq.Reason;
                transferReq.Reason = crossApprovedNote.Length <= 255 ? crossApprovedNote : crossApprovedNote[..255];

                await _dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);

                await NotifyTransferApprovedAsync(transferReq, targetUnit, isPaymentSettled: true, cancellationToken);

                return new ManagerTransferRequestDto
                {
                    Id = transferReq.Id,
                    AgreementId = transferReq.AgreementId,
                    AgreementNo = transferReq.Agreement.AgreementNo,
                    CustomerId = transferReq.Agreement.CustomerId,
                    CustomerName = transferReq.Agreement.Customer.FullName,
                    CustomerPhone = transferReq.Agreement.Customer.User.PhoneNumber ?? string.Empty,
                    FromUnitId = transferReq.FromUnitId,
                    FromUnitCode = transferReq.FromUnit.UnitCode,
                    RequestedUnitTypeId = transferReq.RequestedUnitTypeId,
                    RequestedUnitTypeName = transferReq.RequestedUnitType.Name,
                    RequestedFacilityId = transferReq.RequestedFacilityId,
                    ToUnitId = transferReq.ToUnitId,
                    ToUnitCode = targetUnit.UnitCode,
                    MoveOutDate = transferReq.MoveOutDate,
                    MoveInDate = transferReq.MoveInDate,
                    DiffRentAmount = transferReq.DiffRentAmount,
                    DiffDepositAmount = transferReq.DiffDepositAmount,
                    ProcessingFee = transferReq.ProcessingFee,
                    CleaningFee = transferReq.CleaningFee,
                    ShippingFee = 0m,
                    TotalPaidAmount = transferReq.TotalPaidAmount,
                    Reason = transferReq.Reason,
                    Status = transferReq.Status,
                    RequestedBy = transferReq.RequestedBy,
                    SupportTicketId = transferReq.SupportTicketId,
                    SupportTicketNo = transferReq.SupportTicket?.TicketNo,
                    TransferType = transferReq.TransferType,
                    AppliedPolicyVersionId = transferReq.AppliedPolicyVersionId,
                    CustomerAcceptedAt = transferReq.CustomerAcceptedAt,
                    ReviewedBy = transferReq.ReviewedBy,
                    ReviewedAt = transferReq.ReviewedAt,
                    CreatedAt = transferReq.CreatedAt
                };
            }

            var activeAlloc = await _dbContext.UnitAllocations

                .Where(ua => ua.AgreementId == transferReq.AgreementId && ua.Status == AllocationStatusConstants.Active)

                .OrderByDescending(ua => ua.Id)

                .FirstOrDefaultAsync(cancellationToken);



            if (activeAlloc != null)

            {

                activeAlloc.Status = AllocationStatusConstants.Released;

                activeAlloc.EndedAt = now;

                if (today > activeAlloc.AllocationStartDate)

                {

                    activeAlloc.AllocationEndDate = today;

                }

                else if (activeAlloc.AllocationEndDate <= activeAlloc.AllocationStartDate)

                {

                    activeAlloc.AllocationEndDate = activeAlloc.AllocationStartDate.AddDays(1);

                }

            }



            var oldUnit = transferReq.FromUnit;
            var prevOldStatus = oldUnit?.PhysicalStatus;

            if (oldUnit != null)

            {

                if (oldUnit.PhysicalStatus != StorageUnitStatusConstants.Maintenance &&

                    oldUnit.PhysicalStatus != StorageUnitStatusConstants.UnderMaintenanceValue)

                {

                    oldUnit.PhysicalStatus = StorageUnitStatusConstants.Maintenance;

                }

                oldUnit.UpdatedAt = now;

            }



            if (oldUnit != null)
            {
                _dbContext.UnitStatusHistories.Add(new UnitStatusHistory
                {
                    StorageUnitId = oldUnit.Id,
                    OldStatus = prevOldStatus,
                    NewStatus = oldUnit.PhysicalStatus,
                    Reason = $"Manager approved unit transfer request #{transferReq.Id} for agreement #{transferReq.Agreement.AgreementNo}",
                    ChangedBy = currentUserId,
                    ChangedAt = now
                });
            }

            var agreement = transferReq.Agreement;
            List<SupportTicket>? linkedTickets = null;
            if (agreement.FacilityId != targetUnit.FacilityId)
            {
                linkedTickets = await _dbContext.SupportTickets
                    .Where(t => t.AgreementId == agreement.Id && t.FacilityId != targetUnit.FacilityId)
                    .ToListAsync(cancellationToken);
                foreach (var ticket in linkedTickets)
                {
                    ticket.AgreementId = null;
                }
            }

            // Step 1: Persist old allocation release and temporary ticket detach first inside the transaction
            await _dbContext.SaveChangesAsync(cancellationToken);

            // Step 2: Update Agreement FacilityId & snapshots and persist before adding new UnitAllocation
            agreement.FacilityId = targetUnit.FacilityId;
            if (transferReq.DiffDepositAmount > 0)
            {
                agreement.DepositSnapshot += transferReq.DiffDepositAmount;
                agreement.DepositBalance += transferReq.DiffDepositAmount;
            }
            var targetRate = await _dbContext.FacilityRates
                .AsNoTracking()
                .Where(r => r.FacilityId == targetUnit.FacilityId && r.UnitTypeId == targetUnit.UnitTypeId && r.ValidFrom <= today && (r.ValidTo == null || r.ValidTo >= today))
                .OrderByDescending(r => r.ValidFrom)
                .FirstOrDefaultAsync(cancellationToken);
            if (targetRate != null)
            {
                agreement.MonthlyRateSnapshot = targetRate.MonthlyRate;
            }
            agreement.UpdatedAt = now;
            await _dbContext.SaveChangesAsync(cancellationToken);

            // Step 3: Occupy target unit, insert new UnitAllocation, update credentials & transfer status
            var prevTargetStatus = targetUnit.PhysicalStatus;
            targetUnit.PhysicalStatus = StorageUnitStatusConstants.Occupied;
            _dbContext.UnitStatusHistories.Add(new UnitStatusHistory
            {
                StorageUnitId = targetUnit.Id,
                OldStatus = prevTargetStatus,
                NewStatus = StorageUnitStatusConstants.Occupied,
                Reason = $"Manager approved unit transfer request #{transferReq.Id} from unit {oldUnit?.UnitCode} for agreement #{transferReq.Agreement.AgreementNo}",
                ChangedBy = currentUserId,
                ChangedAt = now
            });
            targetUnit.UpdatedAt = now;

            var newAllocStartDate = today < agreement.StartDate ? agreement.StartDate : today;
            var newAllocEndDate = agreement.EndDate > newAllocStartDate ? agreement.EndDate : newAllocStartDate.AddDays(1);

            _dbContext.UnitAllocations.Add(new UnitAllocation
            {
                StorageUnitId = targetUnit.Id,
                AgreementId = agreement.Id,
                AllocationKind = AllocationKindConstants.Rental,
                AllocationStartDate = newAllocStartDate,
                AllocationEndDate = newAllocEndDate,
                Status = AllocationStatusConstants.Active,
                CreatedAt = now,
                EndedAt = null
            });



            var randomPin = Random.Shared.Next(100000, 999999).ToString("D6");

            var pinCred = await _dbContext.AccessCredentials

                .FirstOrDefaultAsync(c => c.AgreementId == agreement.Id && c.CredentialType == CredentialTypeConstants.Pin, cancellationToken);



            if (pinCred != null)

            {

                pinCred.SecretDigest = BCrypt.Net.BCrypt.HashPassword(randomPin);

                pinCred.DisplayHint = PinProtectionHelper.Encrypt(randomPin);

                pinCred.IssuedAt = now;

                pinCred.Status = CredentialStatusConstants.Active;

            }

            else

            {

                _dbContext.AccessCredentials.Add(new AccessCredential

                {

                    AgreementId = agreement.Id,

                    CredentialType = CredentialTypeConstants.Pin,

                    SecretDigest = BCrypt.Net.BCrypt.HashPassword(randomPin),

                    DisplayHint = PinProtectionHelper.Encrypt(randomPin),

                    IssuedAt = now,

                    ExpiresAt = now.AddYears(1),

                    Status = CredentialStatusConstants.Active,

                    CreatedAt = now

                });

            }



            transferReq.Status = TransferRequestStatusConstants.Completed;

            transferReq.ToUnitId = targetUnit.Id;

            transferReq.ReviewedBy = currentUserId;

            transferReq.ReviewedAt = now;

            transferReq.CompletedAt = now;

            var approvedReason = !string.IsNullOrWhiteSpace(request.ReviewNotes)
                ? $"{transferReq.Reason} | Phê duyệt: {request.ReviewNotes}"
                : transferReq.Reason;
            transferReq.Reason = approvedReason.Length <= 255 ? approvedReason : approvedReason[..255];

            await _dbContext.SaveChangesAsync(cancellationToken);

            if (linkedTickets is { Count: > 0 })
            {
                foreach (var ticket in linkedTickets)
                {
                    ticket.AgreementId = agreement.Id;
                    ticket.FacilityId = targetUnit.FacilityId;
                    if (ticket.StorageUnitId != null)
                    {
                        ticket.StorageUnitId = targetUnit.Id;
                    }
                    ticket.UpdatedAt = now;
                }
            }

            if (transferReq.SupportTicketId.HasValue)
            {
                var transferTicket = linkedTickets?.FirstOrDefault(t => t.Id == transferReq.SupportTicketId.Value)
                    ?? await _dbContext.SupportTickets.FirstOrDefaultAsync(t => t.Id == transferReq.SupportTicketId.Value, cancellationToken);
                if (transferTicket != null && transferTicket.Status is not (TicketStatusConstants.Resolved or TicketStatusConstants.Closed or TicketStatusConstants.Cancelled))
                {
                    transferTicket.Status = TicketStatusConstants.Resolved;
                    transferTicket.ResolvedAt = now;
                    transferTicket.Resolution = $"Đã phê duyệt và hoàn tất chuyển kho theo yêu cầu #{transferReq.Id}.";
                    transferTicket.UpdatedAt = now;
                }
            }

            await _dbContext.SaveChangesAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            transferReq.ToUnit = targetUnit;

            await NotifyTransferApprovedAsync(transferReq, targetUnit, isPaymentSettled: true, cancellationToken);
        }
        else
        {
            if (transferReq.ToUnit != null && string.Equals(transferReq.ToUnit.PhysicalStatus, StorageUnitStatusConstants.Reserved, StringComparison.OrdinalIgnoreCase))
            {
                transferReq.ToUnit.PhysicalStatus = StorageUnitStatusConstants.Available;
                transferReq.ToUnit.UpdatedAt = now;
            }

            var billingPeriod = $"{TransferConstants.BillingPeriodPrefix}{transferReq.Id}";
            var invoices = await _dbContext.Invoices
                .Where(i => (transferReq.TargetInvoiceId.HasValue && i.Id == transferReq.TargetInvoiceId.Value)
                         || (i.AgreementId == transferReq.AgreementId && i.BillingPeriod == billingPeriod))
                .ToListAsync(cancellationToken);

            foreach (var inv in invoices)
            {
                if (inv.Status != InvoiceStatusConstants.Paid && inv.Status != InvoiceStatusConstants.Voided)
                {
                    inv.Status = InvoiceStatusConstants.Voided;
                    inv.VoidedAt = now;
                    inv.UpdatedAt = now;
                }
                else if (inv.Status == InvoiceStatusConstants.Paid)
                {
                    var succeededPayment = await _dbContext.Payments
                        .FirstOrDefaultAsync(p => p.TargetInvoiceId == inv.Id && p.Status == PaymentConstants.StatusSucceeded, cancellationToken);
                    if (succeededPayment != null)
                    {
                        var existingRefund = await _dbContext.Refunds
                            .AnyAsync(r => r.PaymentId == succeededPayment.Id && r.Status != "rejected" && r.Status != "failed", cancellationToken);
                        if (!existingRefund)
                        {
                            _dbContext.Refunds.Add(new Refund
                            {
                                PaymentId = succeededPayment.Id,
                                AgreementId = transferReq.AgreementId,
                                Amount = succeededPayment.Amount,
                                Currency = PaymentConstants.CurrencyVnd,
                                Reason = $"Hoàn tiền do từ chối yêu cầu chuyển kho #{transferReq.Id}",
                                Provider = succeededPayment.Provider,
                                IdempotencyKey = $"TRF-REJ-RFD-{transferReq.Id}-{succeededPayment.Id}",
                                Status = RefundStatusConstants.PendingManagerPayout,
                                RequestedBy = currentUserId,
                                CreatedAt = now,
                                UpdatedAt = now
                            });
                        }
                    }
                }
            }

            if (transferReq.SupportTicketId.HasValue)
            {
                var transferTicket = await _dbContext.SupportTickets
                    .FirstOrDefaultAsync(t => t.Id == transferReq.SupportTicketId.Value, cancellationToken);
                if (transferTicket != null && transferTicket.Status is not (TicketStatusConstants.Resolved or TicketStatusConstants.Closed or TicketStatusConstants.Cancelled))
                {
                    transferTicket.Status = TicketStatusConstants.Resolved;
                    transferTicket.ResolvedAt = now;
                    var rejNote = !string.IsNullOrWhiteSpace(request.ReviewNotes)
                        ? $"Yêu cầu chuyển kho #{transferReq.Id} bị từ chối: {request.ReviewNotes}"
                        : $"Yêu cầu chuyển kho #{transferReq.Id} bị từ chối bởi Manager.";
                    transferTicket.Resolution = rejNote.Length <= 255 ? rejNote : rejNote[..255];
                    transferTicket.UpdatedAt = now;
                }
            }

            transferReq.Status = TransferRequestStatusConstants.Rejected;
            transferReq.ReviewedBy = currentUserId;
            transferReq.ReviewedAt = now;
            var rejectedReason = !string.IsNullOrWhiteSpace(request.ReviewNotes)
                ? $"{transferReq.Reason} | Từ chối: {request.ReviewNotes}"
                : transferReq.Reason;
            transferReq.Reason = rejectedReason.Length <= 255 ? rejectedReason : rejectedReason[..255];

            await _dbContext.SaveChangesAsync(cancellationToken);

            await NotifyTransferRejectedAsync(transferReq, expectedFacilityId, request.ReviewNotes, cancellationToken);
        }

        return new ManagerTransferRequestDto
        {
            Id = transferReq.Id,
            AgreementId = transferReq.AgreementId,
            AgreementNo = transferReq.Agreement.AgreementNo,
            CustomerId = transferReq.Agreement.CustomerId,
            CustomerName = transferReq.Agreement.Customer.FullName,
            CustomerPhone = transferReq.Agreement.Customer.User.PhoneNumber ?? string.Empty,
            FromUnitId = transferReq.FromUnitId,
            FromUnitCode = transferReq.FromUnit.UnitCode,
            RequestedUnitTypeId = transferReq.RequestedUnitTypeId,
            RequestedUnitTypeName = transferReq.RequestedUnitType.Name,
            RequestedFacilityId = transferReq.RequestedFacilityId,
            MoveOutDate = transferReq.MoveOutDate,
            MoveInDate = transferReq.MoveInDate,
            DiffRentAmount = transferReq.DiffRentAmount,
            DiffDepositAmount = transferReq.DiffDepositAmount,
            ProcessingFee = transferReq.ProcessingFee,
            CleaningFee = transferReq.CleaningFee,
            ShippingFee = 0m,
            TotalPaidAmount = transferReq.TotalPaidAmount,
            RescheduleCount = transferReq.RescheduleCount,
            ToUnitId = transferReq.ToUnitId,
            ToUnitCode = transferReq.ToUnit != null ? transferReq.ToUnit.UnitCode : null,
            RequestedEffectiveDate = transferReq.RequestedEffectiveDate,
            Reason = transferReq.Reason,
            Status = transferReq.Status,
            RequestedBy = transferReq.RequestedBy,
            SupportTicketId = transferReq.SupportTicketId,
            SupportTicketNo = transferReq.SupportTicket?.TicketNo,
            TransferType = transferReq.TransferType,
            AppliedPolicyVersionId = transferReq.AppliedPolicyVersionId,
            CustomerAcceptedAt = transferReq.CustomerAcceptedAt,
            ReviewedBy = transferReq.ReviewedBy,
            ReviewedAt = transferReq.ReviewedAt,
            CreatedAt = transferReq.CreatedAt
        };
    }

    private async Task NotifyTransferApprovedAsync(
        UnitTransferRequest transferReq,
        StorageUnit targetUnit,
        bool isPaymentSettled,
        CancellationToken ct)
    {
        var sourceFacilityId = transferReq.FromUnit.FacilityId;
        var targetFacilityId = targetUnit.FacilityId;
        var isCrossFacility = targetFacilityId != sourceFacilityId;
        var facilityNames = await _dbContext.Facilities.AsNoTracking()
            .Where(f => f.Id == sourceFacilityId || f.Id == targetFacilityId)
            .ToDictionaryAsync(f => f.Id, f => f.Name, ct);

        var fromFacilityName = facilityNames.GetValueOrDefault(sourceFacilityId, sourceFacilityId.ToString());
        var targetFacilityName = facilityNames.GetValueOrDefault(targetFacilityId, targetFacilityId.ToString());
        var customerName = transferReq.Agreement.Customer?.FullName ?? StaffConstants.DefaultCustomerName;
        var moveInStr = transferReq.MoveInDate.ToString(_notificationSettings.DateFormat);

        var paymentInstructionTemplate = isPaymentSettled
            ? _notificationSettings.PaymentSettledInstructionTemplate
            : _notificationSettings.PaymentPendingInstructionTemplate;
        var paymentInstruction = paymentInstructionTemplate
            .Replace("{TargetUnitCode}", targetUnit.UnitCode, StringComparison.OrdinalIgnoreCase)
            .Replace("{MoveInDate}", moveInStr, StringComparison.OrdinalIgnoreCase)
            .Replace("{TotalAmount}", $"{transferReq.TotalPaidAmount:N0}{_notificationSettings.CurrencySuffix}", StringComparison.OrdinalIgnoreCase);

        var tokens = new Dictionary<string, string?>
        {
            ["TransferId"] = transferReq.Id.ToString(),
            ["AgreementNo"] = transferReq.Agreement.AgreementNo,
            ["CustomerName"] = customerName,
            ["FromFacilityName"] = fromFacilityName,
            ["TargetFacilityName"] = targetFacilityName,
            ["TargetUnitCode"] = targetUnit.UnitCode,
            ["MoveInDate"] = moveInStr,
            ["PaymentInstruction"] = paymentInstruction
        };

        var payloadData = new
        {
            transferRequestId = transferReq.Id,
            agreementId = transferReq.AgreementId,
            agreementNo = transferReq.Agreement.AgreementNo,
            fromFacilityId = sourceFacilityId,
            targetFacilityId,
            targetUnitId = targetUnit.Id,
            targetUnitCode = targetUnit.UnitCode,
            moveInDate = transferReq.MoveInDate,
            status = transferReq.Status,
            isPaymentSettled,
            isCrossFacility
        };

        if (_notificationService != null)
        {
            await _notificationService.DispatchToUsersAsync(
                new NotificationDispatchRequest(
                    TemplateCode: NotificationTemplateCodes.TransferApprovedCustomer,
                    Tokens: tokens,
                    Data: payloadData,
                    DeduplicationKeyPrefix: $"xfer-app-cust-{transferReq.Id}"),
                [transferReq.Agreement.CustomerId],
                ct);

            if (isCrossFacility && _notificationSettings.NotifyDestinationFacilityOnCrossTransfer)
            {
                var destTemplate = isPaymentSettled
                    ? NotificationTemplateCodes.IncomingCrossFacilityTransferCompleted
                    : NotificationTemplateCodes.IncomingCrossFacilityTransferApproved;

                await _notificationService.DispatchToFacilityRolesAsync(
                    new NotificationDispatchRequest(
                        TemplateCode: destTemplate,
                        Tokens: tokens,
                        Data: payloadData,
                        DeduplicationKeyPrefix: $"xfer-in-app-{transferReq.Id}-{(isPaymentSettled ? "done" : "hold")}"),
                    targetFacilityId,
                    _notificationSettings.DestinationFacilityTransferRoles,
                    ct);
            }
        }

        if (_realtimeNotifier != null)
        {
            await _realtimeNotifier.SendTransferRequestUpdateAsync(sourceFacilityId, payloadData);
            if (isCrossFacility)
                await _realtimeNotifier.SendTransferRequestUpdateAsync(targetFacilityId, payloadData);
        }
    }

    private async Task NotifyTransferRejectedAsync(
        UnitTransferRequest transferReq,
        long targetFacilityId,
        string? reviewNotes,
        CancellationToken ct)
    {
        var sourceFacilityId = transferReq.FromUnit.FacilityId;
        var isCrossFacility = targetFacilityId != sourceFacilityId;
        var targetFacilityName = await _dbContext.Facilities.AsNoTracking()
            .Where(f => f.Id == targetFacilityId)
            .Select(f => f.Name)
            .FirstOrDefaultAsync(ct) ?? targetFacilityId.ToString();

        var reason = string.IsNullOrWhiteSpace(reviewNotes)
            ? _notificationSettings.DefaultTransferRejectionReason
            : reviewNotes.Trim();
        var customerName = transferReq.Agreement.Customer?.FullName ?? StaffConstants.DefaultCustomerName;

        var tokens = new Dictionary<string, string?>
        {
            ["TransferId"] = transferReq.Id.ToString(),
            ["AgreementNo"] = transferReq.Agreement.AgreementNo,
            ["CustomerName"] = customerName,
            ["TargetFacilityName"] = targetFacilityName,
            ["Reason"] = reason
        };

        var payloadData = new
        {
            transferRequestId = transferReq.Id,
            agreementId = transferReq.AgreementId,
            agreementNo = transferReq.Agreement.AgreementNo,
            fromFacilityId = sourceFacilityId,
            targetFacilityId,
            status = transferReq.Status,
            reason,
            isCrossFacility
        };

        if (_notificationService != null)
        {
            await _notificationService.DispatchToUsersAsync(
                new NotificationDispatchRequest(
                    TemplateCode: NotificationTemplateCodes.TransferRejectedCustomer,
                    Tokens: tokens,
                    Data: payloadData,
                    DeduplicationKeyPrefix: $"xfer-rej-cust-{transferReq.Id}"),
                [transferReq.Agreement.CustomerId],
                ct);

            if (isCrossFacility && _notificationSettings.NotifyDestinationFacilityOnCrossTransfer)
            {
                await _notificationService.DispatchToFacilityRolesAsync(
                    new NotificationDispatchRequest(
                        TemplateCode: NotificationTemplateCodes.IncomingCrossFacilityTransferRejected,
                        Tokens: tokens,
                        Data: payloadData,
                        DeduplicationKeyPrefix: $"xfer-in-rej-{transferReq.Id}"),
                    targetFacilityId,
                    _notificationSettings.DestinationFacilityTransferRoles,
                    ct);
            }
        }

        if (_realtimeNotifier != null)
        {
            await _realtimeNotifier.SendTransferRequestUpdateAsync(sourceFacilityId, payloadData);
            if (isCrossFacility)
                await _realtimeNotifier.SendTransferRequestUpdateAsync(targetFacilityId, payloadData);
        }
    }



    private string ValidateAndNormalizeUnitCode(string? rawUnitCode)
    {
        var normalized = (rawUnitCode ?? string.Empty).Trim().ToUpperInvariant();
        if (normalized.Length > _unitPolicySettings.MaxUnitCodeLength)
            throw AppException.FromError(ManagerErrors.UnitFieldTooLong("Mã kho (UnitCode)", _unitPolicySettings.MaxUnitCodeLength));

        if (!StorageUnitPolicy.IsValidUnitCodeFormat(normalized, _unitPolicySettings.MaxUnitCodeLength))
            throw AppException.FromError(ManagerErrors.UnitInvalidCodeFormat);

        return normalized;
    }

    private string? ValidateOptionalLabel(string? rawValue, string fieldLabel)
    {
        if (rawValue is null)
            return null;

        var trimmed = rawValue.Trim();
        if (trimmed.Length == 0)
            return null;

        if (trimmed.Length > _unitPolicySettings.MaxLabelLength)
            throw AppException.FromError(ManagerErrors.UnitFieldTooLong(fieldLabel, _unitPolicySettings.MaxLabelLength));

        return trimmed;
    }

    private (string? CleanNotes, string? ImageUrl) ValidateNotesAndImage(string? rawNotes, string? rawImageUrl)
    {
        var (extractedNotes, embeddedImg) = ExtractNotesAndImageUrl(rawNotes);
        var cleanNotes = string.IsNullOrWhiteSpace(extractedNotes) ? null : extractedNotes.Trim();
        if (cleanNotes is not null && cleanNotes.Length > _unitPolicySettings.MaxNotesLength)
            throw AppException.FromError(ManagerErrors.UnitFieldTooLong("Ghi chú (Notes)", _unitPolicySettings.MaxNotesLength));

        var candidateImg = !string.IsNullOrWhiteSpace(rawImageUrl)
            ? rawImageUrl.Trim()
            : (!string.IsNullOrWhiteSpace(embeddedImg) ? embeddedImg.Trim() : null);

        if (candidateImg is not null && !StorageUnitPolicy.IsValidImageUrl(candidateImg, _unitPolicySettings.MaxImageUrlLength))
            throw AppException.FromError(ManagerErrors.UnitInvalidImageUrl);

        return (cleanNotes, candidateImg);
    }

    private decimal ValidateDimensionsAndComputeArea(decimal lengthM, decimal widthM, decimal heightM, decimal? requestedAreaM2)
    {
        if (lengthM < _unitPolicySettings.MinDimensionMeters || lengthM > _unitPolicySettings.MaxDimensionMeters)
            throw AppException.FromError(ManagerErrors.UnitInvalidDimensions(
                $"Chiều dài ô kho phải nằm trong khoảng {_unitPolicySettings.MinDimensionMeters:0.##}m đến {_unitPolicySettings.MaxDimensionMeters:0.##}m."));

        if (widthM < _unitPolicySettings.MinDimensionMeters || widthM > _unitPolicySettings.MaxDimensionMeters)
            throw AppException.FromError(ManagerErrors.UnitInvalidDimensions(
                $"Chiều rộng ô kho phải nằm trong khoảng {_unitPolicySettings.MinDimensionMeters:0.##}m đến {_unitPolicySettings.MaxDimensionMeters:0.##}m."));

        if (heightM < _unitPolicySettings.MinHeightMeters || heightM > _unitPolicySettings.MaxHeightMeters)
            throw AppException.FromError(ManagerErrors.UnitInvalidDimensions(
                $"Chiều cao trần ô kho phải nằm trong khoảng {_unitPolicySettings.MinHeightMeters:0.##}m đến {_unitPolicySettings.MaxHeightMeters:0.##}m."));

        var computedArea = Math.Round(lengthM * widthM, 2);
        if (requestedAreaM2.HasValue)
        {
            if (requestedAreaM2.Value <= 0m)
                throw AppException.FromError(ManagerErrors.UnitInvalidDimensions("Diện tích ô kho phải lớn hơn 0 m²."));

            if (Math.Abs(requestedAreaM2.Value - computedArea) > _unitPolicySettings.AreaConsistencyToleranceM2)
                throw AppException.FromError(ManagerErrors.UnitInvalidDimensions(
                    $"Diện tích ({requestedAreaM2.Value:0.##} m²) không khớp với Dài × Rộng ({computedArea:0.##} m²)."));
        }

        return computedArea;
    }

    private async Task<(decimal BasePricePerSqm, decimal CategorySurcharge)> ResolveUnitPricingComponentsAsync(
        string categoryName,
        CancellationToken cancellationToken,
        decimal? existingBasePricePerSqm = null,
        decimal? existingCategorySurcharge = null)
    {
        var basePricePerSqm = existingBasePricePerSqm is > 0m
            ? existingBasePricePerSqm.Value
            : _pricingDefaultsSettings.DefaultPricePerSquareMeter;

        var pricingConfig = await _dbContext.PricingConfigs
            .AsNoTracking()
            .OrderBy(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (pricingConfig is { PricePerSquareMeter: > 0m })
            basePricePerSqm = pricingConfig.PricePerSquareMeter;

        var categorySurcharge = existingCategorySurcharge ?? 0m;
        var matchedCat = await _dbContext.StorageCategories
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Name.ToLower() == categoryName.ToLower(), cancellationToken);
        if (matchedCat is not null)
            categorySurcharge = matchedCat.SurchargeAmount;

        return (basePricePerSqm, categorySurcharge);
    }

    private decimal ResolveAndValidateMonthlyRate(
        decimal? explicitRate,
        decimal areaM2,
        decimal basePricePerSqm,
        decimal categorySurcharge)
    {
        if (explicitRate.HasValue)
        {
            if (explicitRate.Value <= 0m || explicitRate.Value > _unitPolicySettings.MaxMonthlyRate)
                throw AppException.FromError(ManagerErrors.UnitInvalidMonthlyRate(_unitPolicySettings.MaxMonthlyRate));
            return explicitRate.Value;
        }

        return areaM2 * basePricePerSqm + categorySurcharge;
    }

    private async Task<bool> HasActiveOccupancyLockAsync(long unitId, CancellationToken cancellationToken)
    {
        var hasActiveAllocation = await _dbContext.UnitAllocations
            .AsNoTracking()
            .AnyAsync(ua => ua.StorageUnitId == unitId && ua.Status == AllocationStatusConstants.Active, cancellationToken);
        if (hasActiveAllocation)
            return true;

        return await _dbContext.UnitTransferRequests
            .AsNoTracking()
            .AnyAsync(tr =>
                tr.ToUnitId == unitId &&
                (tr.Status == TransferRequestStatusConstants.PendingPayment ||
                 tr.Status == TransferRequestStatusConstants.Paid ||
                 tr.Status == TransferRequestStatusConstants.Approved ||
                 tr.Status == TransferRequestStatusConstants.MovedOutInTransit),
                cancellationToken);
    }

    private void ValidateMapPositionBounds(ManagerUnitMapPositionDto pos, string unitCode)
    {
        if (pos.X < 0m || pos.X > _unitPolicySettings.MaxMapCoordinate ||
            pos.Y < 0m || pos.Y > _unitPolicySettings.MaxMapCoordinate)
        {
            throw AppException.FromError(ManagerErrors.MapLayoutInvalidPosition(
                $"Tọa độ (X={pos.X}, Y={pos.Y}) của ô kho {unitCode} phải nằm trong khoảng [0, {_unitPolicySettings.MaxMapCoordinate:0.##}]."));
        }

        if (pos.Width <= 0m || pos.Width > _unitPolicySettings.MaxMapUnitDimension ||
            pos.Height <= 0m || pos.Height > _unitPolicySettings.MaxMapUnitDimension)
        {
            throw AppException.FromError(ManagerErrors.MapLayoutInvalidPosition(
                $"Kích thước hiển thị trên mặt bằng của ô kho {unitCode} phải lớn hơn 0 và không vượt quá {_unitPolicySettings.MaxMapUnitDimension:0.##}."));
        }

        if (pos.RotationDegrees < StorageUnitValidationConstants.MinRotationDegrees ||
            pos.RotationDegrees >= StorageUnitValidationConstants.MaxRotationDegreesExclusive)
        {
            throw AppException.FromError(ManagerErrors.MapLayoutInvalidPosition(
                $"Góc xoay của ô kho {unitCode} phải nằm trong khoảng [0, 360) độ."));
        }
    }

    private static string ValidateAndNormalizeMetadataJson(string? rawMetadata)
    {
        if (string.IsNullOrWhiteSpace(rawMetadata))
            return ManagerConstants.DefaultMapMetadata;

        var trimmed = rawMetadata.Trim();
        try
        {
            using var _ = JsonDocument.Parse(trimmed);
            return trimmed;
        }
        catch (JsonException)
        {
            throw AppException.FromError(ManagerErrors.MapLayoutInvalidMetadata);
        }
    }

    private static void AddFinalRect(
        Dictionary<long, List<(long UnitId, string UnitCode, decimal X, decimal Y, decimal W, decimal H)>> map,
        long areaId,
        (long UnitId, string UnitCode, decimal X, decimal Y, decimal W, decimal H) rect)
    {
        if (!map.TryGetValue(areaId, out var list))
        {
            list = [];
            map[areaId] = list;
        }
        list.Add(rect);
    }

    private static ManagerStorageUnitDto MapToManagerUnitDto(StorageUnit unit, UnitType unitType, string? areaName)
    {
        var (cleanNotes, embeddedImg) = ExtractNotesAndImageUrl(unit.Notes);
        var finalCleanNotes = string.IsNullOrWhiteSpace(cleanNotes) ? null : cleanNotes;
        var finalImg = !string.IsNullOrWhiteSpace(unit.ImageUrl) ? unit.ImageUrl : embeddedImg;
        var len = unit.CustomLengthM ?? unitType.LengthM;
        var wid = unit.CustomWidthM ?? unitType.WidthM;
        var hei = unit.CustomHeightM ?? unitType.HeightM;
        var area = unit.CustomAreaM2 ?? Math.Round(len * wid, 2);
        var category = !string.IsNullOrWhiteSpace(unit.StorageCategory) ? unit.StorageCategory : unitType.Name;

        return new ManagerStorageUnitDto
        {
            Id = unit.Id,
            FacilityId = unit.FacilityId,
            UnitCode = unit.UnitCode,
            UnitTypeId = unit.UnitTypeId,
            UnitTypeCode = unitType.Code,
            UnitTypeName = category,
            WidthM = wid,
            LengthM = len,
            HeightM = hei,
            AreaM2 = area,
            VolumeM3 = area * hei,
            CustomWidthM = unit.CustomWidthM,
            CustomLengthM = unit.CustomLengthM,
            CustomHeightM = unit.CustomHeightM,
            CustomAreaM2 = unit.CustomAreaM2,
            StorageCategory = category,
            CategoryName = category,
            CustomMonthlyRate = unit.CustomMonthlyRate,
            BasePricePerSqm = unit.BasePricePerSqm,
            CategorySurcharge = unit.CategorySurcharge,
            AreaId = unit.AreaId,
            AreaName = areaName,
            FloorLabel = unit.FloorLabel,
            ZoneLabel = unit.ZoneLabel,
            PhysicalStatus = unit.PhysicalStatus,
            IsListed = unit.IsListed,
            Notes = finalCleanNotes,
            ImageUrl = finalImg,
            CreatedAt = unit.CreatedAt,
            UpdatedAt = unit.UpdatedAt
        };
    }

    private static (string? CleanNotes, string? ImageUrl) ExtractNotesAndImageUrl(string? rawNotes)
    {
        if (string.IsNullOrWhiteSpace(rawNotes))
        {
            return (rawNotes, null);
        }

        var match = System.Text.RegularExpressions.Regex.Match(rawNotes, @"\[IMG:([^\]]+)\]");
        if (match.Success)
        {
            var imageUrl = match.Groups[1].Value.Trim();
            var cleanNotes = System.Text.RegularExpressions.Regex.Replace(rawNotes, @"\[IMG:[^\]]+\]\s*", string.Empty).Trim();
            return (cleanNotes, imageUrl);
        }

        return (rawNotes, null);
    }

    public async Task ValidateFacilityAccessAsync(

        long facilityId,

        long currentUserId,

        bool isSystemAdmin,

        CancellationToken cancellationToken = default)

    {

        await EnsureFacilityAccessAsync(facilityId, currentUserId, isSystemAdmin, cancellationToken);

    }
}
