using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Auth;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Customer.Rentals;
using ThreeKnightStorage.Contracts.Operations;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;

namespace ThreeKnightStorage.Tests;

public class TransferLimitGroup2Tests
{
    private static ThreeKnightStorageDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase($"TransferG2_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static CustomerRentalService CreateRentalService(
        ThreeKnightStorageDbContext db,
        RentalSettings? rentalSettings = null) =>
        new(
            db,
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new JwtSettings
            {
                Secret = "UnitTransferGroup2SecretKey_AtLeast32Chars!!",
                Issuer = "ThreeKnightStorage",
                Audience = "ThreeKnightStorage.Api"
            }),
            NullLogger<CustomerRentalService>.Instance,
            Options.Create(rentalSettings ?? new RentalSettings()),
            Options.Create(new PaymentSettings
            {
                VietQr = new VietQrConfig
                {
                    BaseUrl = "https://vietqr.app/img",
                    BankCode = "MBBank",
                    AccountNo = "0001234567",
                    AccountName = "SELF STORAGE TEST"
                },
                SePay = new SePayConfig { InvoicePrefix = "DH" }
            }));

    private static async Task<(RentalAgreement Agreement, StorageUnit FromUnit, DateOnly Today, DateTimeOffset Now)> SeedAgreementAsync(
        ThreeKnightStorageDbContext db,
        long customerId = 10,
        long agreementId = 500)
    {
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        var customer = new User
        {
            Id = customerId,
            Email = $"cust{customerId}@g2.local",
            PasswordHash = "x",
            Status = UserStatusConstants.Active,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Users.Add(customer);
        db.CustomerProfiles.Add(new CustomerProfile
        {
            UserId = customerId,
            FullName = "Customer Group 2",
            CreatedAt = now,
            UpdatedAt = now
        });

        var fac1 = new Facility
        {
            Id = 1,
            Code = "FAC-1",
            Name = "Facility 1",
            AddressLine = "1 Street",
            City = "HCMC",
            Timezone = "Asia/Ho_Chi_Minh",
            Status = FacilityStatusConstants.Active,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Facilities.Add(fac1);

        var utSmall = new UnitType
        {
            Id = 1,
            Code = "S",
            Name = "Small",
            WidthM = 1.5m,
            LengthM = 2m,
            HeightM = 2.5m,
            AreaM2 = 3m,
            VolumeM3 = 7.5m,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        var utMedium = new UnitType
        {
            Id = 2,
            Code = "M",
            Name = "Medium",
            WidthM = 2m,
            LengthM = 3m,
            HeightM = 2.5m,
            AreaM2 = 6m,
            VolumeM3 = 15m,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.UnitTypes.AddRange(utSmall, utMedium);

        db.FacilityRates.AddRange(
            new FacilityRate
            {
                Id = 1,
                FacilityId = 1,
                UnitTypeId = 1,
                MonthlyRate = 1_000_000m,
                DepositAmount = 1_000_000m,
                BookingFee = 0m,
                ValidFrom = today.AddDays(-30),
                CreatedAt = now
            },
            new FacilityRate
            {
                Id = 2,
                FacilityId = 1,
                UnitTypeId = 2,
                MonthlyRate = 1_500_000m,
                DepositAmount = 1_500_000m,
                BookingFee = 0m,
                ValidFrom = today.AddDays(-30),
                CreatedAt = now
            });

        var fromUnit = new StorageUnit
        {
            Id = 101,
            FacilityId = 1,
            UnitTypeId = 1,
            UnitCode = "F1-S01",
            FloorLabel = "1",
            ZoneLabel = "A",
            PhysicalStatus = StorageUnitStatusConstants.Occupied,
            IsListed = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        var targetUnit = new StorageUnit
        {
            Id = 102,
            FacilityId = 1,
            UnitTypeId = 2,
            UnitCode = "F1-M01",
            FloorLabel = "1",
            ZoneLabel = "A",
            PhysicalStatus = StorageUnitStatusConstants.Available,
            IsListed = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.StorageUnits.AddRange(fromUnit, targetUnit);

        db.PolicyVersions.Add(new PolicyVersion
        {
            Id = 1,
            PolicyType = "rental_terms",
            Version = "2026.2",
            Content = """{"basic_cleaning_included":true}""",
            ValidFrom = today.AddDays(-30),
            CreatedAt = now
        });

        var agreement = new RentalAgreement
        {
            Id = agreementId,
            AgreementNo = $"AGR-G2-{agreementId}",
            ReservationId = 400,
            CustomerId = customerId,
            FacilityId = 1,
            PolicyVersionId = 1,
            StartDate = today.AddDays(-30),
            EndDate = today.AddDays(60),
            MonthlyRateSnapshot = 1_000_000m,
            DepositSnapshot = 1_000_000m,
            DepositBalance = 1_000_000m,
            Status = RentalAgreementStatusConstants.Active,
            CheckedInAt = now.AddDays(-30),
            CreatedAt = now.AddDays(-30),
            UpdatedAt = now
        };
        db.RentalAgreements.Add(agreement);

        db.UnitAllocations.Add(new UnitAllocation
        {
            Id = 600,
            AgreementId = agreementId,
            StorageUnitId = fromUnit.Id,
            AllocationKind = AllocationKindConstants.Rental,
            AllocationStartDate = today.AddDays(-30),
            AllocationEndDate = today.AddDays(60),
            Status = AllocationStatusConstants.Active
        });

        await db.SaveChangesAsync();
        return (agreement, fromUnit, today, now);
    }

    private static UnitTransferRequest BuildTransfer(
        long id,
        long agreementId,
        long fromUnitId,
        long customerId,
        string status,
        DateTimeOffset createdAt,
        DateOnly today,
        DateTimeOffset? completedAt = null,
        int rescheduleCount = 0) =>
        new()
        {
            Id = id,
            AgreementId = agreementId,
            FromUnitId = fromUnitId,
            RequestedUnitTypeId = 2,
            RequestedFacilityId = 1,
            TransferType = TransferTypeConstants.Upgrade,
            RequestedEffectiveDate = today.AddDays(5),
            MoveOutDate = today.AddDays(5),
            MoveInDate = today.AddDays(6),
            RescheduleCount = rescheduleCount,
            Reason = $"Transfer #{id}",
            Status = status,
            RequestedBy = customerId,
            CreatedAt = createdAt,
            CompletedAt = completedAt
        };

    [Fact]
    public void RentalSettings_DefaultsAndConfigurationBinding_WorkViaIOptions()
    {
        var defaults = new RentalSettings();
        Assert.Equal(2, defaults.MaxTransfersPerAgreement);
        Assert.Equal(2, defaults.MaxTransferReschedules);
        Assert.Equal(7, defaults.MaxTransferTransitDays);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{RentalSettings.SectionName}:MaxTransfersPerAgreement"] = "4",
                [$"{RentalSettings.SectionName}:MaxTransferReschedules"] = "5",
                [$"{RentalSettings.SectionName}:MaxTransferTransitDays"] = "10"
            })
            .Build();

        var services = new ServiceCollection();
        services.Configure<RentalSettings>(config.GetSection(RentalSettings.SectionName));
        using var sp = services.BuildServiceProvider();

        var bound = sp.GetRequiredService<IOptions<RentalSettings>>().Value;
        Assert.Equal(4, bound.MaxTransfersPerAgreement);
        Assert.Equal(5, bound.MaxTransferReschedules);
        Assert.Equal(10, bound.MaxTransferTransitDays);
    }

    [Fact]
    public async Task PreviewAndCreate_WithNonDefaultMaxTransfersPerAgreement_UseIdenticalLimit()
    {
        using var db = CreateDbContext();
        var (agreement, fromUnit, today, now) = await SeedAgreementAsync(db);

        db.UnitTransferRequests.AddRange(
            BuildTransfer(1, agreement.Id, fromUnit.Id, agreement.CustomerId, TransferRequestStatusConstants.Completed, now.AddDays(-10), today, completedAt: now.AddDays(-9)),
            BuildTransfer(2, agreement.Id, fromUnit.Id, agreement.CustomerId, TransferRequestStatusConstants.Completed, now.AddDays(-5), today, completedAt: now.AddDays(-4)));
        await db.SaveChangesAsync();

        // Non-default N = 3 (> default 2): 2 completed transfers should still allow a 3rd transfer
        var service = CreateRentalService(db, new RentalSettings { MaxTransfersPerAgreement = 3 });

        var previewBeforeThird = await service.GetTransferPreviewAsync(
            agreement.CustomerId, agreement.Id, requestedFacilityId: 1, requestedUnitTypeId: 2, moveOutDate: today, CancellationToken.None);
        Assert.Equal(2, previewBeforeThird.TransferCount);
        Assert.Equal(3, previewBeforeThird.MaxTransfers);
        Assert.True(previewBeforeThird.CanTransfer);

        var createdThird = await service.RequestUnitTransferAsync(
            agreement.CustomerId,
            agreement.Id,
            new CreateTransferRequest(2, 1, today.AddDays(2), today.AddDays(3), "Third transfer under N=3", AcceptFeeQuote: true),
            CancellationToken.None);
        Assert.NotNull(createdThird);

        // Complete the 3rd transfer so no pending transfer blocks; now 3/3 consumed
        var thirdEntity = await db.UnitTransferRequests.FirstAsync(t => t.Id == createdThird.Id);
        thirdEntity.Status = TransferRequestStatusConstants.Completed;
        thirdEntity.CompletedAt = now;
        await db.SaveChangesAsync();

        var previewAtLimit = await service.GetTransferPreviewAsync(
            agreement.CustomerId, agreement.Id, requestedFacilityId: 1, requestedUnitTypeId: 2, moveOutDate: today, CancellationToken.None);
        Assert.Equal(3, previewAtLimit.TransferCount);
        Assert.Equal(3, previewAtLimit.MaxTransfers);
        Assert.False(previewAtLimit.CanTransfer);

        var ex = await Assert.ThrowsAsync<AppConflictException>(() =>
            service.RequestUnitTransferAsync(
                agreement.CustomerId,
                agreement.Id,
                new CreateTransferRequest(2, 1, today.AddDays(2), today.AddDays(3), "Fourth transfer should fail", AcceptFeeQuote: true),
                CancellationToken.None));
        Assert.Equal(RentalErrors.TransferLimitReached.Code, ex.Error.Code);
    }

    [Fact]
    public async Task CreateAndReschedule_RespectNonDefaultTransitDaysAndRescheduleLimit()
    {
        using var db = CreateDbContext();
        var (agreement, _, today, _) = await SeedAgreementAsync(db);

        // Non-default M = 3 reschedules, D = 3 transit days (< default 7)
        var strictService = CreateRentalService(db, new RentalSettings
        {
            MaxTransfersPerAgreement = 2,
            MaxTransferReschedules = 3,
            MaxTransferTransitDays = 3
        });

        // Create rejects 4-day transit when D = 3
        var createEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            strictService.RequestUnitTransferAsync(
                agreement.CustomerId,
                agreement.Id,
                new CreateTransferRequest(2, 1, today.AddDays(5), today.AddDays(9), "4-day transit exceeds D=3", AcceptFeeQuote: true),
                CancellationToken.None));
        Assert.Equal(RentalErrors.InvalidTransferSchedule.Code, createEx.Error.Code);

        // Create succeeds with 3-day transit when D = 3
        var created = await strictService.RequestUnitTransferAsync(
            agreement.CustomerId,
            agreement.Id,
            new CreateTransferRequest(2, 1, today.AddDays(5), today.AddDays(8), "3-day transit allowed", AcceptFeeQuote: true),
            CancellationToken.None);

        // Reschedule rejects 4-day transit when D = 3
        var reschedTransitEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            strictService.RescheduleTransferAsync(
                agreement.CustomerId,
                created.Id,
                new RescheduleTransferRequest(today.AddDays(6), today.AddDays(10)),
                CancellationToken.None));
        Assert.Equal(RentalErrors.InvalidTransferSchedule.Code, reschedTransitEx.Error.Code);

        // Reschedule succeeds 3 times when M = 3 (exceeding default 2)
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            var moveOut = today.AddDays(5 + attempt);
            var res = await strictService.RescheduleTransferAsync(
                agreement.CustomerId,
                created.Id,
                new RescheduleTransferRequest(moveOut, moveOut.AddDays(3)),
                CancellationToken.None);
            Assert.Equal(attempt, res.RescheduleCount);
        }

        // 4th reschedule is rejected when M = 3
        var reschedLimitEx = await Assert.ThrowsAsync<AppConflictException>(() =>
            strictService.RescheduleTransferAsync(
                agreement.CustomerId,
                created.Id,
                new RescheduleTransferRequest(today.AddDays(10), today.AddDays(12)),
                CancellationToken.None));
        Assert.Equal(RentalErrors.TransferRescheduleLimitReached.Code, reschedLimitEx.Error.Code);

        // Also verify D = 10 (> default 7) allows 9-day transit on reschedule when M = 5
        var relaxedService = CreateRentalService(db, new RentalSettings
        {
            MaxTransfersPerAgreement = 2,
            MaxTransferReschedules = 5,
            MaxTransferTransitDays = 10
        });
        var relaxedRes = await relaxedService.RescheduleTransferAsync(
            agreement.CustomerId,
            created.Id,
            new RescheduleTransferRequest(today.AddDays(10), today.AddDays(19)),
            CancellationToken.None);
        Assert.Equal(4, relaxedRes.RescheduleCount);
        Assert.Equal(today.AddDays(19), relaxedRes.MoveInDate);
    }

    [Theory]
    [InlineData(TransferRequestStatusConstants.Cancelled, 0)]
    [InlineData(TransferRequestStatusConstants.Rejected, 0)]
    [InlineData(TransferRequestStatusConstants.CancelledOverdueMoveOut, 0)]
    [InlineData(TransferRequestStatusConstants.Pending, 1)]
    [InlineData(TransferRequestStatusConstants.PendingPayment, 1)]
    [InlineData(TransferRequestStatusConstants.Paid, 1)]
    [InlineData(TransferRequestStatusConstants.Approved, 1)]
    [InlineData(TransferRequestStatusConstants.Scheduled, 1)]
    [InlineData(TransferRequestStatusConstants.MovedOutInTransit, 1)]
    [InlineData(TransferRequestStatusConstants.Completed, 1)]
    public async Task TransferStatus_CountedVsExcluded_MatchesDecisionRule(string status, int expectedCount)
    {
        using var db = CreateDbContext();
        var (agreement, fromUnit, today, now) = await SeedAgreementAsync(db);

        DateTimeOffset? completedAt = status == TransferRequestStatusConstants.Completed ? now.AddDays(-1) : null;
        db.UnitTransferRequests.Add(
            BuildTransfer(1, agreement.Id, fromUnit.Id, agreement.CustomerId, status, now.AddDays(-2), today, completedAt: completedAt));
        await db.SaveChangesAsync();

        var service = CreateRentalService(db, new RentalSettings { MaxTransfersPerAgreement = 1 });

        var preview = await service.GetTransferPreviewAsync(
            agreement.CustomerId, agreement.Id, requestedFacilityId: 1, requestedUnitTypeId: 2, moveOutDate: today, CancellationToken.None);
        Assert.Equal(expectedCount, preview.TransferCount);
        Assert.Equal(1, preview.MaxTransfers);

        if (expectedCount == 0)
        {
            Assert.True(preview.CanTransfer);
            var created = await service.RequestUnitTransferAsync(
                agreement.CustomerId,
                agreement.Id,
                new CreateTransferRequest(2, 1, today.AddDays(2), today.AddDays(3), $"Allowed after {status}", AcceptFeeQuote: true),
                CancellationToken.None);
            Assert.NotNull(created);
        }
        else
        {
            Assert.False(preview.CanTransfer);
            var ex = await Assert.ThrowsAsync<AppConflictException>(() =>
                service.RequestUnitTransferAsync(
                    agreement.CustomerId,
                    agreement.Id,
                    new CreateTransferRequest(2, 1, today.AddDays(2), today.AddDays(3), $"Blocked by {status}", AcceptFeeQuote: true),
                    CancellationToken.None));
            Assert.Equal(RentalErrors.TransferLimitReached.Code, ex.Error.Code);
        }
    }

    [Theory]
    [InlineData(RenewalStatusConstants.PendingPayment)]
    [InlineData(RenewalStatusConstants.Cancelled)]
    [InlineData(RenewalStatusConstants.Rejected)]
    public async Task IncompleteRenewal_DoesNotResetTransferQuota(string renewalStatus)
    {
        using var db = CreateDbContext();
        var (agreement, fromUnit, today, now) = await SeedAgreementAsync(db);

        db.UnitTransferRequests.AddRange(
            BuildTransfer(1, agreement.Id, fromUnit.Id, agreement.CustomerId, TransferRequestStatusConstants.Completed, now.AddDays(-10), today, completedAt: now.AddDays(-9)),
            BuildTransfer(2, agreement.Id, fromUnit.Id, agreement.CustomerId, TransferRequestStatusConstants.Completed, now.AddDays(-5), today, completedAt: now.AddDays(-4)));

        db.RentalRenewals.Add(new RentalRenewal
        {
            Id = 1,
            AgreementId = agreement.Id,
            RequestedBy = agreement.CustomerId,
            OldEndDate = agreement.EndDate,
            RequestedEndDate = agreement.EndDate.AddMonths(1),
            OldMonthlyRate = agreement.MonthlyRateSnapshot,
            NewMonthlyRate = agreement.MonthlyRateSnapshot,
            Status = renewalStatus,
            CreatedAt = now.AddDays(-1),
            ReviewedAt = renewalStatus == RenewalStatusConstants.Rejected ? now : null
        });
        await db.SaveChangesAsync();

        var service = CreateRentalService(db, new RentalSettings { MaxTransfersPerAgreement = 2 });

        var preview = await service.GetTransferPreviewAsync(
            agreement.CustomerId, agreement.Id, requestedFacilityId: 1, requestedUnitTypeId: 2, moveOutDate: today, CancellationToken.None);
        Assert.Equal(2, preview.TransferCount);
        Assert.False(preview.CanTransfer);

        var ex = await Assert.ThrowsAsync<AppConflictException>(() =>
            service.RequestUnitTransferAsync(
                agreement.CustomerId,
                agreement.Id,
                new CreateTransferRequest(2, 1, today.AddDays(2), today.AddDays(3), "Should still be blocked", AcceptFeeQuote: true),
                CancellationToken.None));
        Assert.Equal(RentalErrors.TransferLimitReached.Code, ex.Error.Code);
    }

    [Fact]
    public async Task CompletedRenewal_ResetsTransferQuotaInBothPreviewAndCreate_AndCountsNewPeriodTransfers()
    {
        using var db = CreateDbContext();
        var (agreement, fromUnit, today, now) = await SeedAgreementAsync(db);

        // Old period: 2 completed transfers -> quota exhausted (2/2)
        db.UnitTransferRequests.AddRange(
            BuildTransfer(1, agreement.Id, fromUnit.Id, agreement.CustomerId, TransferRequestStatusConstants.Completed, now.AddDays(-20), today, completedAt: now.AddDays(-19)),
            BuildTransfer(2, agreement.Id, fromUnit.Id, agreement.CustomerId, TransferRequestStatusConstants.Completed, now.AddDays(-10), today, completedAt: now.AddDays(-9)));

        // Completed renewal at now - 2 days (matches ApplyRenewalAndCureAgreementAsync: Status = Approved, ReviewedAt = now)
        var renewalCompletedAt = now.AddDays(-2);
        db.RentalRenewals.Add(new RentalRenewal
        {
            Id = 1,
            AgreementId = agreement.Id,
            RequestedBy = agreement.CustomerId,
            OldEndDate = agreement.EndDate,
            RequestedEndDate = agreement.EndDate.AddMonths(3),
            ApprovedEndDate = agreement.EndDate.AddMonths(3),
            OldMonthlyRate = agreement.MonthlyRateSnapshot,
            NewMonthlyRate = agreement.MonthlyRateSnapshot,
            Status = RenewalStatusConstants.Approved,
            CreatedAt = now.AddDays(-3),
            ReviewedAt = renewalCompletedAt
        });
        agreement.EndDate = agreement.EndDate.AddMonths(3);
        await db.SaveChangesAsync();

        var service = CreateRentalService(db, new RentalSettings { MaxTransfersPerAgreement = 2 });

        // Preview resets to 0 / 2
        var previewAfterRenewal = await service.GetTransferPreviewAsync(
            agreement.CustomerId, agreement.Id, requestedFacilityId: 1, requestedUnitTypeId: 2, moveOutDate: today, CancellationToken.None);
        Assert.Equal(0, previewAfterRenewal.TransferCount);
        Assert.Equal(2, previewAfterRenewal.MaxTransfers);
        Assert.True(previewAfterRenewal.CanTransfer);

        // Create succeeds in new period (1st transfer of new period)
        var newPeriodTransfer = await service.RequestUnitTransferAsync(
            agreement.CustomerId,
            agreement.Id,
            new CreateTransferRequest(2, 1, today.AddDays(2), today.AddDays(3), "First transfer in renewed period", AcceptFeeQuote: true),
            CancellationToken.None);
        Assert.NotNull(newPeriodTransfer);

        var createdEntity = await db.UnitTransferRequests.FirstAsync(t => t.Id == newPeriodTransfer.Id);
        createdEntity.Status = TransferRequestStatusConstants.Completed;
        createdEntity.CompletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        // Now preview shows 1 / 2 (only the post-renewal transfer is counted)
        var previewAfterOneNewTransfer = await service.GetTransferPreviewAsync(
            agreement.CustomerId, agreement.Id, requestedFacilityId: 1, requestedUnitTypeId: 2, moveOutDate: today, CancellationToken.None);
        Assert.Equal(1, previewAfterOneNewTransfer.TransferCount);
        Assert.True(previewAfterOneNewTransfer.CanTransfer);
    }

    [Fact]
    public async Task OperationsUpsertTransferLimits_AppliesImmediatelyWithoutRestart_SupportsSameDayAndScheduledVersions_AndLogsAudit()
    {
        using var db = CreateDbContext();
        var (agreement, fromUnit, today, now) = await SeedAgreementAsync(db);

        db.Users.Add(new User
        {
            Id = 500,
            Email = "ops.limits@test.local",
            PasswordHash = "x",
            Status = UserStatusConstants.Active,
            CreatedAt = now,
            UpdatedAt = now
        });

        // Customer has already consumed 2 completed transfers (default RentalSettings limit = 2)
        db.UnitTransferRequests.AddRange(
            BuildTransfer(1, agreement.Id, fromUnit.Id, agreement.CustomerId, TransferRequestStatusConstants.Completed, now.AddDays(-10), today, completedAt: now.AddDays(-9)),
            BuildTransfer(2, agreement.Id, fromUnit.Id, agreement.CustomerId, TransferRequestStatusConstants.Completed, now.AddDays(-5), today, completedAt: now.AddDays(-4)));
        await db.SaveChangesAsync();

        var rentalSettings = new RentalSettings
        {
            MaxTransfersPerAgreement = 2,
            MaxTransferReschedules = 2,
            MaxTransferTransitDays = 7,
            TransferRescheduleCutoffHours = 24
        };
        var opsService = new BusinessOperationsService(db, rentalOptions: Options.Create(rentalSettings));
        var rentalService = CreateRentalService(db, rentalSettings);

        // 1. Before any PolicyVersion row -> falls back to app_settings_default (2)
        var initial = await opsService.GetTransferLimitsAsync(today);
        Assert.Equal(TransferLimitsPolicyConstants.SourceAppSettingsDefault, initial.Source);
        Assert.Equal(2, initial.MaxTransfersPerAgreement);
        Assert.Empty(initial.Versions);

        var blockedPreview = await rentalService.GetTransferPreviewAsync(
            agreement.CustomerId, agreement.Id, 1, 2, today, CancellationToken.None);
        Assert.False(blockedPreview.CanTransfer);
        Assert.Equal(2, blockedPreview.MaxTransfers);

        // 2. Validation checks: missing reason, out-of-range limit, invalid dates
        var missingReasonEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            opsService.UpsertTransferLimitsAsync(new OperationsUpsertTransferLimitsRequest { MaxTransfersPerAgreement = 4, Reason = "  " }, 500));
        Assert.Equal(OperationsErrors.TransferLimitReasonRequired.Code, missingReasonEx.Error.Code);

        var outOfRangeEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            opsService.UpsertTransferLimitsAsync(new OperationsUpsertTransferLimitsRequest { MaxTransfersPerAgreement = 101, Reason = "Too high" }, 500));
        Assert.Equal(OperationsErrors.InvalidTransferLimitValue.Code, outOfRangeEx.Error.Code);

        var badDatesEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            opsService.UpsertTransferLimitsAsync(new OperationsUpsertTransferLimitsRequest
            {
                MaxTransfersPerAgreement = 3,
                ValidFrom = today.AddDays(5),
                ValidTo = today.AddDays(5),
                Reason = "Bad range"
            }, 500));
        Assert.Equal(OperationsErrors.InvalidDates.Code, badDatesEx.Error.Code);

        // 3. Operations raises MaxTransfersPerAgreement from 2 -> 4 (omitting optional fields preserves 2 / 7 / 24)
        var updated = await opsService.UpsertTransferLimitsAsync(new OperationsUpsertTransferLimitsRequest
        {
            MaxTransfersPerAgreement = 4,
            ValidFrom = today,
            Reason = "Mở rộng lượt chuyển kho mùa cao điểm"
        }, 500);

        Assert.Equal(TransferLimitsPolicyConstants.SourcePolicyVersion, updated.Source);
        Assert.Equal(4, updated.MaxTransfersPerAgreement);
        Assert.Equal(2, updated.MaxTransferReschedules);
        Assert.Equal(7, updated.MaxTransferTransitDays);
        Assert.Equal(24, updated.TransferRescheduleCutoffHours);
        Assert.Equal("Mở rộng lượt chuyển kho mùa cao điểm", updated.LastUpdatedReason);
        Assert.Single(updated.Versions);
        Assert.Single(updated.AuditHistory);
        Assert.Contains("Mở rộng lượt chuyển kho mùa cao điểm", updated.AuditHistory[0].NewValues);

        // Immediately effective in CustomerRentalService without rebuilding service / restarting API!
        var unlockedPreview = await rentalService.GetTransferPreviewAsync(
            agreement.CustomerId, agreement.Id, 1, 2, today, CancellationToken.None);
        Assert.True(unlockedPreview.CanTransfer);
        Assert.Equal(4, unlockedPreview.MaxTransfers);

        // 4. Same-day update updates existing row in place (no overlap error!) to MaxTransfers=3, MaxTransitDays=3
        var sameDayUpdated = await opsService.UpsertTransferLimitsAsync(new OperationsUpsertTransferLimitsRequest
        {
            MaxTransfersPerAgreement = 3,
            MaxTransferTransitDays = 3,
            ValidFrom = today,
            Reason = "Điều chỉnh lại còn 3 lần và 3 ngày trung chuyển"
        }, 500);
        Assert.Single(sameDayUpdated.Versions);
        Assert.Equal(3, sameDayUpdated.MaxTransfersPerAgreement);
        Assert.Equal(3, sameDayUpdated.MaxTransferTransitDays);
        Assert.Equal(2, sameDayUpdated.AuditHistory.Count);
        Assert.Equal(AuditActionConstants.Update, sameDayUpdated.AuditHistory[0].Action);

        // Exceeding new dynamic transit days (4 > 3) returns dynamic message containing "3 days"
        var transitEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            rentalService.RequestUnitTransferAsync(
                agreement.CustomerId, agreement.Id,
                new CreateTransferRequest(2, 1, today.AddDays(1), today.AddDays(5), "Too long transit", AcceptFeeQuote: true),
                CancellationToken.None));
        Assert.Equal(RentalErrors.InvalidTransferSchedule.Code, transitEx.Error.Code);
        Assert.Contains("3 days", transitEx.Error.Description);

        // 5. Schedule a future version effective today+10 -> closes previous row cleanly at ValidTo = today+10
        var scheduled = await opsService.UpsertTransferLimitsAsync(new OperationsUpsertTransferLimitsRequest
        {
            MaxTransfersPerAgreement = 5,
            ValidFrom = today.AddDays(10),
            Reason = "Lộ trình quý tới"
        }, 500);
        Assert.Equal(2, scheduled.Versions.Count);
        Assert.Equal(5, scheduled.MaxTransfersPerAgreement);
        var currentTodayAfterSchedule = await opsService.GetTransferLimitsAsync(today);
        Assert.Equal(3, currentTodayAfterSchedule.MaxTransfersPerAgreement);
        Assert.Equal(today.AddDays(10), currentTodayAfterSchedule.ValidTo);

        // Overlapping a second future open-ended version starting at today+5 conflicts with [today+10, null)
        var overlapEx = await Assert.ThrowsAsync<AppConflictException>(() =>
            opsService.UpsertTransferLimitsAsync(new OperationsUpsertTransferLimitsRequest
            {
                MaxTransfersPerAgreement = 6,
                ValidFrom = today.AddDays(5),
                ValidTo = null,
                Reason = "Trùng lịch tương lai"
            }, 500));
        Assert.Equal(OperationsErrors.PolicyPeriodOverlaps.Code, overlapEx.Error.Code);

        // 6. Setting MaxTransfersPerAgreement = 0 immediately disables transfers with dynamic message
        await opsService.UpsertTransferLimitsAsync(new OperationsUpsertTransferLimitsRequest
        {
            MaxTransfersPerAgreement = 0,
            ValidFrom = today,
            ValidTo = today.AddDays(10),
            Reason = "Tạm khóa chuyển kho để bảo trì"
        }, 500);
        var zeroPreview = await rentalService.GetTransferPreviewAsync(
            agreement.CustomerId, agreement.Id, 1, 2, today, CancellationToken.None);
        Assert.False(zeroPreview.CanTransfer);
        Assert.Equal(0, zeroPreview.MaxTransfers);
        Assert.Contains("0 lần", zeroPreview.DisabledReason);

        var zeroEx = await Assert.ThrowsAsync<AppConflictException>(() =>
            rentalService.RequestUnitTransferAsync(
                agreement.CustomerId, agreement.Id,
                new CreateTransferRequest(2, 1, today.AddDays(1), today.AddDays(2), "Attempt while 0", AcceptFeeQuote: true),
                CancellationToken.None));
        Assert.Equal(RentalErrors.TransferLimitReached.Code, zeroEx.Error.Code);
        Assert.Contains("0 lần", zeroEx.Error.Description);
    }

    [Fact]
    public async Task TransferLimitsHttpEndpoints_EnforceOperationsOnlyWrite_AndOperationsOrManagerRead()
    {
        var jsonOpts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        await using var factory = new Phase3Group1WebFactory();
        await factory.SeedBaselineAsync();

        var now = DateTimeOffset.UtcNow;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ThreeKnightStorageDbContext>();
            var pwHash = BCrypt.Net.BCrypt.HashPassword("Pass@123");

            if (!await db.Roles.AnyAsync(r => r.Code == RoleConstants.SystemAdministrator))
                db.Roles.Add(new Role { Id = 4, Code = RoleConstants.SystemAdministrator, DisplayName = "System Administrator" });
            if (!await db.Roles.AnyAsync(r => r.Code == RoleConstants.BusinessOperationsManager))
                db.Roles.Add(new Role { Id = 5, Code = RoleConstants.BusinessOperationsManager, DisplayName = "Business Operations Manager" });

            db.Users.AddRange(
                new User { Id = 98, Email = "ops.tl@test.local", PhoneNumber = "0909000298", PasswordHash = pwHash, Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
                new User { Id = 99, Email = "admin.tl@test.local", PhoneNumber = "0909000299", PasswordHash = pwHash, Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now });
            db.UserRoles.AddRange(
                new UserRole { UserId = 98, RoleId = 5, GrantedAt = now },
                new UserRole { UserId = 99, RoleId = 4, GrantedAt = now });
            await db.SaveChangesAsync();
        }

        var client = factory.CreateClient();
        async Task<string> LoginAsync(string email)
        {
            var resp = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = email, Password = "Pass@123" });
            resp.EnsureSuccessStatusCode();
            return (await resp.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(jsonOpts))!.Data!.AccessToken;
        }

        var opsToken = await LoginAsync("ops.tl@test.local");
        var mgrToken = await LoginAsync("mgr1@test.local");
        var adminToken = await LoginAsync("admin.tl@test.local");
        var staffToken = await LoginAsync("staff1@test.local");
        var custToken = await LoginAsync("cust1@test.local");

        // 1. Operations Manager can GET & PUT
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opsToken);
        var putResp = await client.PutAsJsonAsync("/api/v1/operations/policies/transfer-limits", new OperationsUpsertTransferLimitsRequest
        {
            MaxTransfersPerAgreement = 5,
            MaxTransferReschedules = 3,
            MaxTransferTransitDays = 10,
            TransferRescheduleCutoffHours = 12,
            Reason = "Cập nhật chính sách chuyển kho qua UI"
        });
        putResp.EnsureSuccessStatusCode();
        var updated = (await putResp.Content.ReadFromJsonAsync<ApiResponse<OperationsTransferLimitsOverviewDto>>(jsonOpts))!.Data!;
        Assert.Equal(5, updated.MaxTransfersPerAgreement);
        Assert.Equal(3, updated.MaxTransferReschedules);
        Assert.Equal(10, updated.MaxTransferTransitDays);
        Assert.Equal(12, updated.TransferRescheduleCutoffHours);

        // 2. Facility Manager can GET (read-only) but is FORBIDDEN on PUT
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", mgrToken);
        var mgrGet = await client.GetFromJsonAsync<ApiResponse<OperationsTransferLimitsOverviewDto>>("/api/operations/policies/transfer-limits", jsonOpts);
        Assert.Equal(5, mgrGet!.Data!.MaxTransfersPerAgreement);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/operations/policies/transfer-limits",
            new OperationsUpsertTransferLimitsRequest { MaxTransfersPerAgreement = 1, Reason = "Nope" })).StatusCode);

        // 3. System Administrator, Staff, and Customer are FORBIDDEN on both GET and PUT
        foreach (var forbiddenToken in new[] { adminToken, staffToken, custToken })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", forbiddenToken);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/operations/policies/transfer-limits")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/operations/policies/transfer-limits",
                new OperationsUpsertTransferLimitsRequest { MaxTransfersPerAgreement = 1, Reason = "Nope" })).StatusCode);
        }
    }
}
