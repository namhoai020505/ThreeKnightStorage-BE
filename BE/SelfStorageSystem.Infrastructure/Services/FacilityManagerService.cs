using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SelfStorageSystem.Application.Interfaces;
using SelfStorageSystem.Application.Settings;
using SelfStorageSystem.Contracts.Common;
using SelfStorageSystem.Contracts.Customer.Rentals;
using SelfStorageSystem.Contracts.Manager;
using SelfStorageSystem.Contracts.Staff;
using SelfStorageSystem.Domain.Common;
using SelfStorageSystem.Domain.Constants;
using SelfStorageSystem.Domain.Entities;
using SelfStorageSystem.Domain.Errors;
using SelfStorageSystem.Domain.Exceptions;
using SelfStorageSystem.Infrastructure.Persistence;

namespace SelfStorageSystem.Infrastructure.Services;

public partial class FacilityManagerService : IFacilityManagerService
{
    private readonly SelfStorageDbContext _dbContext;
    private readonly ILogger<FacilityManagerService> _logger;
    private readonly IRealtimeNotifier? _realtimeNotifier;
    private readonly INotificationService? _notificationService;
    private readonly NotificationSettings _notificationSettings;
    private readonly ShiftSwapSettings _shiftSwapSettings;
    private readonly OperationsAnalyticsSettings _analyticsSettings;

    public FacilityManagerService(
        SelfStorageDbContext dbContext,
        ILogger<FacilityManagerService> logger,
        IRealtimeNotifier? realtimeNotifier = null,
        INotificationService? notificationService = null,
        IOptions<NotificationSettings>? notificationOptions = null,
        IOptions<ShiftSwapSettings>? shiftSwapOptions = null,
        IOptions<OperationsAnalyticsSettings>? analyticsOptions = null)
    {
        _dbContext = dbContext;
        _logger = logger;
        _realtimeNotifier = realtimeNotifier;
        _notificationService = notificationService;
        _notificationSettings = notificationOptions?.Value ?? new NotificationSettings();
        _shiftSwapSettings = shiftSwapOptions?.Value ?? new ShiftSwapSettings();
        _analyticsSettings = analyticsOptions?.Value ?? new OperationsAnalyticsSettings();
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
