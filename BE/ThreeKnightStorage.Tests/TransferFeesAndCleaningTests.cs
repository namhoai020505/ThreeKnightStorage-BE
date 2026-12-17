using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Auth;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Customer.Payments;
using ThreeKnightStorage.Contracts.Customer.Rentals;
using ThreeKnightStorage.Contracts.Manager;
using ThreeKnightStorage.Contracts.Operations;
using ThreeKnightStorage.Contracts.Staff;
using ThreeKnightStorage.Domain.Common;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;
using Xunit;

namespace ThreeKnightStorage.Tests;

public class TransferFeesAndCleaningTests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private static ThreeKnightStorageDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase($"TransferFees_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static CustomerRentalService CreateRentalService(ThreeKnightStorageDbContext db) =>
        new(
            db,
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new JwtSettings
            {
                Secret = "TransferFeeTestsSecretKey_AtLeast32Chars!",
                Issuer = "ThreeKnightStorage",
                Audience = "ThreeKnightStorage.Api"
            }),
            NullLogger<CustomerRentalService>.Instance,
            Options.Create(new RentalSettings { MaxTransfersPerAgreement = 2 }),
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

    private static CustomerPaymentService CreatePaymentService(ThreeKnightStorageDbContext db) =>
        new(
            db,
            Mock.Of<IEmailService>(),
            Options.Create(new PaymentSettings
            {
                SePay = new SePayConfig { InvoicePrefix = "DH", ApiKey = "Test_SePay_Key_1234567890!" },
                VietQr = new VietQrConfig
                {
                    BaseUrl = "https://vietqr.app/img",
                    BankCode = "MBBank",
                    AccountNo = "0001234567",
                    AccountName = "SELF STORAGE TEST"
                }
            }),
            NullLogger<CustomerPaymentService>.Instance,
            Options.Create(new RentalSettings { MaxTransfersPerAgreement = 2 }));

    private static FacilityManagerService CreateManagerService(ThreeKnightStorageDbContext db) =>
        new(db, NullLogger<FacilityManagerService>.Instance);

    private static FacilityStaffService CreateStaffService(ThreeKnightStorageDbContext db) =>
        new(db, Options.Create(new PaymentSettings { SePay = new SePayConfig { InvoicePrefix = "DH" } }));

    private static BusinessOperationsService CreateOpsService(ThreeKnightStorageDbContext db) =>
        new(db);

    private static async Task<(
        User Admin,
        User Customer,
        User Manager,
        User Staff,
        RentalAgreement Agreement,
        StorageUnit FromUnit,
        StorageUnit SameFacUnit,
        StorageUnit CrossFacLargeUnit)> SeedFeeScenarioAsync(
        ThreeKnightStorageDbContext db,
        bool? basicCleaningIncluded,
        decimal? processingFeeAmount = 150_000m,
        decimal? smallUnitCleaningFee = null,
        decimal? largeUnitCleaningFee = null)
    {
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        var admin = new User { Id = 1, Email = "admin@fees.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var customer = new User { Id = 10, Email = "cust@fees.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var staff = new User { Id = 20, Email = "staff@fees.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var manager = new User { Id = 30, Email = "mgr@fees.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        db.Users.AddRange(admin, customer, staff, manager);

        db.CustomerProfiles.Add(new CustomerProfile { UserId = 10, FullName = "Customer Fee", CreatedAt = now, UpdatedAt = now });
        db.EmployeeProfiles.AddRange(
            new EmployeeProfile { UserId = 20, EmployeeCode = "STF-F", FullName = "Staff Fee", EmploymentStatus = "active", CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 30, EmployeeCode = "MGR-F", FullName = "Manager Fee", EmploymentStatus = "active", CreatedAt = now, UpdatedAt = now });

        db.Facilities.AddRange(
            new Facility { Id = 1, Code = "F1", Name = "Hub 1", AddressLine = "Addr 1", City = "HCMC", Timezone = "Asia/Ho_Chi_Minh", Status = FacilityStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new Facility { Id = 2, Code = "F2", Name = "Hub 2", AddressLine = "Addr 2", City = "HCMC", Timezone = "Asia/Ho_Chi_Minh", Status = FacilityStatusConstants.Active, CreatedAt = now, UpdatedAt = now });

        db.StaffFacilityAssignments.AddRange(
            new StaffFacilityAssignment { Id = 1, EmployeeId = 20, FacilityId = 1, AssignmentRole = StaffAssignmentRoles.FacilityStaff, StartsAt = now.AddDays(-5) },
            new StaffFacilityAssignment { Id = 2, EmployeeId = 30, FacilityId = 1, AssignmentRole = StaffAssignmentRoles.FacilityManager, StartsAt = now.AddDays(-5) },
            new StaffFacilityAssignment { Id = 3, EmployeeId = 30, FacilityId = 2, AssignmentRole = StaffAssignmentRoles.FacilityManager, StartsAt = now.AddDays(-5) });

        var utSmall = new UnitType { Id = 1, Code = "SM", Name = "Small 3m2", WidthM = 1.5m, LengthM = 2m, HeightM = 2.5m, AreaM2 = 3m, VolumeM3 = 7.5m, IsActive = true, CreatedAt = now, UpdatedAt = now };
        var utLarge = new UnitType { Id = 2, Code = "LG", Name = "Large 8m2", WidthM = 2m, LengthM = 4m, HeightM = 2.5m, AreaM2 = 8m, VolumeM3 = 20m, IsActive = true, CreatedAt = now, UpdatedAt = now };
        db.UnitTypes.AddRange(utSmall, utLarge);

        db.FacilityRates.AddRange(
            new FacilityRate { Id = 1, FacilityId = 1, UnitTypeId = 1, MonthlyRate = 1_000_000m, DepositAmount = 1_000_000m, BookingFee = 0m, ValidFrom = today.AddDays(-30), CreatedAt = now },
            new FacilityRate { Id = 2, FacilityId = 2, UnitTypeId = 1, MonthlyRate = 1_000_000m, DepositAmount = 1_000_000m, BookingFee = 0m, ValidFrom = today.AddDays(-30), CreatedAt = now },
            new FacilityRate { Id = 3, FacilityId = 2, UnitTypeId = 2, MonthlyRate = 1_000_000m, DepositAmount = 1_000_000m, BookingFee = 0m, ValidFrom = today.AddDays(-30), CreatedAt = now });

        var policyContent = basicCleaningIncluded.HasValue
            ? JsonSerializer.Serialize(new { minimum_months = 1, billing_cycle = "monthly", basic_cleaning_included = basicCleaningIncluded.Value })
            : """{"minimum_months":1,"billing_cycle":"monthly"}""";

        db.PolicyVersions.Add(new PolicyVersion
        {
            Id = 1,
            PolicyType = "rental_terms",
            Version = "2026.2",
            Content = policyContent,
            ValidFrom = today.AddDays(-30),
            CreatedAt = now
        });

        long ruleId = 1;
        if (processingFeeAmount.HasValue)
        {
            db.FeeRules.Add(new FeeRule
            {
                Id = ruleId++,
                FacilityId = null,
                Code = OperationsConstants.CrossFacilityProcessingFeeCode,
                FeeType = FeeRuleTypeConstants.TransferProcessingFee,
                CalculationMethod = OperationsConstants.FlatCalculationMethod,
                Amount = processingFeeAmount.Value,
                Conditions = """{"scope":"cross_facility"}""",
                ValidFrom = today.AddDays(-10),
                IsActive = true,
                CreatedBy = admin.Id,
                CreatedAt = now
            });
        }

        if (smallUnitCleaningFee.HasValue)
        {
            db.FeeRules.Add(new FeeRule
            {
                Id = ruleId++,
                FacilityId = null,
                Code = $"{OperationsConstants.OldUnitCleaningFeeCodePrefix}1",
                FeeType = FeeRuleTypeConstants.CleaningFee,
                CalculationMethod = OperationsConstants.FlatCalculationMethod,
                Amount = smallUnitCleaningFee.Value,
                Conditions = """{"unit_type_id":1}""",
                ValidFrom = today.AddDays(-10),
                IsActive = true,
                CreatedBy = admin.Id,
                CreatedAt = now
            });
        }

        if (largeUnitCleaningFee.HasValue)
        {
            db.FeeRules.Add(new FeeRule
            {
                Id = ruleId++,
                FacilityId = null,
                Code = $"{OperationsConstants.OldUnitCleaningFeeCodePrefix}2",
                FeeType = FeeRuleTypeConstants.CleaningFee,
                CalculationMethod = OperationsConstants.FlatCalculationMethod,
                Amount = largeUnitCleaningFee.Value,
                Conditions = """{"unit_type_id":2}""",
                ValidFrom = today.AddDays(-10),
                IsActive = true,
                CreatedBy = admin.Id,
                CreatedAt = now
            });
        }

        var fromUnit = new StorageUnit { Id = 101, FacilityId = 1, UnitTypeId = 1, UnitCode = "F1-S01", FloorLabel = "1", ZoneLabel = "A", PhysicalStatus = StorageUnitStatusConstants.Occupied, IsListed = true, CreatedAt = now, UpdatedAt = now };
        var sameFacUnit = new StorageUnit { Id = 102, FacilityId = 1, UnitTypeId = 1, UnitCode = "F1-S02", FloorLabel = "1", ZoneLabel = "A", PhysicalStatus = StorageUnitStatusConstants.Available, IsListed = true, CreatedAt = now, UpdatedAt = now };
        var crossFacSmall = new StorageUnit { Id = 201, FacilityId = 2, UnitTypeId = 1, UnitCode = "F2-S01", FloorLabel = "1", ZoneLabel = "B", PhysicalStatus = StorageUnitStatusConstants.Available, IsListed = true, CreatedAt = now, UpdatedAt = now };
        var crossFacLarge = new StorageUnit { Id = 202, FacilityId = 2, UnitTypeId = 2, UnitCode = "F2-L01", FloorLabel = "1", ZoneLabel = "B", PhysicalStatus = StorageUnitStatusConstants.Available, IsListed = true, CreatedAt = now, UpdatedAt = now };
        db.StorageUnits.AddRange(fromUnit, sameFacUnit, crossFacSmall, crossFacLarge);

        var agreement = new RentalAgreement
        {
            Id = 500,
            AgreementNo = "AGR-FEE-500",
            ReservationId = 400,
            CustomerId = 10,
            FacilityId = 1,
            PolicyVersionId = 1,
            StartDate = today.AddDays(-5),
            EndDate = today.AddDays(55),
            MonthlyRateSnapshot = 1_000_000m,
            DepositSnapshot = 1_000_000m,
            DepositBalance = 1_000_000m,
            Status = RentalAgreementStatusConstants.Active,
            CheckedInAt = now.AddDays(-5),
            CreatedAt = now.AddDays(-5),
            UpdatedAt = now
        };
        db.RentalAgreements.Add(agreement);

        db.UnitAllocations.Add(new UnitAllocation
        {
            Id = 600,
            AgreementId = 500,
            StorageUnitId = 101,
            AllocationKind = AllocationKindConstants.Rental,
            AllocationStartDate = today.AddDays(-5),
            AllocationEndDate = today.AddDays(55),
            Status = AllocationStatusConstants.Active,
            CreatedAt = now.AddDays(-5)
        });

        await db.SaveChangesAsync();
        return (admin, customer, manager, staff, agreement, fromUnit, sameFacUnit, crossFacLarge);
    }

    [Fact]
    public async Task AdminTransferProcessingFee_Default150k_AllowsAnyNonNegativeAmountAbove200k_RequiresReasonAndAuditLog()
    {
        await using var db = CreateDbContext();
        var data = await SeedFeeScenarioAsync(db, basicCleaningIncluded: true, processingFeeAmount: 150_000m);
        var ops = CreateOpsService(db);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var overviewBefore = await ops.GetTransferFeeOverviewAsync();
        Assert.NotEmpty(overviewBefore.ProcessingFees);
        Assert.Equal(150_000m, overviewBefore.ProcessingFees.First().Amount);

        var exNegative = await Assert.ThrowsAnyAsync<Exception>(() =>
            ops.UpsertTransferProcessingFeeAsync(new AdminUpsertTransferProcessingFeeRequest
            {
                Amount = -1m,
                ValidFrom = today.AddDays(5),
                Reason = "Negative invalid",
                IsActive = true
            }, data.Admin.Id));
        var errNeg = Assert.IsAssignableFrom<IHasAppError>(exNegative).Error;
        Assert.Equal(OperationsErrors.InvalidRequest.Code, errNeg.Code);
        Assert.Equal(ErrorType.Validation, errNeg.Type);

        var exNoReason = await Assert.ThrowsAnyAsync<Exception>(() =>
            ops.UpsertTransferProcessingFeeAsync(new AdminUpsertTransferProcessingFeeRequest
            {
                Amount = 250_000m,
                ValidFrom = today.AddDays(5),
                Reason = "   ",
                IsActive = true
            }, data.Admin.Id));
        Assert.Equal(OperationsErrors.FeeChangeReasonRequired.Code, Assert.IsAssignableFrom<IHasAppError>(exNoReason).Error.Code);

        // Close open-ended current rule at cutover date today+5 before adding next non-overlapping schedule
        var currentRule = await db.FeeRules.AsNoTracking().SingleAsync(r => r.Code == OperationsConstants.CrossFacilityProcessingFeeCode);
        await ops.UpsertTransferProcessingFeeAsync(new AdminUpsertTransferProcessingFeeRequest
        {
            Id = currentRule.Id,
            Amount = currentRule.Amount!.Value,
            ValidFrom = currentRule.ValidFrom,
            ValidTo = today.AddDays(5),
            Reason = "Close current window prior to scheduled increase",
            IsActive = true
        }, data.Admin.Id);

        var saved = await ops.UpsertTransferProcessingFeeAsync(new AdminUpsertTransferProcessingFeeRequest
        {
            Amount = 350_000m,
            ValidFrom = today.AddDays(5),
            ValidTo = null,
            Reason = "Adjust processing cost for inflation",
            IsActive = true
        }, data.Admin.Id);

        Assert.Equal(350_000m, saved.Amount);
        Assert.Equal("Adjust processing cost for inflation", saved.Reason);

        var previousRule = await db.FeeRules.AsNoTracking().SingleAsync(r => r.Amount == 150_000m);
        Assert.Equal(today.AddDays(5), previousRule.ValidTo);

        var audit = await db.AuditLogs.OrderByDescending(a => a.Id).FirstAsync();
        Assert.Equal(data.Admin.Id, audit.ActorUserId);
        Assert.Contains("Adjust processing cost for inflation", audit.NewValues);
        Assert.Contains("350000", audit.NewValues);
    }

    [Fact]
    public async Task TransferProcessingFee_AppliesOnlyCrossFacility_ZeroSameFacility_ZeroShippingFee()
    {
        await using var db = CreateDbContext();
        var data = await SeedFeeScenarioAsync(db, basicCleaningIncluded: true, processingFeeAmount: 150_000m);
        var rentals = CreateRentalService(db);
        var moveOut = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);

        var sameFacPreview = await rentals.GetTransferPreviewAsync(data.Customer.Id, data.Agreement.Id, requestedFacilityId: 1, requestedUnitTypeId: 1, moveOutDate: moveOut);
        Assert.False(sameFacPreview.IsCrossFacility);
        Assert.Equal(0m, sameFacPreview.ProcessingFee);
        Assert.Equal(0m, sameFacPreview.CleaningFee);
        Assert.Equal(0m, sameFacPreview.ShippingFee);

        var sameFacCreated = await rentals.RequestUnitTransferAsync(
            data.Customer.Id,
            data.Agreement.Id,
            new CreateTransferRequest(1, 1, moveOut, moveOut.AddDays(1), "Same facility closer dock", AcceptFeeQuote: true));
        Assert.Equal(0m, sameFacCreated.ProcessingFee);
        Assert.Equal(0m, sameFacCreated.ShippingFee);

        await rentals.CancelTransferRequestAsync(data.Customer.Id, sameFacCreated.Id);

        var crossPreview = await rentals.GetTransferPreviewAsync(data.Customer.Id, data.Agreement.Id, requestedFacilityId: 2, requestedUnitTypeId: 2, moveOutDate: moveOut);
        Assert.True(crossPreview.IsCrossFacility);
        Assert.Equal(150_000m, crossPreview.ProcessingFee);
        Assert.Equal(0m, crossPreview.ShippingFee);
        Assert.Contains(crossPreview.FeeLines!, l => l.FeeCategory == "shipping_fee" && l.Amount == 0m);
        Assert.Contains(crossPreview.FeeLines!, l => l.FeeCategory == "processing_fee" && l.Amount == 150_000m);
    }

    [Fact]
    public async Task TransferFee_EffectiveDateLookupAndNonRetroactiveSnapshot()
    {
        await using var db = CreateDbContext();
        var data = await SeedFeeScenarioAsync(db, basicCleaningIncluded: false, processingFeeAmount: 150_000m, smallUnitCleaningFee: 65_000m);
        var ops = CreateOpsService(db);
        var rentals = CreateRentalService(db);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var submittedEarly = await rentals.RequestUnitTransferAsync(
            data.Customer.Id,
            data.Agreement.Id,
            new CreateTransferRequest(2, 2, today.AddDays(4), today.AddDays(5), "Early transfer submission", AcceptFeeQuote: true));

        Assert.Equal(150_000m, submittedEarly.ProcessingFee);
        Assert.Equal(65_000m, submittedEarly.CleaningFee);

        // Close existing open-ended rules at cutover today+10, then schedule new fees effective at today+10
        var existingProc = await db.FeeRules.AsNoTracking().SingleAsync(r => r.Code == OperationsConstants.CrossFacilityProcessingFeeCode);
        await ops.UpsertTransferProcessingFeeAsync(new AdminUpsertTransferProcessingFeeRequest
        {
            Id = existingProc.Id,
            Amount = existingProc.Amount!.Value,
            ValidFrom = existingProc.ValidFrom,
            ValidTo = today.AddDays(10),
            Reason = "End existing window at today+10",
            IsActive = true
        }, data.Admin.Id);

        var existingClean = await db.FeeRules.AsNoTracking().SingleAsync(r => r.Code == $"{OperationsConstants.OldUnitCleaningFeeCodePrefix}1");
        await ops.UpsertOldUnitCleaningFeeAsync(new AdminUpsertOldUnitCleaningFeeRequest
        {
            Id = existingClean.Id,
            UnitTypeId = 1,
            Amount = existingClean.Amount!.Value,
            ValidFrom = existingClean.ValidFrom,
            ValidTo = today.AddDays(10),
            Reason = "End existing cleaning window at today+10",
            IsActive = true
        }, data.Admin.Id);

        await ops.UpsertTransferProcessingFeeAsync(new AdminUpsertTransferProcessingFeeRequest
        {
            Amount = 195_000m,
            ValidFrom = today.AddDays(10),
            Reason = "New year rate schedule",
            IsActive = true
        }, data.Admin.Id);

        await ops.UpsertOldUnitCleaningFeeAsync(new AdminUpsertOldUnitCleaningFeeRequest
        {
            UnitTypeId = 1,
            Amount = 95_000m,
            ValidFrom = today.AddDays(10),
            Reason = "Updated cleaning contractor tariff",
            IsActive = true
        }, data.Admin.Id);

        // Rescheduling submittedEarly to today+10 must NOT alter its frozen snapshot fees
        var rescheduled = await rentals.RescheduleTransferAsync(
            data.Customer.Id,
            submittedEarly.Id,
            new RescheduleTransferRequest(today.AddDays(10), today.AddDays(11)));
        Assert.Equal(150_000m, rescheduled.ProcessingFee);
        Assert.Equal(65_000m, rescheduled.CleaningFee);

        var reloaded = await rentals.GetLatestTransferRequestAsync(data.Customer.Id, data.Agreement.Id);
        Assert.Equal(150_000m, reloaded!.ProcessingFee);
        Assert.Equal(65_000m, reloaded.CleaningFee);

        // Attempting to directly overwrite in-use fee rule must be blocked cleanly
        var inUseRule = await db.FeeRules.FirstAsync(r => r.Code == OperationsConstants.CrossFacilityProcessingFeeCode && r.Amount == 150_000m);
        var exInUse = await Assert.ThrowsAnyAsync<Exception>(() =>
            ops.UpsertTransferProcessingFeeAsync(new AdminUpsertTransferProcessingFeeRequest
            {
                Id = inUseRule.Id,
                Amount = 199_000m,
                ValidFrom = inUseRule.ValidFrom,
                Reason = "Retroactive overwrite attempt",
                IsActive = true
            }, data.Admin.Id));
        Assert.Equal(OperationsErrors.FeeRuleInUse.Code, Assert.IsAssignableFrom<IHasAppError>(exInUse).Error.Code);

        // New request whose moveOutDate is at today+10 receives the new effective fee schedule
        await rentals.CancelTransferRequestAsync(data.Customer.Id, submittedEarly.Id);
        var futurePreview = await rentals.GetTransferPreviewAsync(data.Customer.Id, data.Agreement.Id, requestedFacilityId: 2, requestedUnitTypeId: 2, moveOutDate: today.AddDays(10));
        Assert.Equal(195_000m, futurePreview.ProcessingFee);
        Assert.Equal(95_000m, futurePreview.CleaningFee);
    }

    [Fact]
    public async Task OldUnitCleaningFee_UsesOldUnitType_NotDestinationUnitTypeOrDistance_AndSeparatesInvoiceLines()
    {
        await using var db = CreateDbContext();
        // Old unit has UnitTypeId = 1 (65,000đ); Destination unit has UnitTypeId = 2 (140,000đ)
        var data = await SeedFeeScenarioAsync(db, basicCleaningIncluded: false, processingFeeAmount: 150_000m, smallUnitCleaningFee: 65_000m, largeUnitCleaningFee: 140_000m);
        var rentals = CreateRentalService(db);
        var manager = CreateManagerService(db);
        var moveOut = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);

        var created = await rentals.RequestUnitTransferAsync(
            data.Customer.Id,
            data.Agreement.Id,
            new CreateTransferRequest(2, 2, moveOut, moveOut.AddDays(1), "Move Small -> Large across hubs", AcceptFeeQuote: true));

        Assert.Equal(150_000m, created.ProcessingFee);
        Assert.Equal(65_000m, created.CleaningFee);
        Assert.Equal(0m, created.ShippingFee);
        Assert.Equal(215_000m, created.TotalPaidAmount);

        var approved = await manager.DecideTransferRequestAsync(
            created.Id,
            new ManagerDecideTransferRequest { Decision = ApprovalDecisionConstants.Approved },
            data.Manager.Id,
            isSystemAdmin: false);

        Assert.Equal(TransferRequestStatusConstants.PendingPayment, approved.Status);
        var invoice = await db.Invoices
            .Include(i => i.InvoiceLines)
            .SingleAsync(i => i.BillingPeriod == $"{TransferConstants.BillingPeriodPrefix}{created.Id}");
        Assert.Equal(215_000m, invoice.TotalAmount);
        Assert.Contains(invoice.InvoiceLines, l => l.LineType == InvoiceLineTypeConstants.Fee && l.LineAmount == 150_000m);
        Assert.Contains(invoice.InvoiceLines, l => l.LineType == InvoiceLineTypeConstants.Service && l.LineAmount == 65_000m);
        Assert.DoesNotContain(invoice.InvoiceLines, l => l.Description.Contains("vận chuyển", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task OldUnitCleaningFee_WhenContractIncludesBasicCleaning_IsZeroWithoutDoubleCharge()
    {
        await using var db = CreateDbContext();
        // Even with UnitType=1 cleaning rule configured at 65,000đ, contract includes basic cleaning => must charge 0đ
        var data = await SeedFeeScenarioAsync(db, basicCleaningIncluded: true, processingFeeAmount: 150_000m, smallUnitCleaningFee: 65_000m);
        var rentals = CreateRentalService(db);
        var moveOut = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);

        var preview = await rentals.GetTransferPreviewAsync(data.Customer.Id, data.Agreement.Id, requestedFacilityId: 2, requestedUnitTypeId: 1, moveOutDate: moveOut);
        Assert.Equal(150_000m, preview.ProcessingFee);
        Assert.Equal(0m, preview.CleaningFee);
        Assert.Equal("included_in_contract", preview.CleaningFeePolicyStatus);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task MissingCleaningPolicyOrMissingUnitTypeCleaningFee_Throws422WithNoFallback(bool? basicCleaningIncluded)
    {
        await using var db = CreateDbContext();
        var data = await SeedFeeScenarioAsync(db, basicCleaningIncluded: basicCleaningIncluded, processingFeeAmount: 150_000m, smallUnitCleaningFee: null);
        var rentals = CreateRentalService(db);
        var moveOut = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);

        var expectedCode = basicCleaningIncluded == false
            ? RentalErrors.CleaningFeeNotConfigured.Code
            : RentalErrors.CleaningPolicyNotConfigured.Code;

        var exPreview = await Assert.ThrowsAnyAsync<Exception>(() =>
            rentals.GetTransferPreviewAsync(data.Customer.Id, data.Agreement.Id, requestedFacilityId: 2, requestedUnitTypeId: 1, moveOutDate: moveOut));
        var errPreview = Assert.IsAssignableFrom<IHasAppError>(exPreview).Error;
        Assert.Equal(expectedCode, errPreview.Code);
        Assert.Equal(ErrorType.Validation, errPreview.Type);

        var exCreate = await Assert.ThrowsAnyAsync<Exception>(() =>
            rentals.RequestUnitTransferAsync(
                data.Customer.Id,
                data.Agreement.Id,
                new CreateTransferRequest(1, 2, moveOut, moveOut.AddDays(1), "Transfer when cleaning fee unconfigured", AcceptFeeQuote: true)));
        Assert.Equal(expectedCode, Assert.IsAssignableFrom<IHasAppError>(exCreate).Error.Code);
    }

    [Fact]
    public async Task TicketDamageProposal_FollowsFlow7IssueHandling_WithoutExtraordinaryCleaningTag()
    {
        await using var db = CreateDbContext();
        var data = await SeedFeeScenarioAsync(db, basicCleaningIncluded: true);
        var staffSvc = CreateStaffService(db);
        var mgrSvc = CreateManagerService(db);
        var now = DateTimeOffset.UtcNow;

        var ticket = new SupportTicket
        {
            Id = 900,
            TicketNo = "TKT-DMG-900",
            CustomerId = data.Customer.Id,
            FacilityId = 1,
            AgreementId = data.Agreement.Id,
            StorageUnitId = data.FromUnit.Id,
            Category = TicketCategoryConstants.Unit,
            Priority = TicketPriorityConstants.Normal,
            Subject = "Broken lock inspection",
            Description = "Inspect damaged smart lock on unit F1-S01",
            Status = TicketStatusConstants.Open,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.SupportTickets.Add(ticket);
        await db.SaveChangesAsync();

        var proposalDto = await staffSvc.ProposeTicketChargeAsync(data.Staff.Id, ticket.Id, new StaffProposeChargeRequest(
            Amount: 180_000m,
            Reason: "Hư hỏng ổ khóa",
            Description: "Khách làm gãy chốt khóa cửa kho",
            PhotoUrl: "https://cdn.test/damage-lock-900.jpg",
            ChargeType: "damage"));
        Assert.Equal("pending", proposalDto.Status);
        Assert.Equal("damage", proposalDto.ChargeType);
        Assert.DoesNotContain("[EXTRA_CLEANING]", proposalDto.Description);
        Assert.Empty(await db.Invoices.ToListAsync());

        // Manager approves -> creates Invoice with Damage line referencing TicketChargeProposalId
        var decided = await mgrSvc.DecideChargeProposalAsync(
            proposalDto.Id,
            new ManagerDecideChargeProposalRequest { Decision = ApprovalDecisionConstants.Approved, Reason = "Xác nhận hư hỏng khóa" },
            data.Manager.Id,
            isSystemAdmin: false);

        Assert.Equal(ApprovalDecisionConstants.Approved, decided.Decision);
        Assert.NotNull(decided.GeneratedInvoiceId);
        var inv = await db.Invoices.Include(i => i.InvoiceLines).SingleAsync(i => i.Id == decided.GeneratedInvoiceId!.Value);
        Assert.Equal(180_000m, inv.TotalAmount);
        Assert.Equal(proposalDto.Id, inv.TicketChargeProposalId);
        Assert.Contains(inv.InvoiceLines, l => l.LineType == InvoiceLineTypeConstants.Damage && l.UnitPrice == 180_000m);
    }

    [Fact]
    public async Task TransferFeeCollection_BlockedBeforeCustomerAcceptanceAndManagerApproval()
    {
        await using var db = CreateDbContext();
        var data = await SeedFeeScenarioAsync(db, basicCleaningIncluded: false, processingFeeAmount: 150_000m, smallUnitCleaningFee: 55_000m);
        var rentals = CreateRentalService(db);
        var manager = CreateManagerService(db);
        var payments = CreatePaymentService(db);
        var moveOut = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);

        var created = await rentals.RequestUnitTransferAsync(
            data.Customer.Id,
            data.Agreement.Id,
            new CreateTransferRequest(2, 2, moveOut, moveOut.AddDays(1), "Relocate", AcceptFeeQuote: false));

        // 1. Manager approve fails without customer acceptance
        var exMgr = await Assert.ThrowsAnyAsync<Exception>(() =>
            manager.DecideTransferRequestAsync(created.Id, new ManagerDecideTransferRequest { Decision = ApprovalDecisionConstants.Approved }, data.Manager.Id, isSystemAdmin: false));
        Assert.Equal(ManagerErrors.TransferNotAcceptedByCustomer.Code, Assert.IsAssignableFrom<IHasAppError>(exMgr).Error.Code);

        // 2. Even if a legacy/orphaned invoice exists on DB before acceptance & approval, Checkout and Webhook both refuse collection
        var orphanInv = new Invoice
        {
            Id = 9901,
            InvoiceNo = "INV-XFER-ORPHAN",
            CustomerId = data.Customer.Id,
            AgreementId = data.Agreement.Id,
            BillingPeriod = $"{TransferConstants.BillingPeriodPrefix}{created.Id}",
            IssueDate = DateOnly.FromDateTime(DateTime.UtcNow),
            DueDate = moveOut,
            Currency = PaymentConstants.CurrencyVnd,
            SubtotalAmount = created.TotalPaidAmount,
            TotalAmount = created.TotalPaidAmount,
            Status = InvoiceStatusConstants.Open,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Invoices.Add(orphanInv);
        await db.SaveChangesAsync();

        var exCheckout = await Assert.ThrowsAnyAsync<Exception>(() =>
            payments.CreateCheckoutAsync(data.Customer.Id, new CreateCheckoutRequest { InvoiceId = orphanInv.Id, PaymentMethod = PaymentConstants.MethodBankTransfer }));
        Assert.Equal(RentalErrors.TransferNotApprovedForPayment.Code, Assert.IsAssignableFrom<IHasAppError>(exCheckout).Error.Code);

        var webhookResult = await payments.ProcessSePayWebhookWithResultAsync(new SePayWebhookPayload
        {
            Id = 77001,
            TransferAmount = created.TotalPaidAmount,
            TransferType = "in",
            Content = $"DH{orphanInv.Id}",
            ReferenceCode = "FT-BLOCKED-01"
        });
        Assert.Equal("transfer_blocked_requires_reconciliation", webhookResult.Action);
        Assert.Equal(0m, (await db.Invoices.FindAsync(orphanInv.Id))!.PaidAmount);
        Assert.Equal(1, (await db.RentalAgreements.FindAsync(data.Agreement.Id))!.FacilityId);
        Assert.Single(await db.Refunds.ToListAsync());
    }

    [Fact]
    public async Task AdminTransferFeeEndpoints_EnforceSystemAdminAuthorization_HttpPipeline()
    {
        await using var factory = new Phase3Group1WebFactory();
        await factory.SeedBaselineAsync();

        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ThreeKnightStorageDbContext>();
            var adminRole = new Role { Id = 4, Code = RoleConstants.SystemAdministrator, DisplayName = "Admin" };
            var opsRole = new Role { Id = 5, Code = RoleConstants.BusinessOperationsManager, DisplayName = "Business Operations Manager" };
            var pwHash = BCrypt.Net.BCrypt.HashPassword("Pass@123");
            var adminUser = new User { Id = 99, Email = "admin1@test.local", PhoneNumber = "0909000099", PasswordHash = pwHash, Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
            var opsUser = new User { Id = 98, Email = "ops1@test.local", PhoneNumber = "0909000098", PasswordHash = pwHash, Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
            db.Roles.AddRange(adminRole, opsRole);
            db.Users.AddRange(adminUser, opsUser);
            db.UserRoles.AddRange(
                new UserRole { UserId = 99, RoleId = 4, GrantedAt = now },
                new UserRole { UserId = 98, RoleId = 5, GrantedAt = now });
            db.UnitTypes.Add(new UnitType { Id = 2, Code = "L-DRY", Name = "Large 8m2", WidthM = 2m, LengthM = 4m, HeightM = 2.5m, AreaM2 = 8m, VolumeM3 = 20m, IsActive = true, CreatedAt = now, UpdatedAt = now });
            db.FeeRules.Add(new FeeRule
            {
                Id = 10,
                FacilityId = null,
                Code = OperationsConstants.CrossFacilityProcessingFeeCode,
                FeeType = FeeRuleTypeConstants.TransferProcessingFee,
                CalculationMethod = OperationsConstants.FlatCalculationMethod,
                Amount = 150_000m,
                Conditions = """{"scope":"cross_facility","reason":"Initial baseline"}""",
                ValidFrom = today.AddDays(-5),
                IsActive = true,
                CreatedBy = 98,
                CreatedAt = now
            });
            await db.SaveChangesAsync();
        }

        var client = factory.CreateClient();

        // Anonymous -> 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/operations/pricing/transfer-fees")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/pricing/transfer-fees")).StatusCode);

        // Manager -> 403 on all transfer-fee Operations/alias endpoints
        var mgrLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = "mgr1@test.local", Password = "Pass@123" });
        var mgrToken = (await mgrLogin.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(JsonOpts))!.Data!.AccessToken;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", mgrToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/operations/pricing/transfer-fees")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/operations/pricing/transfer-processing-fee", new
        {
            amount = 160_000m,
            validFrom = today.AddDays(5),
            reason = "Manager should not edit",
            isActive = true
        })).StatusCode);

        // SystemAdministrator -> 403 (strictly separated from Business Operations pricing/fees)
        var adminLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = "admin1@test.local", Password = "Pass@123" });
        adminLogin.EnsureSuccessStatusCode();
        var adminToken = (await adminLogin.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(JsonOpts))!.Data!.AccessToken;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/operations/pricing/transfer-fees")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/admin/pricing/transfer-processing-fee", new
        {
            amount = 160_000m,
            validFrom = today.AddDays(5),
            reason = "Admin should not edit fees after RBAC split",
            isActive = true
        })).StatusCode);

        // BusinessOperationsManager -> 200 & rejects negative values (422), allows configuring > 200k + writes AuditLog
        var opsLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = "ops1@test.local", Password = "Pass@123" });
        opsLogin.EnsureSuccessStatusCode();
        var opsToken = (await opsLogin.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(JsonOpts))!.Data!.AccessToken;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opsToken);

        var negativeAmount = await client.PutAsJsonAsync("/api/operations/pricing/transfer-processing-fee", new
        {
            amount = -1000m,
            validFrom = today.AddDays(5),
            reason = "Negative invalid",
            isActive = true
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, negativeAmount.StatusCode);

        // Close open-ended processing rule at today+5 before adding future fee (verify alias route works for BusinessOperationsManager too)
        await client.PutAsJsonAsync("/api/admin/pricing/transfer-processing-fee", new
        {
            id = 10L,
            amount = 150_000m,
            validFrom = today.AddDays(-5),
            validTo = today.AddDays(5),
            reason = "End initial processing fee window",
            isActive = true
        });

        var updateProc = await client.PutAsJsonAsync("/api/operations/pricing/transfer-processing-fee", new
        {
            amount = 250_000m,
            validFrom = today.AddDays(5),
            reason = "PO tariff adjustment above 200k",
            isActive = true
        });
        updateProc.EnsureSuccessStatusCode();

        var updateClean = await client.PutAsJsonAsync("/api/operations/pricing/cleaning-fees", new
        {
            unitTypeId = 1,
            amount = 80_000m,
            validFrom = today.AddDays(5),
            reason = "Small locker cleaning rate",
            isActive = true
        });
        updateClean.EnsureSuccessStatusCode();

        var overviewResp = await client.GetFromJsonAsync<ApiResponse<AdminTransferFeeOverviewDto>>("/api/operations/pricing/transfer-fees", JsonOpts);
        Assert.Contains(overviewResp!.Data!.ProcessingFees, f => f.Amount == 150_000m);
        Assert.Contains(overviewResp.Data.ProcessingFees, f => f.Amount == 250_000m);
        Assert.Contains(overviewResp.Data.CleaningFees, f => f.UnitTypeId == 1 && f.Amount == 80_000m);
        Assert.True(overviewResp.Data.AuditHistory.Count >= 3);
    }

    [Fact]
    public async Task Option3HybridCleaningPolicy_DryUnitIsZero_SpecializedUnitChargesConfiguredFee_AndDoesNotDoubleCharge()
    {
        await using var db = CreateDbContext();
        var data = await SeedFeeScenarioAsync(db, basicCleaningIncluded: false, processingFeeAmount: 150_000m, smallUnitCleaningFee: 0m, largeUnitCleaningFee: 150_000m);
        var rentals = CreateRentalService(db);
        var moveOut = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);

        // Dry unit (FromUnit = UnitType 1, seeded 0 VND) -> CleaningFee = 0, ProcessingFee = 150k (cross-facility)
        var dryPreview = await rentals.GetTransferPreviewAsync(data.Customer.Id, data.Agreement.Id, requestedFacilityId: 2, requestedUnitTypeId: 2, moveOutDate: moveOut);
        Assert.Equal(0m, dryPreview.CleaningFee);
        Assert.Equal("separate_unit_type_fee", dryPreview.CleaningFeePolicyStatus);
        Assert.Equal(150_000m, dryPreview.ProcessingFee);

        // Specialized cold/climate unit (switch old unit to UnitType 2 seeded 150,000 VND) -> CleaningFee = 150k
        data.FromUnit.UnitTypeId = 2;
        await db.SaveChangesAsync();

        var specializedPreview = await rentals.GetTransferPreviewAsync(data.Customer.Id, data.Agreement.Id, requestedFacilityId: 2, requestedUnitTypeId: 1, moveOutDate: moveOut);
        Assert.Equal(150_000m, specializedPreview.CleaningFee);
        Assert.Equal(150_000m, specializedPreview.ProcessingFee);
    }

    [Fact]
    public async Task MultiMonthMonthlyBilledAgreement_UpgradeTransfer_ChargesOnlyCurrentBillingCycleAndIncludesFormulaNotes()
    {
        await using var db = CreateDbContext();
        var data = await SeedFeeScenarioAsync(db, basicCleaningIncluded: true, processingFeeAmount: 150_000m);
        var rentals = CreateRentalService(db);

        // Configure 12-month monthly-billed agreement: 420k -> 850k (same facility)
        var start = new DateOnly(2026, 12, 18);
        data.Agreement.StartDate = start;
        data.Agreement.EndDate = start.AddMonths(12); // 2027-12-18 (365 days)
        data.Agreement.MonthlyRateSnapshot = 420_000m;
        data.Agreement.DepositSnapshot = 420_000m;
        data.Agreement.DepositBalance = 420_000m;

        var rateFac1Type2 = new FacilityRate
        {
            Id = 99,
            FacilityId = 1,
            UnitTypeId = 2,
            MonthlyRate = 850_000m,
            DepositAmount = 850_000m,
            BookingFee = 0m,
            ValidFrom = start.AddDays(-30),
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.FacilityRates.Add(rateFac1Type2);

        // Initial booking invoice paid only 1 month upfront (420k rent + 420k deposit = 840k)
        db.Invoices.Add(new Invoice
        {
            Id = 9901,
            InvoiceNo = "INV-INIT-9901",
            CustomerId = data.Customer.Id,
            ReservationId = data.Agreement.ReservationId,
            AgreementId = data.Agreement.Id,
            IssueDate = start.AddDays(-1),
            DueDate = start.AddDays(-1),
            Currency = PaymentConstants.CurrencyVnd,
            SubtotalAmount = 840_000m,
            TotalAmount = 840_000m,
            PaidAmount = 840_000m,
            Status = InvoiceStatusConstants.Paid,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        // Preview 1 day before start date (full Month 1 remaining: 2026-12-18 -> 2027-01-18)
        var fullCyclePreview = await rentals.GetTransferPreviewAsync(
            data.Customer.Id,
            data.Agreement.Id,
            requestedFacilityId: 1,
            requestedUnitTypeId: 2,
            moveOutDate: start.AddDays(-1));

        // Must charge exactly 1 month diff (430k) + 430k deposit diff = 860k, NOT 12 months (5,246k + 430k = 5,676k)
        Assert.Equal(430_000m, fullCyclePreview.DiffRentAmount);
        Assert.Equal(430_000m, fullCyclePreview.DiffDepositAmount);
        Assert.Equal(860_000m, fullCyclePreview.TotalRequiredPayment);

        var rentLine = Assert.Single(fullCyclePreview.FeeLines!, l => l.Code == "DIFF_RENT");
        var depositLine = Assert.Single(fullCyclePreview.FeeLines!, l => l.Code == "DIFF_DEPOSIT");
        Assert.False(string.IsNullOrWhiteSpace(rentLine.Notes));
        Assert.Contains("850.000", rentLine.Notes);
        Assert.Contains("420.000", rentLine.Notes);
        Assert.Contains("18/12/2027", rentLine.Notes);
        Assert.False(string.IsNullOrWhiteSpace(depositLine.Notes));
        Assert.Contains("430.000", depositLine.Notes);

        // Mid-cycle move-out (15 days into 31-day cycle -> 16/31 days remaining)
        var midCyclePreview = await rentals.GetTransferPreviewAsync(
            data.Customer.Id,
            data.Agreement.Id,
            requestedFacilityId: 1,
            requestedUnitTypeId: 2,
            moveOutDate: start.AddDays(15));

        var expectedMidCycleRent = decimal.Round(430_000m * 16m / 31m, 0, MidpointRounding.AwayFromZero);
        Assert.Equal(expectedMidCycleRent, midCyclePreview.DiffRentAmount);
        Assert.Equal(expectedMidCycleRent + 430_000m, midCyclePreview.TotalRequiredPayment);
    }

    [Fact]
    public async Task MultiMonthUpfrontPaidAgreement_UpgradeTransfer_ProratesThroughAgreementEndDate()
    {
        await using var db = CreateDbContext();
        var data = await SeedFeeScenarioAsync(db, basicCleaningIncluded: true, processingFeeAmount: 150_000m);
        var rentals = CreateRentalService(db);

        var start = new DateOnly(2026, 12, 18);
        data.Agreement.StartDate = start;
        data.Agreement.EndDate = start.AddDays(90);
        data.Agreement.MonthlyRateSnapshot = 420_000m;
        data.Agreement.DepositSnapshot = 420_000m;
        data.Agreement.DepositBalance = 420_000m;

        db.FacilityRates.Add(new FacilityRate
        {
            Id = 100,
            FacilityId = 1,
            UnitTypeId = 2,
            MonthlyRate = 850_000m,
            DepositAmount = 850_000m,
            BookingFee = 0m,
            ValidFrom = start.AddDays(-30),
            CreatedAt = DateTimeOffset.UtcNow
        });

        // Customer paid all 3 months upfront (3 * 420k + 420k deposit = 1,680k >= 2 * 420k + 420k)
        db.Invoices.Add(new Invoice
        {
            Id = 9902,
            InvoiceNo = "INV-UPFRONT-9902",
            CustomerId = data.Customer.Id,
            ReservationId = data.Agreement.ReservationId,
            AgreementId = data.Agreement.Id,
            IssueDate = start.AddDays(-1),
            DueDate = start.AddDays(-1),
            Currency = PaymentConstants.CurrencyVnd,
            SubtotalAmount = 1_680_000m,
            TotalAmount = 1_680_000m,
            PaidAmount = 1_680_000m,
            Status = InvoiceStatusConstants.Paid,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var preview = await rentals.GetTransferPreviewAsync(
            data.Customer.Id,
            data.Agreement.Id,
            requestedFacilityId: 1,
            requestedUnitTypeId: 2,
            moveOutDate: start);

        // 90 remaining days / 30 = 3 months * 430k = 1,290,000
        Assert.Equal(1_290_000m, preview.DiffRentAmount);
        Assert.Equal(430_000m, preview.DiffDepositAmount);
        Assert.Equal(1_720_000m, preview.TotalRequiredPayment);
    }
}
