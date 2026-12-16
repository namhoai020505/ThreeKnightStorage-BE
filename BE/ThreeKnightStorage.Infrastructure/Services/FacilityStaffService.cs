using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Staff;
using ThreeKnightStorage.Domain.Common;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Domain.Policies;
using ThreeKnightStorage.Infrastructure.Persistence;

namespace ThreeKnightStorage.Infrastructure.Services;

public partial class FacilityStaffService : IFacilityStaffService
{
    private readonly ThreeKnightStorageDbContext _dbContext;
    private readonly PaymentSettings _paymentSettings;
    private readonly IRealtimeNotifier? _realtimeNotifier;
    private readonly IQrTokenService? _qrTokenService;
    private readonly IEmailService? _emailService;
    private readonly INotificationService? _notificationService;
    private readonly NotificationSettings _notificationSettings;
    private readonly ShiftSwapSettings _shiftSwapSettings;
    private readonly RentalSettings _rentalSettings;
    private readonly BrandingSettings _brandingSettings;
    private readonly InspectionPolicySettings _inspectionPolicySettings;

    public FacilityStaffService(
        ThreeKnightStorageDbContext dbContext,
        IOptions<PaymentSettings>? paymentOptions = null,
        IRealtimeNotifier? realtimeNotifier = null,
        IQrTokenService? qrTokenService = null,
        IEmailService? emailService = null,
        INotificationService? notificationService = null,
        IOptions<NotificationSettings>? notificationOptions = null,
        IOptions<ShiftSwapSettings>? shiftSwapOptions = null,
        IOptions<RentalSettings>? rentalOptions = null,
        IOptions<BrandingSettings>? brandingOptions = null,
        IOptions<InspectionPolicySettings>? inspectionPolicyOptions = null)
    {
        _dbContext = dbContext;
        _paymentSettings = paymentOptions?.Value ?? new PaymentSettings();
        _realtimeNotifier = realtimeNotifier;
        _qrTokenService = qrTokenService;
        _emailService = emailService;
        _notificationService = notificationService;
        _notificationSettings = notificationOptions?.Value ?? new NotificationSettings();
        _shiftSwapSettings = shiftSwapOptions?.Value ?? new ShiftSwapSettings();
        _rentalSettings = rentalOptions?.Value ?? new RentalSettings();
        _brandingSettings = brandingOptions?.Value ?? new BrandingSettings();
        _inspectionPolicySettings = inspectionPolicyOptions?.Value ?? new InspectionPolicySettings();
    }

    private async Task DispatchStaffUserNotificationOrFallbackAsync(
        long userId,
        string templateCode,
        bool settingEnabled,
        IReadOnlyDictionary<string, string?> tokens,
        object? data,
        string deduplicationKeyPrefix,
        string fallbackSubject,
        string fallbackBody,
        CancellationToken ct)
    {
        if (userId <= 0) return;

        if (_notificationService != null)
        {
            if (!settingEnabled) return;
            await _notificationService.DispatchToUsersAsync(
                new NotificationDispatchRequest(templateCode, tokens, data, deduplicationKeyPrefix),
                [userId],
                ct);
            return;
        }

        if (_realtimeNotifier != null)
        {
            await _realtimeNotifier.SendNotificationToUserAsync(userId, fallbackSubject, fallbackBody, data);
        }
    }

    // ==========================================
    // HELPERS
    // ==========================================

    private async Task<EmployeeProfile> GetEmployeeProfileAsync(long userId, CancellationToken cancellationToken)
    {
        var employee = await _dbContext.EmployeeProfiles
            .FirstOrDefaultAsync(e => e.UserId == userId, cancellationToken);

        if (employee == null)
            throw AppException.FromError(StaffErrors.EmployeeProfileNotFound);

        return employee;
    }

