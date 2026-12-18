using Microsoft.EntityFrameworkCore;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Customer.Facilities;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Common;
using ThreeKnightStorage.Infrastructure.Persistence;

namespace ThreeKnightStorage.Infrastructure.Services;

public sealed class CustomerCatalogService(ThreeKnightStorageDbContext db) : ICustomerCatalogService
{
    public async Task<IReadOnlyList<FacilitySummaryDto>> GetFacilitiesAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;

        var facilities = await db.Facilities
            .AsNoTracking()
            .Where(f => f.Status == FacilityStatusConstants.Active)
            .OrderBy(f => f.Name)
            .ToListAsync(ct);

        return await BuildFacilitySummariesAsync(facilities, now, ct);
    }

    public async Task<PagedResult<FacilitySummaryDto>> GetFacilitiesPagedAsync(
        string? city = null,
        string? search = null,
        int page = PaginationConstants.DefaultPageNumber,
        int pageSize = PaginationConstants.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        page = Math.Max(PaginationConstants.DefaultPageNumber, page);
        pageSize = Math.Clamp(pageSize, PaginationConstants.MinPageSize, PaginationConstants.MaxPageSize);
        var now = DateTimeOffset.UtcNow;

        var query = db.Facilities
            .AsNoTracking()
            .Where(f => f.Status == FacilityStatusConstants.Active);

        if (!string.IsNullOrWhiteSpace(city))
        {
            var normalizedCity = city.Trim().ToLowerInvariant();
            query = query.Where(f => f.City.ToLower().Contains(normalizedCity));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(f =>
                f.Name.ToLower().Contains(term) ||
                f.AddressLine.ToLower().Contains(term) ||
                f.Code.ToLower().Contains(term) ||
                f.City.ToLower().Contains(term));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var facilities = await query
            .OrderBy(f => f.Name)
            .ThenBy(f => f.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var items = await BuildFacilitySummariesAsync(facilities, now, cancellationToken);
        return new PagedResult<FacilitySummaryDto>(items, totalCount, page, pageSize);
    }

    private async Task<IReadOnlyList<FacilitySummaryDto>> BuildFacilitySummariesAsync(
        List<Facility> facilities,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (facilities.Count == 0)
            return Array.Empty<FacilitySummaryDto>();

        var facilityIds = facilities.Select(f => f.Id).ToList();
        var unitRows = await ListedUnits()
            .Where(u => facilityIds.Contains(u.FacilityId))
            .Select(u => new
            {
                u.FacilityId,
                u.UnitTypeId,
                u.PhysicalStatus,
                IsBlocked = u.UnitAllocations.Any(a =>
                    a.Status == AllocationStatusConstants.Active &&
                    (a.AgreementId != null ||
                     (a.Reservation != null && (
                         a.Reservation.Status == ReservationStatusConstants.Confirmed ||
                         a.Reservation.Status == ReservationStatusConstants.Converted ||
                         ((a.Reservation.Status == ReservationStatusConstants.Pending ||
                           a.Reservation.Status == ReservationStatusConstants.AwaitingDeposit) &&
                          a.Reservation.HoldUntil > now))))),
                HasExpiredPendingHold = u.UnitAllocations.Any(a =>
                    a.Status == AllocationStatusConstants.Active &&
                    a.ReservationId != null &&
                    (a.Reservation!.Status == ReservationStatusConstants.Pending ||
                     a.Reservation.Status == ReservationStatusConstants.AwaitingDeposit) &&
                    a.Reservation.HoldUntil <= now)
            })
            .ToListAsync(ct);

        var facilityTodayById = facilities.ToDictionary(f => f.Id, f => GetBusinessDate(f.Timezone, now));
        var minToday = facilityTodayById.Values.Min();
        var maxToday = facilityTodayById.Values.Max();
        var activeRates = await db.FacilityRates
            .AsNoTracking()
            .Where(r => facilityIds.Contains(r.FacilityId) && r.ValidFrom <= maxToday && (r.ValidTo == null || r.ValidTo > minToday))
            .Select(r => new { r.FacilityId, r.UnitTypeId, r.ValidFrom, r.ValidTo, r.MonthlyRate })
            .ToListAsync(ct);

        var validRates = activeRates
            .Where(r =>
            {
                var facilityToday = facilityTodayById[r.FacilityId];
                return r.ValidFrom <= facilityToday && (r.ValidTo == null || r.ValidTo > facilityToday);
            })
            .ToList();

        var rates = validRates
            .GroupBy(r => r.FacilityId)
            .ToDictionary(g => g.Key, g => (decimal?)g.Min(r => r.MonthlyRate));

        var pricedFacilityUnitTypes = validRates
            .Select(r => (r.FacilityId, r.UnitTypeId))
            .ToHashSet();

        return facilities.Select(f => new FacilitySummaryDto
        {
            Id = f.Id,
            Code = f.Code,
            Name = f.Name,
            Address = f.AddressLine,
            City = f.City,
            Timezone = string.IsNullOrWhiteSpace(f.Timezone) ? TimezoneConstants.DefaultVietnam : f.Timezone,
            Latitude = f.Latitude,
            Longitude = f.Longitude,
            OpeningTime = f.OpeningTime,
            ClosingTime = f.ClosingTime,
            MinMonthlyRate = rates.GetValueOrDefault(f.Id),
            AvailableUnitCount = unitRows.Count(u => u.FacilityId == f.Id && !u.IsBlocked &&
                pricedFacilityUnitTypes.Contains((u.FacilityId, u.UnitTypeId)) &&
                (u.PhysicalStatus == StorageUnitStatusConstants.Available ||
                 (u.PhysicalStatus == StorageUnitStatusConstants.Reserved && u.HasExpiredPendingHold)))
        }).ToList();
    }

    public async Task<FacilityDetailDto?> GetFacilityAsync(long id, CancellationToken ct = default)
    {
        var f = await db.Facilities
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id && x.Status == FacilityStatusConstants.Active, ct);

        if (f is null) return null;

        var now = DateTimeOffset.UtcNow;
        var today = GetBusinessDate(f.Timezone, now);

        var units = await ListedUnits()
            .Where(u => u.FacilityId == id)
            .Select(u => new
            {
                u.UnitTypeId,
                u.PhysicalStatus,
                u.UnitType,
                IsBlocked = u.UnitAllocations.Any(a =>
                    a.Status == AllocationStatusConstants.Active &&
                    (a.AgreementId != null ||
                     (a.Reservation != null && (
                         a.Reservation.Status == ReservationStatusConstants.Confirmed ||
                         a.Reservation.Status == ReservationStatusConstants.Converted ||
                         ((a.Reservation.Status == ReservationStatusConstants.Pending ||
                           a.Reservation.Status == ReservationStatusConstants.AwaitingDeposit) &&
                          a.Reservation.HoldUntil > now))))),
                HasExpiredPendingHold = u.UnitAllocations.Any(a =>
                    a.Status == AllocationStatusConstants.Active &&
                    a.ReservationId != null &&
                    (a.Reservation!.Status == ReservationStatusConstants.Pending ||
                     a.Reservation.Status == ReservationStatusConstants.AwaitingDeposit) &&
                    a.Reservation.HoldUntil <= now)
            })
            .ToListAsync(ct);

        var rates = await ActiveRates(id, today)
            .OrderByDescending(r => r.ValidFrom)
            .ToListAsync(ct);

        var types = units
            .GroupBy(x => x.UnitTypeId)
            .Select(g =>
            {
                var t = g.First().UnitType;
                var activeRate = rates.FirstOrDefault(r => r.UnitTypeId == t.Id);
                var availableCount = g.Count(x => !x.IsBlocked &&
                    (x.PhysicalStatus == StorageUnitStatusConstants.Available ||
                     (x.PhysicalStatus == StorageUnitStatusConstants.Reserved && x.HasExpiredPendingHold)));

                return new UnitTypeAvailabilityDto
                {
                    UnitTypeId = t.Id,
                    Code = t.Code,
                    Name = t.Name,
                    WidthM = t.WidthM,
                    LengthM = t.LengthM,
                    HeightM = t.HeightM,
                    AreaM2 = t.AreaM2,
                    VolumeM3 = t.VolumeM3,
                    MonthlyRate = activeRate?.MonthlyRate,
                    DepositAmount = activeRate?.DepositAmount,
                    BookingFee = activeRate?.BookingFee,
                    AvailableUnitCount = availableCount
                };
            })
            .ToList();

        return new FacilityDetailDto
        {
            Id = f.Id,
            Code = f.Code,
            Name = f.Name,
            Address = f.AddressLine,
            City = f.City,
            Latitude = f.Latitude,
            Longitude = f.Longitude,
            OpeningTime = f.OpeningTime,
            ClosingTime = f.ClosingTime,
            Description = null,
            Amenities = new List<string>(),
            UnitTypes = types
        };
    }

    public async Task<IReadOnlyList<UnitTypeDto>> GetUnitTypesAsync(CancellationToken ct = default)
    {
        return await db.UnitTypes
            .AsNoTracking()
            .Where(t => t.IsActive)
            .OrderBy(t => t.Name)
            .Select(t => new UnitTypeDto
            {
                Id = t.Id,
                Code = t.Code,
                Name = t.Name,
                WidthM = t.WidthM,
                LengthM = t.LengthM,
                HeightM = t.HeightM,
                AreaM2 = t.AreaM2,
                VolumeM3 = t.VolumeM3,
                MaxWeightKg = t.MaxWeightKg,
                ClimateControlled = t.ClimateControlled,
                Description = t.Description
            })
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<AvailableUnitDto>> GetAvailableUnitsAsync(
        long? facilityId,
        long? unitTypeId,
        long? facilityAreaId,
        CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var facility = facilityId.HasValue
            ? await db.Facilities.AsNoTracking().FirstOrDefaultAsync(f => f.Id == facilityId.Value, ct)
            : null;
        var today = GetBusinessDate(facility?.Timezone, now);

        var rates = await db.FacilityRates
            .AsNoTracking()
            .Where(r =>
                (!facilityId.HasValue || r.FacilityId == facilityId) &&
                (!unitTypeId.HasValue || r.UnitTypeId == unitTypeId) &&
                r.ValidFrom <= today &&
                (r.ValidTo == null || r.ValidTo > today))
            .OrderByDescending(r => r.ValidFrom)
            .ToListAsync(ct);

        var units = await ListedUnits()
            .Where(u =>
                (!facilityId.HasValue || u.FacilityId == facilityId) &&
                (!unitTypeId.HasValue || u.UnitTypeId == unitTypeId) &&
                (!facilityAreaId.HasValue || u.AreaId == facilityAreaId) &&
                !u.UnitAllocations.Any(a =>
                    a.Status == AllocationStatusConstants.Active &&
                    (a.AgreementId != null ||
                     (a.Reservation != null && (
                         a.Reservation.Status == ReservationStatusConstants.Confirmed ||
                         a.Reservation.Status == ReservationStatusConstants.Converted ||
                         ((a.Reservation.Status == ReservationStatusConstants.Pending ||
                           a.Reservation.Status == ReservationStatusConstants.AwaitingDeposit) &&
                          a.Reservation.HoldUntil > now))))) &&
                (u.PhysicalStatus == StorageUnitStatusConstants.Available ||
                 (u.PhysicalStatus == StorageUnitStatusConstants.Reserved && u.UnitAllocations.Any(a =>
                     a.Status == AllocationStatusConstants.Active &&
                     a.ReservationId != null &&
                     (a.Reservation!.Status == ReservationStatusConstants.Pending ||
                      a.Reservation.Status == ReservationStatusConstants.AwaitingDeposit) &&
                     a.Reservation.HoldUntil <= now))))
            .Select(u => new BookableUnitRow(
                u.Id,
                u.FacilityId,
                u.UnitTypeId,
                u.AreaId,
                u.UnitCode,
                u.FloorLabel,
                u.ZoneLabel,
                u.CustomLengthM,
                u.CustomWidthM,
                u.CustomHeightM,
                u.CustomAreaM2,
                u.StorageCategory,
                u.CustomMonthlyRate,
                u.ImageUrl,
                u.UnitType,
                u.UnitMapPosition))
            .ToListAsync(ct);

        return MapBookableUnits(units, rates, requirePublishedRate: false);
    }

    public async Task<IReadOnlyList<AvailableUnitDto>> GetAvailableUnitsAsync(
        long facilityId,
        long? unitTypeId,
        long? areaId,
        DateOnly? startDate,
        int durationMonths = 1,
        CancellationToken cancellationToken = default)
    {
        if (durationMonths is < 1 or > 12)
            throw AppException.FromError(ReservationErrors.InvalidDuration(1, 12));

        var facility = await db.Facilities
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == facilityId && f.Status == FacilityStatusConstants.Active, cancellationToken)
            ?? throw AppException.FromError(CatalogErrors.FacilityNotFound);

        var now = DateTimeOffset.UtcNow;
        var today = GetBusinessDate(facility.Timezone, now);

        if (startDate.HasValue && startDate.Value < today)
            throw AppException.FromError(ReservationErrors.StartDateInPast);

        var targetStart = startDate ?? today;
        var targetEnd = targetStart.AddMonths(durationMonths);

        var rates = await ActiveRates(facilityId, targetStart).ToListAsync(cancellationToken);

        var units = await ListedUnits()
            .Where(u =>
                u.FacilityId == facilityId &&
                (!unitTypeId.HasValue || u.UnitTypeId == unitTypeId.Value) &&
                (!areaId.HasValue || u.AreaId == areaId.Value) &&
                (u.PhysicalStatus == StorageUnitStatusConstants.Available ||
                 (u.PhysicalStatus == StorageUnitStatusConstants.Reserved &&
                  u.UnitAllocations.Any(a => a.Status == AllocationStatusConstants.Active))) &&
                !u.UnitAllocations.Any(a =>
                    a.Status == AllocationStatusConstants.Active &&
                    a.AllocationStartDate < targetEnd &&
                    a.AllocationEndDate > targetStart &&
                    (a.AgreementId != null ||
                     (a.Reservation != null && (
                         a.Reservation.Status == ReservationStatusConstants.Confirmed ||
                         a.Reservation.Status == ReservationStatusConstants.Converted ||
                         ((a.Reservation.Status == ReservationStatusConstants.Pending ||
                           a.Reservation.Status == ReservationStatusConstants.AwaitingDeposit) &&
                          a.Reservation.HoldUntil > now))))))
            .OrderBy(u => u.FloorLabel)
            .ThenBy(u => u.ZoneLabel)
            .ThenBy(u => u.UnitCode)
            .Select(u => new BookableUnitRow(
                u.Id,
                u.FacilityId,
                u.UnitTypeId,
                u.AreaId,
                u.UnitCode,
                u.FloorLabel,
                u.ZoneLabel,
                u.CustomLengthM,
                u.CustomWidthM,
                u.CustomHeightM,
                u.CustomAreaM2,
                u.StorageCategory,
                u.CustomMonthlyRate,
                u.ImageUrl,
                u.UnitType,
                u.UnitMapPosition))
            .ToListAsync(cancellationToken);

        return MapBookableUnits(units, rates, requirePublishedRate: true);
    }


    public async Task<PricingCalculationDto> CalculatePricingAsync(
        CalculatePricingRequest request,
        CancellationToken ct = default)
    {
        if (request.DurationMonths is < 1 or > 12)
        {
            throw AppException.FromError(CatalogErrors.InvalidPricingRequest);
        }

        var facility = await db.Facilities
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == request.FacilityId && f.Status == FacilityStatusConstants.Active, ct);

        if (facility is null)
        {
            throw AppException.FromError(CatalogErrors.InvalidPricingRequest);
        }

        var now = DateTimeOffset.UtcNow;
        var today = GetBusinessDate(facility.Timezone, now);

        var rate = await ActiveRates(request.FacilityId, today)
            .Where(r => r.UnitTypeId == request.UnitTypeId)
            .OrderByDescending(r => r.ValidFrom)
            .FirstOrDefaultAsync(ct);

        if (rate is null)
        {
            throw AppException.FromError(CatalogErrors.InvalidPricingRequest);
        }

        var rent = Math.Round(rate.MonthlyRate * request.DurationMonths, 0, MidpointRounding.AwayFromZero);
        var discount = 0m;
        Promotion? promotion = null;

        if (!string.IsNullOrWhiteSpace(request.VoucherCode))
        {
            var normalizedVoucher = request.VoucherCode.Trim().ToUpperInvariant();
            promotion = await db.Promotions
                .Include(p => p.PromotionRules)
                .AsNoTracking()
                .FirstOrDefaultAsync(p =>
                    p.Code.ToUpper() == normalizedVoucher &&
                    p.IsActive &&
                    p.ValidFrom <= now &&
                    p.ValidTo >= now, ct);

            if (promotion is null)
            {
                throw AppException.FromError(CatalogErrors.InvalidVoucher);
            }

            // Quota limit check
            if (promotion.UsageLimit.HasValue)
            {
                var usedCount = await db.PromotionRedemptions
                    .CountAsync(pr => pr.PromotionId == promotion.Id && pr.Status != PromotionRedemptionStatusConstants.Released, ct);

                if (usedCount >= promotion.UsageLimit.Value)
                {
                    throw AppException.FromError(CatalogErrors.InvalidVoucher);
                }
            }

            // Scope checks: Facility, UnitType, MinDuration
            var hasMismatchedFacility = promotion.PromotionRules.Any(r =>
                r.RuleType.Contains(PromotionRuleTypeConstants.Facility, StringComparison.OrdinalIgnoreCase) &&
                long.TryParse(r.RuleValue, out var targetFid) &&
                targetFid != request.FacilityId);

            var hasMismatchedUnitType = promotion.PromotionRules.Any(r =>
                r.RuleType.Contains(PromotionRuleTypeConstants.UnitType, StringComparison.OrdinalIgnoreCase) &&
                long.TryParse(r.RuleValue, out var targetUtid) &&
                targetUtid != request.UnitTypeId);

            var hasMismatchedDuration = promotion.PromotionRules.Any(r =>
                r.RuleType.Contains(PromotionRuleTypeConstants.Month, StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(r.RuleValue, out var minimum) &&
                request.DurationMonths < minimum);

            if (hasMismatchedFacility || hasMismatchedUnitType || hasMismatchedDuration)
            {
                throw AppException.FromError(CatalogErrors.InvalidVoucher);
            }

            discount = promotion.DiscountType == PromotionDiscountTypeConstants.Percentage
                ? Math.Round(rent * promotion.DiscountValue / 100m, 0, MidpointRounding.AwayFromZero)
                : promotion.DiscountValue;

            if (promotion.MaxDiscountAmount.HasValue)
            {
                discount = Math.Min(discount, promotion.MaxDiscountAmount.Value);
            }

            discount = Math.Min(discount, rent);
        }

        var feeRules = await db.FeeRules
            .AsNoTracking()
            .Where(x =>
                x.IsActive &&
                (x.FacilityId == null || x.FacilityId == request.FacilityId) &&
                x.ValidFrom <= today &&
                (x.ValidTo == null || x.ValidTo > today))
            .ToListAsync(ct);

        var bookingFee = rate.BookingFee;

        // Accounting standard: VAT Tax applies to rental fee after discount (+ booking fee if applicable).
        // Security deposit is a refundable deposit, NOT subject to VAT.
        var taxable = Math.Max(0m, rent - discount) + bookingFee;

        var taxRate = feeRules
            .Where(x => x.FeeType.Contains(FeeRuleTypeConstants.Tax, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.FacilityId.HasValue)
            .Select(x => x.RatePercent ?? 0m)
            .FirstOrDefault();

        var tax = Math.Round(taxable * taxRate / 100m, 0, MidpointRounding.AwayFromZero);
        var securityDeposit = rate.DepositAmount;
        var total = Math.Round(rent - discount + bookingFee + securityDeposit + tax, 0, MidpointRounding.AwayFromZero);

        return new PricingCalculationDto
        {
            BaseMonthlyRate = rate.MonthlyRate,
            DurationMonths = request.DurationMonths,
            RentAmount = rent,
            SecurityDeposit = securityDeposit,
            BookingFee = bookingFee,
            DiscountAmount = discount,
            TaxAmount = tax,
            TotalAmount = total,
            AppliedVoucherCode = promotion?.Code
        };
    }


    private static DateOnly GetBusinessDate(string? timezone, DateTimeOffset utcNow)
    {
        var tz = TimeZoneHelper.ResolveTimeZone(timezone);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, tz).DateTime);
    }

    private IQueryable<StorageUnit> ListedUnits()
    {
        return db.StorageUnits
            .AsNoTracking()
            .Where(u => u.IsListed && u.Facility.Status == FacilityStatusConstants.Active && u.UnitType.IsActive);
    }

    private IQueryable<FacilityRate> ActiveRates(long facilityId, DateOnly today)
    {
        return db.FacilityRates
            .AsNoTracking()
            .Where(r => r.FacilityId == facilityId && r.ValidFrom <= today && (r.ValidTo == null || r.ValidTo > today))
            .OrderByDescending(r => r.ValidFrom);
    }

    private static IReadOnlyList<AvailableUnitDto> MapBookableUnits(
        IEnumerable<BookableUnitRow> units,
        IEnumerable<FacilityRate> rates,
        bool requirePublishedRate)
    {
        // PricingEngine and CreateReservationAsync both require an active FacilityRate for (FacilityId, UnitTypeId).
        var publishedRates = rates
            .GroupBy(r => (r.FacilityId, r.UnitTypeId))
            .ToDictionary(g => g.Key, g => g.First().MonthlyRate);

        var result = new List<AvailableUnitDto>();
        foreach (var u in units)
        {
            var hasPublishedRate = publishedRates.TryGetValue((u.FacilityId, u.UnitTypeId), out var publishedRate);
            if (requirePublishedRate && !hasPublishedRate)
                continue;

            var monthlyRate = (u.CustomMonthlyRate.HasValue && u.CustomMonthlyRate.Value > 0)
                ? u.CustomMonthlyRate.Value
                : (hasPublishedRate ? publishedRate : 0m);

            if (requirePublishedRate && monthlyRate <= 0)
                continue;

            var len = u.CustomLengthM ?? u.UnitType?.LengthM;
            var wid = u.CustomWidthM ?? u.UnitType?.WidthM;
            var hei = u.CustomHeightM ?? u.UnitType?.HeightM;
            var area = u.CustomAreaM2 ?? (u.CustomLengthM.HasValue && u.CustomWidthM.HasValue ? u.CustomLengthM.Value * u.CustomWidthM.Value : u.UnitType?.AreaM2);
            var catName = !string.IsNullOrWhiteSpace(u.StorageCategory) ? u.StorageCategory : u.UnitType?.Name;

            result.Add(new AvailableUnitDto
            {
                Id = u.Id,
                FacilityId = u.FacilityId,
                UnitTypeId = u.UnitTypeId,
                FacilityAreaId = u.AreaId,
                UnitCode = u.UnitCode,
                FloorLabel = u.FloorLabel,
                ZoneLabel = u.ZoneLabel,
                CategoryName = catName,
                StorageCategory = catName,
                Length = len,
                Width = wid,
                Height = hei,
                Area = area,
                AreaM2 = area,
                MonthlyRate = monthlyRate,
                CustomMonthlyRate = u.CustomMonthlyRate,
                ImageUrl = u.ImageUrl,
                MapPosition = u.UnitMapPosition is { } pos
                    ? new UnitMapPositionDto(pos.X, pos.Y, pos.Width, pos.Height)
                    : null
            });
        }

        return result;
    }

    public Task<FacilityShiftCoverageDto> GetFacilityShiftCoverageAsync(
        long facilityId,
        DateOnly? date = null,
        CancellationToken cancellationToken = default) =>
        FacilityShiftCoverageQuery.EvaluateAsync(
            db,
            facilityId,
            date,
            DateTimeOffset.UtcNow,
            RentalDefaults.DefaultTimezone,
            cancellationToken);

    public async Task<IReadOnlyList<CustomerAvailablePromotionDto>> GetAvailablePromotionsAsync(
        long? customerId = null,
        long? facilityId = null,
        long? unitTypeId = null,
        int? durationMonths = null,
        bool includeAll = false,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;

        var query = db.Promotions
            .AsNoTracking()
            .Include(p => p.PromotionRules)
            .Where(p => p.IsActive);

        if (!includeAll)
        {
            query = query.Where(p => p.ValidTo >= now);
        }

        var promotions = await query
            .OrderByDescending(p => p.DiscountValue)
            .ThenBy(p => p.ValidTo)
            .ToListAsync(cancellationToken);

        if (promotions.Count == 0)
            return Array.Empty<CustomerAvailablePromotionDto>();

        // Filter out personal DOWNGRADE-* vouchers belonging to other customers
        var downgradePromos = promotions
            .Where(p => p.Code.StartsWith(TransferConstants.DowngradePromoPrefix, StringComparison.OrdinalIgnoreCase))
            .ToList();

        HashSet<string>? ownedDowngradeCodes = null;
        if (downgradePromos.Count > 0 && customerId.HasValue)
        {
            var customerNotifTexts = await db.Notifications
                .AsNoTracking()
                .Where(n => n.UserId == customerId.Value)
                .Select(n => new { n.Subject, n.Payload })
                .ToListAsync(cancellationToken);

            ownedDowngradeCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dp in downgradePromos)
            {
                if (customerNotifTexts.Any(n =>
                    (!string.IsNullOrEmpty(n.Subject) && n.Subject.Contains(dp.Code, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(n.Payload) && n.Payload.Contains(dp.Code, StringComparison.OrdinalIgnoreCase))))
                {
                    ownedDowngradeCodes.Add(dp.Code);
                }
            }
        }

        promotions = promotions
            .Where(p => !p.Code.StartsWith(TransferConstants.DowngradePromoPrefix, StringComparison.OrdinalIgnoreCase)
                        || (ownedDowngradeCodes != null && ownedDowngradeCodes.Contains(p.Code)))
            .ToList();

        if (promotions.Count == 0)
            return Array.Empty<CustomerAvailablePromotionDto>();

        var promoIds = promotions.Select(p => p.Id).ToList();

        var activeRedemptions = await db.PromotionRedemptions
            .AsNoTracking()
            .Where(pr => promoIds.Contains(pr.PromotionId) && pr.Status != PromotionRedemptionStatusConstants.Released)
            .Select(pr => new { pr.PromotionId, pr.CustomerId })
            .ToListAsync(cancellationToken);

        var totalUsedByPromo = activeRedemptions
            .GroupBy(x => x.PromotionId)
            .ToDictionary(g => g.Key, g => g.Count());

        var customerUsedByPromo = customerId.HasValue
            ? activeRedemptions
                .Where(x => x.CustomerId == customerId.Value)
                .GroupBy(x => x.PromotionId)
                .ToDictionary(g => g.Key, g => g.Count())
            : new Dictionary<long, int>();

        var facilityNames = await db.Facilities
            .AsNoTracking()
            .ToDictionaryAsync(f => f.Id, f => f.Name, cancellationToken);

        var unitTypeNames = await db.UnitTypes
            .AsNoTracking()
            .ToDictionaryAsync(ut => ut.Id, ut => ut.Name, cancellationToken);

        bool? customerHasHistory = null;
        if (customerId.HasValue && promotions.Any(p => p.PromotionRules.Any(r =>
                r.RuleType.Contains(PromotionRuleTypeConstants.NewCustomer, StringComparison.OrdinalIgnoreCase))))
        {
            customerHasHistory = await db.Reservations.AsNoTracking()
                .AnyAsync(r => r.CustomerId == customerId.Value &&
                               (r.Status == ReservationStatusConstants.Confirmed ||
                                r.Status == ReservationStatusConstants.Converted ||
                                r.Status == ReservationStatusConstants.Completed), cancellationToken)
                || await db.RentalAgreements.AsNoTracking()
                    .AnyAsync(a => a.CustomerId == customerId.Value, cancellationToken);
        }

        var result = new List<CustomerAvailablePromotionDto>(promotions.Count);

        foreach (var promo in promotions)
        {
            var usedCount = totalUsedByPromo.GetValueOrDefault(promo.Id, 0);
            int? remainingUses = promo.UsageLimit.HasValue
                ? Math.Max(0, promo.UsageLimit.Value - usedCount)
                : null;

            var custUsed = customerUsedByPromo.GetValueOrDefault(promo.Id, 0);
            int? custRemaining = promo.PerCustomerLimit.HasValue
                ? Math.Max(0, promo.PerCustomerLimit.Value - custUsed)
                : null;

            var isEligible = true;
            string? ineligibleReason = null;

            if (promo.ValidTo < now)
            {
                isEligible = false;
                ineligibleReason = "Mã giảm giá đã hết hạn";
            }
            else if (promo.ValidFrom > now)
            {
                isEligible = false;
                ineligibleReason = $"Áp dụng từ {promo.ValidFrom:dd/MM/yyyy}";
            }
            else if (remainingUses.HasValue && remainingUses.Value <= 0)
            {
                isEligible = false;
                ineligibleReason = "Mã đã hết lượt sử dụng";
            }
            else if (customerId.HasValue && custRemaining.HasValue && custRemaining.Value <= 0)
            {
                isEligible = false;
                ineligibleReason = $"Bạn đã dùng hết {promo.PerCustomerLimit} lượt cho phép";
            }

            var ruleDtos = new List<CustomerPromotionRuleDto>(promo.PromotionRules.Count);
            foreach (var rule in promo.PromotionRules)
            {
                var rt = rule.RuleType.Trim().ToLowerInvariant();
                var op = PricingEngine.NormalizeOperator(rule.Operator);
                var rv = rule.RuleValue?.Trim() ?? string.Empty;
                string? displayLabel = null;

                if (rt.Contains(PromotionRuleTypeConstants.Facility))
                {
                    var fLabel = long.TryParse(rv, out var fid) && facilityNames.TryGetValue(fid, out var fname)
                        ? fname
                        : $"#{rv}";
                    displayLabel = $"Cơ sở: {fLabel}";

                    if (isEligible && facilityId.HasValue && !PricingEngine.EvaluateIdRule(facilityId.Value, op, rv))
                    {
                        isEligible = false;
                        ineligibleReason = $"Chỉ áp dụng tại {fLabel}";
                    }
                }
                else if (rt.Contains(PromotionRuleTypeConstants.UnitType))
                {
                    var utLabel = long.TryParse(rv, out var utid) && unitTypeNames.TryGetValue(utid, out var utName)
                        ? utName
                        : $"#{rv}";
                    displayLabel = $"Loại kho: {utLabel}";

                    if (isEligible && unitTypeId.HasValue && !PricingEngine.EvaluateIdRule(unitTypeId.Value, op, rv))
                    {
                        isEligible = false;
                        ineligibleReason = $"Chỉ áp dụng cho {utLabel}";
                    }
                }
                else if (rt.Contains(PromotionRuleTypeConstants.Month))
                {
                    displayLabel = $"Thuê tối thiểu {rv} tháng";
                    var effectiveOp = rt.StartsWith("minimum", StringComparison.Ordinal) && op == PromotionOperatorConstants.Eq
                        ? PromotionOperatorConstants.Gte
                        : op;
                    if (isEligible && durationMonths.HasValue && !PricingEngine.EvaluateDecimalRule(durationMonths.Value, effectiveOp, rv))
                    {
                        isEligible = false;
                        ineligibleReason = $"Yêu cầu thuê tối thiểu {rv} tháng";
                    }
                }
                else if (rt.Contains(PromotionRuleTypeConstants.MinimumAmount))
                {
                    displayLabel = decimal.TryParse(rv, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var minAmt)
                        ? $"Đơn tối thiểu {minAmt:N0} đ"
                        : $"Đơn tối thiểu {rv} đ";
                }
                else if (rt.Contains(PromotionRuleTypeConstants.NewCustomer))
                {
                    var requireNew = !bool.TryParse(rv, out var flag) || flag;
                    displayLabel = requireNew ? "Dành cho khách hàng mới" : "Dành cho khách hàng thân thiết";
                    if (isEligible && customerHasHistory.HasValue)
                    {
                        if (requireNew && customerHasHistory.Value)
                        {
                            isEligible = false;
                            ineligibleReason = "Chỉ áp dụng cho khách hàng mới lần đầu thuê";
                        }
                        else if (!requireNew && !customerHasHistory.Value)
                        {
                            isEligible = false;
                            ineligibleReason = "Chỉ áp dụng cho khách hàng đã từng thuê";
                        }
                    }
                }

                ruleDtos.Add(new CustomerPromotionRuleDto(rule.RuleType, rule.Operator, rv, displayLabel));
            }

            result.Add(new CustomerAvailablePromotionDto(
                Id: promo.Id,
                Code: promo.Code,
                Name: promo.Name,
                Description: promo.Description,
                DiscountType: promo.DiscountType,
                DiscountValue: promo.DiscountValue,
                MaxDiscountAmount: promo.MaxDiscountAmount,
                ValidFrom: promo.ValidFrom,
                ValidTo: promo.ValidTo,
                UsageLimit: promo.UsageLimit,
                UsedCount: usedCount,
                RemainingUses: remainingUses,
                PerCustomerLimit: promo.PerCustomerLimit,
                CustomerUsedCount: custUsed,
                CustomerRemainingUses: custRemaining,
                IsEligible: isEligible,
                IneligibleReason: ineligibleReason,
                Rules: ruleDtos
            ));
        }

        return result
            .OrderByDescending(p => p.IsEligible)
            .ThenByDescending(p => p.DiscountValue)
            .ThenBy(p => p.ValidTo)
            .ToList();
    }

    private sealed record BookableUnitRow(
        long Id,
        long FacilityId,
        long UnitTypeId,
        long? AreaId,
        string UnitCode,
        string? FloorLabel,
        string? ZoneLabel,
        decimal? CustomLengthM,
        decimal? CustomWidthM,
        decimal? CustomHeightM,
        decimal? CustomAreaM2,
        string? StorageCategory,
        decimal? CustomMonthlyRate,
        string? ImageUrl,
        UnitType? UnitType,
        UnitMapPosition? UnitMapPosition);
}
