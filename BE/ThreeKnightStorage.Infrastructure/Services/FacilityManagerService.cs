using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Customer.Rentals;
using ThreeKnightStorage.Contracts.Manager;
using ThreeKnightStorage.Contracts.Staff;
using ThreeKnightStorage.Domain.Common;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;

namespace ThreeKnightStorage.Infrastructure.Services;

public partial class FacilityManagerService : IFacilityManagerService
{
    private readonly ThreeKnightStorageDbContext _dbContext;
    private readonly ILogger<FacilityManagerService> _logger;
    private readonly IRealtimeNotifier? _realtimeNotifier;
    private readonly INotificationService? _notificationService;
    private readonly NotificationSettings _notificationSettings;
    private readonly ShiftSwapSettings _shiftSwapSettings;
    private readonly OperationsAnalyticsSettings _analyticsSettings;
    private readonly RentalSettings _rentalSettings;
    private readonly PricingDefaultsSettings _pricingDefaultsSettings;
    private readonly StorageUnitPolicySettings _unitPolicySettings;

    public FacilityManagerService(
        ThreeKnightStorageDbContext dbContext,
        ILogger<FacilityManagerService> logger,
        IRealtimeNotifier? realtimeNotifier = null,
        INotificationService? notificationService = null,
        IOptions<NotificationSettings>? notificationOptions = null,
        IOptions<ShiftSwapSettings>? shiftSwapOptions = null,
        IOptions<OperationsAnalyticsSettings>? analyticsOptions = null,
        IOptions<RentalSettings>? rentalOptions = null,
        IOptions<PricingDefaultsSettings>? pricingDefaultsOptions = null,
        IOptions<StorageUnitPolicySettings>? storageUnitPolicyOptions = null)
    {
        _dbContext = dbContext;
        _logger = logger;
        _realtimeNotifier = realtimeNotifier;
        _notificationService = notificationService;
        _notificationSettings = notificationOptions?.Value ?? new NotificationSettings();
        _shiftSwapSettings = shiftSwapOptions?.Value ?? new ShiftSwapSettings();
        _analyticsSettings = analyticsOptions?.Value ?? new OperationsAnalyticsSettings();
        _rentalSettings = rentalOptions?.Value ?? new RentalSettings();
        _pricingDefaultsSettings = pricingDefaultsOptions?.Value ?? new PricingDefaultsSettings();
        _unitPolicySettings = storageUnitPolicyOptions?.Value ?? new StorageUnitPolicySettings();
    }

    private async Task DispatchManagerUserNotificationOrFallbackAsync(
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
}
