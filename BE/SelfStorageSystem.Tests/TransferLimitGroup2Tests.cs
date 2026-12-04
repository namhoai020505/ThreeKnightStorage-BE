using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SelfStorageSystem.Application.Settings;
using SelfStorageSystem.Contracts.Customer.Rentals;
using SelfStorageSystem.Domain.Constants;
using SelfStorageSystem.Domain.Entities;
using SelfStorageSystem.Domain.Errors;
using SelfStorageSystem.Domain.Exceptions;
using SelfStorageSystem.Infrastructure.Persistence;
using SelfStorageSystem.Infrastructure.Services;

namespace SelfStorageSystem.Tests;

public class TransferLimitGroup2Tests
{
    private static SelfStorageDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<SelfStorageDbContext>()
            .UseInMemoryDatabase($"TransferG2_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static CustomerRentalService CreateRentalService(
        SelfStorageDbContext db,
        RentalSettings? rentalSettings = null) =>
        new(
            db,
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new JwtSettings
            {
                Secret = "UnitTransferGroup2SecretKey_AtLeast32Chars!!",
                Issuer = "SelfStorageSystem",
                Audience = "SelfStorageSystem.Api"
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
        SelfStorageDbContext db,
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
}
