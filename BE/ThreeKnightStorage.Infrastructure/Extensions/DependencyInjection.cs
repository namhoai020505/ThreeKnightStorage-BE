using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Infrastructure.Common;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;

namespace ThreeKnightStorage.Infrastructure.Extensions;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructureServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // 1. Connection string
        var connectionString = configuration.GetConnectionString("DefaultConnection") 
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured in appsettings.json.");

        services.AddDbContext<ThreeKnightStorageDbContext>(options =>
        {
            options.UseSqlServer(connectionString, sqlOptions =>
            {
                sqlOptions.MigrationsAssembly(typeof(ThreeKnightStorageDbContext).Assembly.FullName);
                sqlOptions.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
            });
        });

        // 2. Memory Cache
        services.AddMemoryCache();

        // 3. Options Configuration (No hardcoding)
        services.Configure<JwtSettings>(configuration.GetSection(JwtSettings.SectionName));
        services.Configure<GoogleAuthSettings>(configuration.GetSection(GoogleAuthSettings.SectionName));
        services.Configure<MailSettings>(configuration.GetSection(MailSettings.SectionName));
        services.Configure<OtpSettings>(configuration.GetSection(OtpSettings.SectionName));
        services.AddScoped(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptionsSnapshot<OtpSettings>>().Value);
        services.Configure<RateLimitingSettings>(configuration.GetSection(RateLimitingSettings.SectionName));
        services.Configure<CorsSettings>(configuration.GetSection(CorsSettings.SectionName));
        services.Configure<ReservationSettings>(configuration.GetSection(ReservationSettings.SectionName));
        services.Configure<PaymentSettings>(configuration.GetSection(PaymentSettings.SectionName));
        services.Configure<RentalSettings>(configuration.GetSection(RentalSettings.SectionName));
        services.Configure<MediaSettings>(configuration.GetSection(MediaSettings.SectionName));
        services.Configure<NotificationSettings>(configuration.GetSection(NotificationSettings.SectionName));
        services.Configure<ShiftSwapSettings>(configuration.GetSection(ShiftSwapSettings.SectionName));
        services.Configure<OperationsAnalyticsSettings>(configuration.GetSection(OperationsAnalyticsSettings.SectionName));
        services.Configure<SecuritySettings>(configuration.GetSection(SecuritySettings.SectionName));
        services.Configure<BrandingSettings>(configuration.GetSection(BrandingSettings.SectionName));
        services.Configure<PricingDefaultsSettings>(configuration.GetSection(PricingDefaultsSettings.SectionName));
        services.Configure<StorageUnitPolicySettings>(configuration.GetSection(StorageUnitPolicySettings.SectionName));
        services.Configure<InspectionPolicySettings>(configuration.GetSection(InspectionPolicySettings.SectionName));
        services.Configure<RateChangePolicySettings>(configuration.GetSection(RateChangePolicySettings.SectionName));
        services.Configure<StorageLifecycleWorkerSettings>(configuration.GetSection(StorageLifecycleWorkerSettings.SectionName));
        services.Configure<AiSupportSettings>(configuration.GetSection(AiSupportSettings.SectionName));
        services.AddScoped(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptionsSnapshot<AiSupportSettings>>().Value);
        services.Configure<GeminiSettings>(configuration.GetSection(GeminiSettings.SectionName));
        services.PostConfigure<GeminiSettings>(opts =>
        {
            if (!opts.IsConfigured)
            {
                var envKey = configuration[AiSupportConstants.GeminiApiKeyEnvVar]
                    ?? Environment.GetEnvironmentVariable(AiSupportConstants.GeminiApiKeyEnvVar);
                if (!string.IsNullOrWhiteSpace(envKey))
                {
                    opts.ApiKey = envKey.Trim();
                }
            }
        });

        var securitySettings = configuration.GetSection(SecuritySettings.SectionName).Get<SecuritySettings>() ?? new SecuritySettings();
        var envPinKey = configuration[SecurityConstants.PinProtectionKeyEnvVar];
        if (!string.IsNullOrWhiteSpace(envPinKey))
        {
            securitySettings.PinProtectionKey = envPinKey;
        }
        PinProtectionHelper.Configure(securitySettings);

        services.AddSingleton<IAuthPayloadCryptoService, AuthPayloadCryptoService>();
        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddScoped<IEmailService, EmailService>();
        services.AddScoped<IOtpService, OtpService>();
        services.AddScoped<IGoogleAuthService, GoogleAuthService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddSingleton<IQrTokenService, QrTokenService>();
        services.AddScoped<IPricingEngine, PricingEngine>();
        services.AddScoped<IReservationHoldExpiryService, ReservationHoldExpiryService>();
        services.AddScoped<IStorageLifecycleService, StorageLifecycleService>();
        services.AddScoped<ICustomerReservationService, CustomerReservationService>();
        services.TryAddScoped<IPayOsGateway>(sp => new PayOsGateway(
            new HttpClient(),
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<PaymentSettings>>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<PayOsGateway>>()));
        services.TryAddScoped<IGeminiClient>(sp => new GeminiHttpClient(
            new HttpClient(),
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<GeminiSettings>>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<GeminiHttpClient>>()));
        services.AddScoped<IAiSupportKnowledgeProvider, AiSupportKnowledgeProvider>();
        services.AddScoped<ICustomerAiSupportService, CustomerAiSupportService>();
        services.AddScoped<ICustomerPaymentService, CustomerPaymentService>();
        services.AddScoped<ICustomerCatalogService, CustomerCatalogService>();
        services.AddScoped<ICustomerRentalService, CustomerRentalService>();
        services.AddScoped<ICustomerSupportTicketService, CustomerSupportTicketService>();
        services.AddScoped<ICompensationClaimService, CompensationClaimService>();
        services.AddScoped<ICustomerStoredItemService, CustomerStoredItemService>();
        services.AddScoped<IFacilityStaffService, FacilityStaffService>();
        services.AddScoped<IMediaService, MediaService>();
        services.AddScoped<IAdminManagementService, AdminManagementService>();
        services.AddScoped<IFacilityManagerService, FacilityManagerService>();
        services.AddScoped<IBusinessOperationsService, BusinessOperationsService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<ICapabilitiesService, CapabilitiesService>();

        // 4.1. Background Hosted Workers
        services.AddHostedService<ThreeKnightStorage.Infrastructure.BackgroundJobs.ReservationHoldExpiryWorker>();
        services.AddHostedService<ThreeKnightStorage.Infrastructure.BackgroundJobs.TransferExpiryWorker>();
        services.AddHostedService<ThreeKnightStorage.Infrastructure.BackgroundJobs.StorageLifecycleBackgroundService>();

        return services;
    }
}

public static class DatabaseSeederExtensions
{
    public static async Task SeedDatabaseAsync(
        this IServiceProvider serviceProvider,
        bool applyMigrations = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);

        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ThreeKnightStorageDbContext>();

        if (applyMigrations && db.Database.IsRelational())
        {
            await db.Database.MigrateAsync(cancellationToken);
        }

        await DbSeeder.SeedAsync(db, cancellationToken);
    }
}
