using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;

namespace ThreeKnightStorage.Infrastructure.BackgroundJobs;

/// <summary>
/// Background worker automatically handling storage lifecycle events by delegating each cycle to IStorageLifecycleService.
/// </summary>
public sealed class StorageLifecycleBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly StorageLifecycleWorkerSettings _workerSettings;
    private readonly ILogger<StorageLifecycleBackgroundService> _logger;

    public StorageLifecycleBackgroundService(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<StorageLifecycleBackgroundService> logger,
        IOptions<StorageLifecycleWorkerSettings>? workerOptions = null)
    {
        _scopeFactory = scopeFactory;
        _workerSettings = workerOptions?.Value
            ?? configuration.GetSection(StorageLifecycleWorkerSettings.SectionName).Get<StorageLifecycleWorkerSettings>()
            ?? new StorageLifecycleWorkerSettings();
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_workerSettings.Enabled)
        {
            _logger.LogInformation("StorageLifecycleBackgroundService is disabled via configuration.");
            return;
        }

        var minInterval = Math.Max(1, _workerSettings.MinIntervalSeconds);
        var interval = TimeSpan.FromSeconds(Math.Max(minInterval, _workerSettings.IntervalSeconds));

        _logger.LogInformation("StorageLifecycleBackgroundService started (Interval: {IntervalSeconds}s).", interval.TotalSeconds);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessLifecycleAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred during StorageLifecycleBackgroundService execution: {Message}", ex.Message);
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        _logger.LogInformation("StorageLifecycleBackgroundService stopped.");
    }

    private async Task ProcessLifecycleAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var lifecycleService = scope.ServiceProvider.GetService<IStorageLifecycleService>();
        if (lifecycleService == null)
        {
            var db = scope.ServiceProvider.GetRequiredService<ThreeKnightStorageDbContext>();
            var notifier = scope.ServiceProvider.GetService<IRealtimeNotifier>();
            var holdExpiryService = scope.ServiceProvider.GetService<IReservationHoldExpiryService>()
                ?? new ReservationHoldExpiryService(db, realtimeNotifier: notifier);
            lifecycleService = new StorageLifecycleService(db, holdExpiryService, notifier);
        }

        await lifecycleService.RunCycleAsync(cancellationToken);
    }
}
