using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ThreeKnightStorage.Infrastructure.Persistence;

/// <summary>
/// Idempotent SQL Server schema reconciler executed once on API startup so existing
/// production databases (e.g., Somee.com) automatically drop the legacy PriceRange trigger
/// and provision [core].[facility_rate_change_requests] without manual SQL steps.
/// </summary>
public static class PricingWorkflowSchemaBootstrap
{
    private const string DropLegacyPriceRangeTriggerSql = """
        IF OBJECT_ID(N'[core].[trg_facility_rates_validate_price_range]', N'TR') IS NOT NULL
        BEGIN
            DROP TRIGGER [core].[trg_facility_rates_validate_price_range];
        END
        """;

    private const string EnsureRateChangeRequestsTableSql = """
        IF OBJECT_ID(N'[core].[facility_rate_change_requests]', N'U') IS NULL
           AND OBJECT_ID(N'[core].[facilities]', N'U') IS NOT NULL
           AND OBJECT_ID(N'[core].[unit_types]', N'U') IS NOT NULL
           AND OBJECT_ID(N'[core].[facility_rates]', N'U') IS NOT NULL
           AND OBJECT_ID(N'[core].[users]', N'U') IS NOT NULL
        BEGIN
            CREATE TABLE [core].[facility_rate_change_requests] (
                [id] bigint IDENTITY(1,1) PRIMARY KEY,
                [facility_id] bigint NOT NULL REFERENCES [core].[facilities]([id]) ON DELETE NO ACTION,
                [unit_type_id] bigint NOT NULL REFERENCES [core].[unit_types]([id]) ON DELETE NO ACTION,
                [target_rate_id] bigint NULL REFERENCES [core].[facility_rates]([id]) ON DELETE NO ACTION,
                [current_monthly_rate] numeric(14, 2) NULL,
                [current_deposit_amount] numeric(14, 2) NULL,
                [current_booking_fee] numeric(14, 2) NULL,
                [proposed_monthly_rate] numeric(14, 2) NOT NULL,
                [proposed_deposit_amount] numeric(14, 2) NOT NULL,
                [proposed_booking_fee] numeric(14, 2) NOT NULL DEFAULT 0,
                [valid_from] date NOT NULL,
                [valid_to] date NULL,
                [reason] nvarchar(1000) NOT NULL,
                [status] nvarchar(32) NOT NULL DEFAULT N'pending',
                [requested_by] bigint NOT NULL REFERENCES [core].[users]([id]) ON DELETE NO ACTION,
                [reviewed_by] bigint NULL REFERENCES [core].[users]([id]) ON DELETE NO ACTION,
                [reviewed_at] datetimeoffset(7) NULL,
                [review_note] nvarchar(1000) NULL,
                [applied_rate_id] bigint NULL REFERENCES [core].[facility_rates]([id]) ON DELETE NO ACTION,
                [created_at] datetimeoffset(7) NOT NULL DEFAULT SYSUTCDATETIME(),
                [updated_at] datetimeoffset(7) NOT NULL DEFAULT SYSUTCDATETIME(),
                CONSTRAINT [CK_facility_rate_change_requests_status] CHECK ([status] IN (
                    N'pending', N'approved', N'rejected', N'cancelled'
                )),
                CONSTRAINT [CK_facility_rate_change_requests_amounts] CHECK (
                    [proposed_monthly_rate] >= 0 AND [proposed_deposit_amount] >= 0 AND [proposed_booking_fee] >= 0
                ),
                CONSTRAINT [CK_facility_rate_change_requests_dates] CHECK (
                    [valid_to] IS NULL OR [valid_to] > [valid_from]
                )
            );

            CREATE INDEX [facility_rate_change_requests_facility_status_idx]
                ON [core].[facility_rate_change_requests] ([facility_id], [status], [created_at] DESC);

            CREATE INDEX [facility_rate_change_requests_status_created_idx]
                ON [core].[facility_rate_change_requests] ([status], [created_at] DESC);

            CREATE UNIQUE INDEX [UX_facility_rate_change_requests_pending_unit_type]
                ON [core].[facility_rate_change_requests] ([facility_id], [unit_type_id])
                WHERE ([status] = N'pending');
        END
        """;

    public static async Task EnsurePricingWorkflowSchemaAsync(
        this IServiceProvider serviceProvider,
        CancellationToken cancellationToken = default)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetService<ThreeKnightStorageDbContext>();
        var logger = scope.ServiceProvider.GetService<ILoggerFactory>()
            ?.CreateLogger(nameof(PricingWorkflowSchemaBootstrap));

        if (db is null || !db.Database.IsSqlServer())
        {
            return;
        }

        try
        {
            await db.Database.ExecuteSqlRawAsync(DropLegacyPriceRangeTriggerSql, cancellationToken);
            await db.Database.ExecuteSqlRawAsync(EnsureRateChangeRequestsTableSql, cancellationToken);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(
                ex,
                "Pricing workflow schema bootstrap skipped or failed (non-fatal during startup): {Message}",
                ex.Message);
        }
    }
}
