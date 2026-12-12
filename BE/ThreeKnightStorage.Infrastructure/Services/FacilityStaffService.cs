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
        IOptions<BrandingSettings>? brandingOptions = null)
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
}