    private async Task<long> ResolveFacilityIdAsync(long employeeUserId, long? facilityId, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;

        var isAdmin = await _dbContext.UserRoles
            .AnyAsync(ur => ur.UserId == employeeUserId &&
                (ur.Role.Code == RoleConstants.SystemAdministrator ||
                 ur.Role.Code == RoleConstants.Admin ||
                 ur.Role.Code == "admin"),
                cancellationToken);

        if (facilityId.HasValue)
        {
            if (isAdmin)
            {
                return facilityId.Value;
            }

            var isAssigned = await _dbContext.StaffFacilityAssignments
                .AnyAsync(s => s.EmployeeId == employeeUserId
                            && s.FacilityId == facilityId.Value
                            && (!s.EndsAt.HasValue || s.EndsAt > now),
                    cancellationToken);

            if (!isAssigned)
            {
                throw AppException.FromError(StaffErrors.StaffNotAssignedToFacility);
            }

            return facilityId.Value;
        }

        var assignedFacilityId = await _dbContext.StaffFacilityAssignments
            .Where(s => s.EmployeeId == employeeUserId
                     && (!s.EndsAt.HasValue || s.EndsAt > now))
            .Select(s => (long?)s.FacilityId)
            .FirstOrDefaultAsync(cancellationToken);

        if (assignedFacilityId.HasValue)
        {
            return assignedFacilityId.Value;
        }

        if (isAdmin)
        {
            var fallbackFacilityId = await _dbContext.Facilities
                .Select(f => (long?)f.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (fallbackFacilityId.HasValue)
            {
                return fallbackFacilityId.Value;
            }
        }

        throw AppException.FromError(StaffErrors.StaffNotAssignedToFacility);
    }

    private List<string> ValidateInspectionPhotos(
        IEnumerable<string?> rawUrls,
        bool isRequired,
        int minRequiredCount,
        Func<int, Error> missingErrorFactory)
    {
        var maxLength = Math.Max(1, _inspectionPolicySettings.MaxPhotoUrlLength);
        var maxCount = Math.Max(1, _inspectionPolicySettings.MaxPhotosPerInspection);

        var (validUrls, invalidUrl) = InspectionPhotoPolicy.CollectDistinctValidPhotoUrls(rawUrls, maxLength);
        if (invalidUrl is not null)
            throw AppException.FromError(StaffErrors.InvalidInspectionPhotoUrl(maxLength));

        if (validUrls.Count > maxCount)
            throw AppException.FromError(StaffErrors.TooManyInspectionPhotos(maxCount));

        if (isRequired && validUrls.Count < Math.Max(1, minRequiredCount))
            throw AppException.FromError(missingErrorFactory(Math.Max(1, minRequiredCount)));

        return validUrls;
    }

    private static UnitInspectionSnapshotDto MapToInspectionSnapshotDto(Inspection inspection)
    {
        var items = (inspection.InspectionItems ?? [])
            .OrderBy(i => i.Id)
            .Select(i => new UnitInspectionItemSnapshotDto(
                ItemId: i.Id,
                ItemName: i.ItemName,
                Condition: i.Condition,
                Notes: i.Notes,
                PhotoUrl: i.PhotoUrl,
                ChargeAmount: i.ChargeAmount))
            .ToList();

        var photoUrls = items
            .Where(i => !string.IsNullOrWhiteSpace(i.PhotoUrl))
            .Select(i => i.PhotoUrl!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new UnitInspectionSnapshotDto(
            InspectionId: inspection.Id,
            InspectionType: inspection.InspectionType,
            Status: inspection.Status,
            OverallCondition: inspection.OverallCondition,
            Summary: inspection.Summary,
            InspectedAt: inspection.InspectedAt ?? inspection.CreatedAt,
            InspectedByName: inspection.InspectedByNavigation?.FullName,
            PhotoUrls: photoUrls,
            Items: items);
    }

    private async Task<(Dictionary<long, UnitInspectionSnapshotDto> CheckInByAgreement, Dictionary<long, UnitInspectionSnapshotDto> CheckOutByAgreement)>
        LoadLatestInspectionSnapshotsByAgreementAsync(
            IReadOnlyCollection<long> agreementIds,
            CancellationToken cancellationToken)
    {
        if (agreementIds.Count == 0)
            return (new Dictionary<long, UnitInspectionSnapshotDto>(), new Dictionary<long, UnitInspectionSnapshotDto>());

        var inspections = await _dbContext.Inspections
            .AsNoTracking()
            .Include(i => i.InspectedByNavigation)
            .Include(i => i.InspectionItems)
            .Where(i => i.AgreementId.HasValue
                     && agreementIds.Contains(i.AgreementId.Value)
                     && (i.InspectionType == InspectionTypeConstants.CheckIn
                         || i.InspectionType == InspectionTypeConstants.CheckOut
                         || i.InspectionType == "move_out"))
            .OrderByDescending(i => i.InspectedAt ?? i.CreatedAt)
            .ThenByDescending(i => i.Id)
            .ToListAsync(cancellationToken);

        var checkInMap = inspections
            .Where(i => string.Equals(i.InspectionType, InspectionTypeConstants.CheckIn, StringComparison.OrdinalIgnoreCase))
            .GroupBy(i => i.AgreementId!.Value)
            .ToDictionary(g => g.Key, g => MapToInspectionSnapshotDto(g.First()));

        var checkOutMap = inspections
            .Where(i => string.Equals(i.InspectionType, InspectionTypeConstants.CheckOut, StringComparison.OrdinalIgnoreCase)
                     || string.Equals(i.InspectionType, "move_out", StringComparison.OrdinalIgnoreCase))
            .GroupBy(i => i.AgreementId!.Value)
            .ToDictionary(g => g.Key, g => MapToInspectionSnapshotDto(g.First()));

        return (checkInMap, checkOutMap);
    }

    public async Task<AgreementHandoverComparisonDto> GetAgreementHandoverComparisonAsync(
        long employeeUserId,
        long agreementId,
        CancellationToken cancellationToken = default)
    {
        var agreement = await _dbContext.RentalAgreements
            .AsNoTracking()
            .Include(a => a.UnitAllocations)
                .ThenInclude(ua => ua.StorageUnit)
            .Include(a => a.Reservation)
                .ThenInclude(r => r.UnitAllocation)
                    .ThenInclude(ua => ua!.StorageUnit)
            .FirstOrDefaultAsync(a => a.Id == agreementId, cancellationToken)
            ?? throw AppException.FromError(StaffErrors.AgreementNotFound);

        await EnsureStrictFacilityAccessAsync(employeeUserId, agreement.FacilityId, cancellationToken);

        var (checkInMap, checkOutMap) = await LoadLatestInspectionSnapshotsByAgreementAsync([agreementId], cancellationToken);
        checkInMap.TryGetValue(agreementId, out var checkInSnapshot);
        checkOutMap.TryGetValue(agreementId, out var checkOutSnapshot);

        var activeAlloc = agreement.UnitAllocations
            .OrderByDescending(ua => ua.Status == AllocationStatusConstants.Active ? 1 : 0)
            .ThenByDescending(ua => ua.Id)
            .FirstOrDefault();
        var unitCode = activeAlloc?.StorageUnit?.UnitCode
            ?? agreement.Reservation?.UnitAllocation?.StorageUnit?.UnitCode;

        return new AgreementHandoverComparisonDto(
            AgreementId: agreement.Id,
            AgreementNo: agreement.AgreementNo,
            FacilityId: agreement.FacilityId,
            UnitCode: unitCode,
            CheckInInspection: checkInSnapshot,
            CheckOutInspection: checkOutSnapshot);
    }
}
