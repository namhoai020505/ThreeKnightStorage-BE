using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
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
using ThreeKnightStorage.Contracts.Staff;
using ThreeKnightStorage.Domain.Common;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;

namespace ThreeKnightStorage.Tests;

public class UnitTransferGroup1Tests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private static ThreeKnightStorageDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase($"TransferG1_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static CustomerRentalService CreateRentalService(ThreeKnightStorageDbContext db) =>
        new(
            db,
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new JwtSettings
            {
                Secret = "UnitTransferGroup1SecretKey_AtLeast32Chars!!",
                Issuer = "ThreeKnightStorage",
                Audience = "ThreeKnightStorage.Api"
            }),
            NullLogger<CustomerRentalService>.Instance,
            Options.Create(new RentalSettings
            {
                MaxTransfersPerAgreement = 2
            }),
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

    private static CustomerPaymentService CreatePaymentService(
        ThreeKnightStorageDbContext db,
        string? payOsChecksumKey = null,
        IPayOsGateway? payOsGateway = null)
    {
        var payOs = string.IsNullOrWhiteSpace(payOsChecksumKey)
            ? new PayOsConfig()
            : new PayOsConfig
            {
                ClientId = "test-client",
                ApiKey = "test-api-key",
                ChecksumKey = payOsChecksumKey,
                ReturnUrl = "https://app.test/return",
                CancelUrl = "https://app.test/cancel"
            };

        return new CustomerPaymentService(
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
                },
                PayOs = payOs
            }),
            NullLogger<CustomerPaymentService>.Instance,
            Options.Create(new RentalSettings
            {
                MaxTransfersPerAgreement = 2
            }),
            payOsGateway: payOsGateway);
    }

    private static FacilityManagerService CreateManagerService(ThreeKnightStorageDbContext db) =>
        new(db, NullLogger<FacilityManagerService>.Instance);

    private static FacilityStaffService CreateStaffService(ThreeKnightStorageDbContext db) =>
        new(db, Options.Create(new PaymentSettings { SePay = new SePayConfig { InvoicePrefix = "DH" } }));

    private static async Task<(
        User Customer,
        User ManagerFac1Only,
        User ManagerBothFacilities,
        User ManagerUnassigned,
        User StaffFac1,
        RentalAgreement Agreement,
        StorageUnit FromUnit,
        StorageUnit SameFacUpgradeUnit,
        StorageUnit CrossFacSameTierUnit,
        StorageUnit CrossFacDowngradeUnit,
        StorageUnit CrossFacUpgradeUnit)> SeedScenarioAsync(
        ThreeKnightStorageDbContext db,
        bool seedTargetRates = true)
    {
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        var customer = new User { Id = 10, Email = "cust@g1.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var mgrFac1 = new User { Id = 30, Email = "mgr1@g1.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var mgrBoth = new User { Id = 31, Email = "mgrboth@g1.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var mgrOther = new User { Id = 32, Email = "mgrother@g1.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var staffFac1 = new User { Id = 20, Email = "staff1@g1.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var staffFac2 = new User { Id = 21, Email = "staff2@g1.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        db.Users.AddRange(customer, mgrFac1, mgrBoth, mgrOther, staffFac1, staffFac2);

        db.CustomerProfiles.Add(new CustomerProfile { UserId = 10, FullName = "Customer Group 1", CreatedAt = now, UpdatedAt = now });
        db.EmployeeProfiles.AddRange(
            new EmployeeProfile { UserId = 20, EmployeeCode = "STF-1", FullName = "Staff One", EmploymentStatus = "active", CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 21, EmployeeCode = "STF-2", FullName = "Staff Two", EmploymentStatus = "active", CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 30, EmployeeCode = "MGR-1", FullName = "Manager Fac1", EmploymentStatus = "active", CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 31, EmployeeCode = "MGR-B", FullName = "Manager Both", EmploymentStatus = "active", CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 32, EmployeeCode = "MGR-X", FullName = "Manager Other", EmploymentStatus = "active", CreatedAt = now, UpdatedAt = now });

        var fac1 = new Facility { Id = 1, Code = "FAC-1", Name = "Thu Duc Hub", AddressLine = "1 Vo Van Ngan", City = "HCMC", Timezone = "Asia/Ho_Chi_Minh", Status = FacilityStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var fac2 = new Facility { Id = 2, Code = "FAC-2", Name = "District 7 Hub", AddressLine = "99 Nguyen Van Linh", City = "HCMC", Timezone = "Asia/Ho_Chi_Minh", Status = FacilityStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var fac3 = new Facility { Id = 3, Code = "FAC-3", Name = "Unassigned Hub", AddressLine = "10 Le Loi", City = "HCMC", Timezone = "Asia/Ho_Chi_Minh", Status = FacilityStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        db.Facilities.AddRange(fac1, fac2, fac3);

        db.StaffFacilityAssignments.AddRange(
            new StaffFacilityAssignment { Id = 1, EmployeeId = 20, FacilityId = 1, AssignmentRole = StaffAssignmentRoles.FacilityStaff, StartsAt = now.AddDays(-5) },
            new StaffFacilityAssignment { Id = 99, EmployeeId = 21, FacilityId = 2, AssignmentRole = StaffAssignmentRoles.FacilityStaff, StartsAt = now.AddDays(-5) },
            new StaffFacilityAssignment { Id = 2, EmployeeId = 30, FacilityId = 1, AssignmentRole = StaffAssignmentRoles.FacilityManager, StartsAt = now.AddDays(-5) },
            new StaffFacilityAssignment { Id = 3, EmployeeId = 31, FacilityId = 1, AssignmentRole = StaffAssignmentRoles.FacilityManager, StartsAt = now.AddDays(-5) },
            new StaffFacilityAssignment { Id = 4, EmployeeId = 31, FacilityId = 2, AssignmentRole = StaffAssignmentRoles.FacilityManager, StartsAt = now.AddDays(-5) },
            new StaffFacilityAssignment { Id = 5, EmployeeId = 32, FacilityId = 3, AssignmentRole = StaffAssignmentRoles.FacilityManager, StartsAt = now.AddDays(-5) });

        var utSmall = new UnitType { Id = 1, Code = "S", Name = "Small 3m2", WidthM = 1.5m, LengthM = 2m, HeightM = 2.5m, AreaM2 = 3m, VolumeM3 = 7.5m, IsActive = true, CreatedAt = now, UpdatedAt = now };
        var utMedium = new UnitType { Id = 2, Code = "M", Name = "Medium 6m2", WidthM = 2m, LengthM = 3m, HeightM = 2.5m, AreaM2 = 6m, VolumeM3 = 15m, IsActive = true, CreatedAt = now, UpdatedAt = now };
        var utMini = new UnitType { Id = 3, Code = "XS", Name = "Mini 2m2", WidthM = 1m, LengthM = 2m, HeightM = 2.5m, AreaM2 = 2m, VolumeM3 = 5m, IsActive = true, CreatedAt = now, UpdatedAt = now };
        db.UnitTypes.AddRange(utSmall, utMedium, utMini);

        // Source facility rates (always exist)
        db.FacilityRates.AddRange(
            new FacilityRate { Id = 1, FacilityId = 1, UnitTypeId = 1, MonthlyRate = 1_000_000m, DepositAmount = 1_000_000m, BookingFee = 0m, ValidFrom = today.AddDays(-30), CreatedAt = now },
            new FacilityRate { Id = 2, FacilityId = 1, UnitTypeId = 2, MonthlyRate = 1_500_000m, DepositAmount = 1_500_000m, BookingFee = 0m, ValidFrom = today.AddDays(-30), CreatedAt = now },
            new FacilityRate { Id = 3, FacilityId = 1, UnitTypeId = 3, MonthlyRate = 800_000m, DepositAmount = 800_000m, BookingFee = 0m, ValidFrom = today.AddDays(-30), CreatedAt = now });

        if (seedTargetRates)
        {
            db.FacilityRates.AddRange(
                // Same rate on Fac2 for Small (1,000,000) -> same_tier + cleaningFee
                new FacilityRate { Id = 4, FacilityId = 2, UnitTypeId = 1, MonthlyRate = 1_000_000m, DepositAmount = 1_000_000m, BookingFee = 0m, ValidFrom = today.AddDays(-30), CreatedAt = now },
                // Lower rate on Fac2 for Mini (800,000) -> downgrade + cleaningFee
                new FacilityRate { Id = 5, FacilityId = 2, UnitTypeId = 3, MonthlyRate = 800_000m, DepositAmount = 800_000m, BookingFee = 0m, ValidFrom = today.AddDays(-30), CreatedAt = now },
                // Higher rate on Fac2 for Medium (1,400,000) -> upgrade + cleaningFee
                new FacilityRate { Id = 6, FacilityId = 2, UnitTypeId = 2, MonthlyRate = 1_400_000m, DepositAmount = 1_400_000m, BookingFee = 0m, ValidFrom = today.AddDays(-30), CreatedAt = now });
        }

        // PriceRange present as trap: must NEVER be used as fallback when FacilityRate is absent
        db.PriceRanges.Add(new PriceRange
        {
            Id = 1,
            UnitTypeId = 1,
            MinMonthlyRate = 500_000m,
            MaxMonthlyRate = 1_500_000m,
            ValidFrom = today.AddDays(-30),
            CreatedAt = now
        });

        var fromUnit = new StorageUnit { Id = 101, FacilityId = 1, UnitTypeId = 1, UnitCode = "F1-S01", FloorLabel = "1", ZoneLabel = "A", PhysicalStatus = StorageUnitStatusConstants.Occupied, IsListed = true, CreatedAt = now, UpdatedAt = now };
        var sameFacUpgradeUnit = new StorageUnit { Id = 102, FacilityId = 1, UnitTypeId = 2, UnitCode = "F1-M01", FloorLabel = "1", ZoneLabel = "A", PhysicalStatus = StorageUnitStatusConstants.Available, IsListed = true, CreatedAt = now, UpdatedAt = now };
        var sameFacSameTierUnit = new StorageUnit { Id = 103, FacilityId = 1, UnitTypeId = 1, UnitCode = "F1-S02", FloorLabel = "1", ZoneLabel = "A", PhysicalStatus = StorageUnitStatusConstants.Available, IsListed = true, CreatedAt = now, UpdatedAt = now };
        var crossSameUnit = new StorageUnit { Id = 201, FacilityId = 2, UnitTypeId = 1, UnitCode = "F2-S01", FloorLabel = "1", ZoneLabel = "B", PhysicalStatus = StorageUnitStatusConstants.Available, IsListed = true, CreatedAt = now, UpdatedAt = now };
        var crossDownUnit = new StorageUnit { Id = 202, FacilityId = 2, UnitTypeId = 3, UnitCode = "F2-XS01", FloorLabel = "1", ZoneLabel = "B", PhysicalStatus = StorageUnitStatusConstants.Available, IsListed = true, CreatedAt = now, UpdatedAt = now };
        var crossUpUnit = new StorageUnit { Id = 203, FacilityId = 2, UnitTypeId = 2, UnitCode = "F2-M01", FloorLabel = "1", ZoneLabel = "B", PhysicalStatus = StorageUnitStatusConstants.Available, IsListed = true, CreatedAt = now, UpdatedAt = now };
        db.StorageUnits.AddRange(fromUnit, sameFacUpgradeUnit, sameFacSameTierUnit, crossSameUnit, crossDownUnit, crossUpUnit);

        db.PolicyVersions.Add(new PolicyVersion
        {
            Id = 1,
            PolicyType = "rental_terms",
            Version = "2026.2",
            Content = """{"basic_cleaning_included":true}""",
            ValidFrom = today.AddDays(-30),
            CreatedAt = now
        });

        db.FeeRules.Add(new FeeRule
        {
            Id = 1,
            FacilityId = null,
            Code = OperationsConstants.CrossFacilityProcessingFeeCode,
            FeeType = FeeRuleTypeConstants.TransferProcessingFee,
            CalculationMethod = OperationsConstants.FlatCalculationMethod,
            Amount = 150_000m,
            Conditions = """{"scope":"cross_facility"}""",
            ValidFrom = today.AddDays(-30),
            IsActive = true,
            CreatedAt = now
        });

        var agreement = new RentalAgreement
        {
            Id = 500,
            AgreementNo = "AGR-G1-500",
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

        db.AccessCredentials.Add(new AccessCredential
        {
            Id = 700,
            AgreementId = 500,
            CredentialType = CredentialTypeConstants.Pin,
            SecretDigest = "INITIAL_DIGEST",
            DisplayHint = PinProtectionHelper.Encrypt("135790"),
            IssuedAt = now.AddDays(-5),
            ExpiresAt = now.AddDays(60),
            Status = CredentialStatusConstants.Active,
            CreatedAt = now.AddDays(-5)
        });

        await db.SaveChangesAsync();
        return (customer, mgrFac1, mgrBoth, mgrOther, staffFac1, agreement, fromUnit, sameFacUpgradeUnit, crossSameUnit, crossDownUnit, crossUpUnit);
    }

    private static string SignPayOsData(JsonElement dataElement, string checksumKey)
    {
        var sorted = dataElement.EnumerateObject()
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => $"{p.Name}={(p.Value.ValueKind == JsonValueKind.Null ? "" : p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : p.Value.GetRawText())}");
        var query = string.Join("&", sorted);
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(checksumKey));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(query))).ToLowerInvariant();
    }

    [Fact]
    public async Task SameFacilityTransfer_StartsPending_WithoutAutoExecuting_UntilManagerApproves()
    {
        await using var db = CreateDbContext();
        var data = await SeedScenarioAsync(db);
        var rentalService = CreateRentalService(db);
        var managerService = CreateManagerService(db);
        var moveDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3);

        var dto = await rentalService.RequestUnitTransferAsync(
            data.Customer.Id,
            data.Agreement.Id,
            new CreateTransferRequest(1, 1, moveDate, moveDate, "Need closer unit to elevator"));

        Assert.Equal(TransferRequestStatusConstants.Pending, dto.Status);
        Assert.Equal(TransferTypeConstants.SameTier, dto.TransferType);
        Assert.Null(dto.SupportTicketId);

        var transferEntity = await db.UnitTransferRequests.FindAsync(dto.Id);
        Assert.NotNull(transferEntity);
        Assert.Null(transferEntity!.ToUnitId);
        Assert.Null(transferEntity.ReviewedAt);
        Assert.Null(transferEntity.CompletedAt);

        var agreement = await db.RentalAgreements.FindAsync(data.Agreement.Id);
        Assert.Equal(1, agreement!.FacilityId);

        var currentAlloc = await db.UnitAllocations.SingleAsync(a => a.AgreementId == data.Agreement.Id && a.Status == AllocationStatusConstants.Active);
        Assert.Equal(data.FromUnit.Id, currentAlloc.StorageUnitId);

        var credBefore = await db.AccessCredentials.SingleAsync(c => c.AgreementId == data.Agreement.Id && c.CredentialType == CredentialTypeConstants.Pin);
        Assert.Equal("INITIAL_DIGEST", credBefore.SecretDigest);

        var decided = await managerService.DecideTransferRequestAsync(
            dto.Id,
            new ManagerDecideTransferRequest { Decision = ApprovalDecisionConstants.Approved },
            data.ManagerFac1Only.Id,
            isSystemAdmin: false);

        Assert.Equal(TransferRequestStatusConstants.Completed, decided.Status);
        Assert.NotNull(decided.ToUnitId);
        Assert.NotEqual(data.FromUnit.Id, decided.ToUnitId);

        var updatedTransfer = await db.UnitTransferRequests.FindAsync(dto.Id);
        Assert.Equal(data.ManagerFac1Only.Id, updatedTransfer!.ReviewedBy);
        Assert.NotNull(updatedTransfer.ReviewedAt);
        Assert.NotNull(updatedTransfer.CompletedAt);

        var newAlloc = await db.UnitAllocations.SingleAsync(a => a.AgreementId == data.Agreement.Id && a.Status == AllocationStatusConstants.Active);
        Assert.Equal(decided.ToUnitId, newAlloc.StorageUnitId);
        var updatedCred = await db.AccessCredentials.SingleAsync(c => c.AgreementId == data.Agreement.Id && c.CredentialType == CredentialTypeConstants.Pin);
        Assert.NotEqual("INITIAL_DIGEST", updatedCred.SecretDigest);
    }

    [Theory]
    [InlineData(1L, TransferTypeConstants.SameTier, 150_000, false)]
    [InlineData(3L, TransferTypeConstants.Downgrade, 150_000, true)]
    [InlineData(2L, TransferTypeConstants.Upgrade, 750_000, false)]
    public async Task CrossFacilityTransfer_ClassifiesTransferTypeByBaseRate_AndCreatesSupportTicketAwaitingManager(
        long targetUnitTypeId,
        string expectedTransferType,
        decimal expectedMinTotal,
        bool expectedIsDowngrade)
    {
        await using var db = CreateDbContext();
        var data = await SeedScenarioAsync(db);
        var rentalService = CreateRentalService(db);
        var moveOut = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);
        var moveIn = moveOut.AddDays(1);

        var preview = await rentalService.GetTransferPreviewAsync(
            data.Customer.Id,
            data.Agreement.Id,
            requestedFacilityId: 2,
            requestedUnitTypeId: targetUnitTypeId,
            moveOutDate: moveOut);

        Assert.True(preview.IsCrossFacility);
        Assert.Equal(expectedTransferType, preview.TransferType);
        Assert.Equal(expectedIsDowngrade, preview.IsDowngrade);
        Assert.Equal(150_000m, preview.ProcessingFee);
        Assert.Equal(0m, preview.CleaningFee);
        Assert.Equal(0m, preview.ShippingFee);

        var created = await rentalService.RequestUnitTransferAsync(
            data.Customer.Id,
            data.Agreement.Id,
            new CreateTransferRequest(targetUnitTypeId, 2, moveOut, moveIn, "Moving residence near District 7 hub"));

        Assert.Equal(TransferRequestStatusConstants.Pending, created.Status);
        Assert.Equal(expectedTransferType, created.TransferType);
        Assert.Equal(150_000m, created.ProcessingFee);
        Assert.Equal(0m, created.CleaningFee);
        Assert.Equal(0m, created.ShippingFee);
        Assert.Null(created.CustomerAcceptedAt);
        Assert.True(created.TotalPaidAmount >= expectedMinTotal);
        Assert.NotNull(created.SupportTicketId);
        Assert.False(string.IsNullOrWhiteSpace(created.SupportTicketNo));
        Assert.Null(created.InvoiceId);

        var accepted = await rentalService.AcceptTransferFeesAsync(
            data.Customer.Id,
            created.Id,
            new AcceptTransferFeesRequest(true));
        Assert.NotNull(accepted.CustomerAcceptedAt);

        var ticket = await db.SupportTickets.FindAsync(created.SupportTicketId!.Value);
        Assert.NotNull(ticket);
        Assert.Equal(TicketCategoryConstants.Unit, ticket!.Category);
        Assert.Equal(TicketStatusConstants.PendingManagerReview, ticket.Status);
        Assert.Contains("Moving residence near District 7 hub", ticket.Description);
        Assert.Equal(data.Agreement.Id, ticket.AgreementId);

        var agreement = await db.RentalAgreements.FindAsync(data.Agreement.Id);
        Assert.Equal(1, agreement!.FacilityId);
    }

    [Fact]
    public async Task CrossFacilityTransfer_WithMissingReasonOrInvalidSupportTicket_IsRejected_AndValidExplicitTicketLinks()
    {
        await using var db = CreateDbContext();
        var data = await SeedScenarioAsync(db);
        var rentalService = CreateRentalService(db);
        var moveOut = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);

        var exEmptyReason = await Assert.ThrowsAnyAsync<Exception>(() =>
            rentalService.RequestUnitTransferAsync(
                data.Customer.Id,
                data.Agreement.Id,
                new CreateTransferRequest(1, 2, moveOut, moveOut.AddDays(1), "   ")));
        Assert.Equal(RentalErrors.EmptyTransferReason.Code, Assert.IsAssignableFrom<IHasAppError>(exEmptyReason).Error.Code);

        var otherUserTicket = new SupportTicket
        {
            Id = 801,
            TicketNo = "TKT-OTHER-801",
            CustomerId = 999,
            FacilityId = 1,
            AgreementId = data.Agreement.Id,
            Category = TicketCategoryConstants.Unit,
            Priority = TicketPriorityConstants.Normal,
            Subject = "Foreign ticket",
            Description = "Foreign",
            Status = TicketStatusConstants.Open,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var resolvedTicket = new SupportTicket
        {
            Id = 802,
            TicketNo = "TKT-CLOSED-802",
            CustomerId = data.Customer.Id,
            FacilityId = 1,
            AgreementId = data.Agreement.Id,
            Category = TicketCategoryConstants.Unit,
            Priority = TicketPriorityConstants.Normal,
            Subject = "Closed ticket",
            Description = "Closed",
            Status = TicketStatusConstants.Resolved,
            ResolvedAt = DateTimeOffset.UtcNow,
            Resolution = "Done",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var validTicket = new SupportTicket
        {
            Id = 803,
            TicketNo = "TKT-VALID-803",
            CustomerId = data.Customer.Id,
            FacilityId = 1,
            AgreementId = data.Agreement.Id,
            Category = TicketCategoryConstants.Unit,
            Priority = TicketPriorityConstants.Normal,
            Subject = "Relocation ticket",
            Description = "Customer wants District 7",
            Status = TicketStatusConstants.Open,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.SupportTickets.AddRange(otherUserTicket, resolvedTicket, validTicket);
        await db.SaveChangesAsync();

        var exForeign = await Assert.ThrowsAnyAsync<Exception>(() =>
            rentalService.RequestUnitTransferAsync(
                data.Customer.Id,
                data.Agreement.Id,
                new CreateTransferRequest(1, 2, moveOut, moveOut.AddDays(1), "Relocating work", SupportTicketId: 801)));
        Assert.Equal(RentalErrors.TransferSupportTicketNotFound.Code, Assert.IsAssignableFrom<IHasAppError>(exForeign).Error.Code);

        var exClosed = await Assert.ThrowsAnyAsync<Exception>(() =>
            rentalService.RequestUnitTransferAsync(
                data.Customer.Id,
                data.Agreement.Id,
                new CreateTransferRequest(1, 2, moveOut, moveOut.AddDays(1), "Relocating work", SupportTicketId: 802)));
        Assert.Equal(RentalErrors.InvalidTransferSupportTicket.Code, Assert.IsAssignableFrom<IHasAppError>(exClosed).Error.Code);

        var linked = await rentalService.RequestUnitTransferAsync(
            data.Customer.Id,
            data.Agreement.Id,
            new CreateTransferRequest(1, 2, moveOut, moveOut.AddDays(1), "Relocating work", SupportTicketId: 803));

        Assert.Equal(803L, linked.SupportTicketId);
        Assert.Equal("TKT-VALID-803", linked.SupportTicketNo);
        Assert.Equal(TicketStatusConstants.PendingManagerReview, (await db.SupportTickets.FindAsync(803L))!.Status);
    }

    [Fact]
    public async Task MissingTargetFacilityRate_Returns422TargetFacilityRateNotFound_WithNoFallback()
    {
        await using var db = CreateDbContext();
        var data = await SeedScenarioAsync(db, seedTargetRates: false);
        var rentalService = CreateRentalService(db);
        var moveOut = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);

        var exPreview = await Assert.ThrowsAnyAsync<Exception>(() =>
            rentalService.GetTransferPreviewAsync(data.Customer.Id, data.Agreement.Id, requestedFacilityId: 2, requestedUnitTypeId: 1, moveOutDate: moveOut));
        var errPreview = Assert.IsAssignableFrom<IHasAppError>(exPreview).Error;
        Assert.Equal(RentalErrors.TargetFacilityRateNotFound.Code, errPreview.Code);
        Assert.Equal(ErrorType.Validation, errPreview.Type);

        var exReq = await Assert.ThrowsAnyAsync<Exception>(() =>
            rentalService.RequestUnitTransferAsync(
                data.Customer.Id,
                data.Agreement.Id,
                new CreateTransferRequest(1, 2, moveOut, moveOut.AddDays(1), "Moving despite no published rate")));
        var errReq = Assert.IsAssignableFrom<IHasAppError>(exReq).Error;
        Assert.Equal(RentalErrors.TargetFacilityRateNotFound.Code, errReq.Code);
        Assert.Equal(ErrorType.Validation, errReq.Type);
    }

    [Fact]
    public async Task SePayWebhook_BeforeManagerApproval_BlocksFeeCollectionAndExecution_ThenSucceedsAfterAcceptanceAndApproval()
    {
        await using var db = CreateDbContext();
        var data = await SeedScenarioAsync(db);
        var rentalService = CreateRentalService(db);
        var paymentService = CreatePaymentService(db);
        var managerService = CreateManagerService(db);
        var staffService = CreateStaffService(db);
        var moveOut = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);

        var created = await rentalService.RequestUnitTransferAsync(
            data.Customer.Id,
            data.Agreement.Id,
            new CreateTransferRequest(1, 2, moveOut, moveOut.AddDays(1), "Cross-facility job relocation", AcceptFeeQuote: false));
        Assert.Null(created.InvoiceId);

        // Manager cannot approve while Customer has not accepted fee quote
        var exUnaccepted = await Assert.ThrowsAnyAsync<Exception>(() =>
            managerService.DecideTransferRequestAsync(
                created.Id,
                new ManagerDecideTransferRequest { Decision = ApprovalDecisionConstants.Approved },
                data.ManagerBothFacilities.Id,
                isSystemAdmin: false));
        Assert.Equal(ManagerErrors.TransferNotAcceptedByCustomer.Code, Assert.IsAssignableFrom<IHasAppError>(exUnaccepted).Error.Code);

        // Customer accepts itemized quote -> still awaiting Manager approval
        var accepted = await rentalService.AcceptTransferFeesAsync(data.Customer.Id, created.Id, new AcceptTransferFeesRequest(true));
        Assert.NotNull(accepted.CustomerAcceptedAt);

        // Staff move-out cannot proceed before Manager review & payment
        var exStaff = await Assert.ThrowsAnyAsync<Exception>(() =>
            staffService.ConfirmQrActionAsync(
                data.StaffFac1.Id,
                new StaffConfirmQrActionRequest(
                    ActionType: StaffActionConstants.TransferMoveOut,
                    TransferRequestId: created.Id,
                    Notes: "Checked before approval")));
        Assert.Equal(StaffErrors.TransferNotReady.Code, Assert.IsAssignableFrom<IHasAppError>(exStaff).Error.Code);

        // Dual-facility Manager approves -> transitions to PendingPayment and creates itemized Invoice
        var decided = await managerService.DecideTransferRequestAsync(
            created.Id,
            new ManagerDecideTransferRequest { Decision = ApprovalDecisionConstants.Approved },
            data.ManagerBothFacilities.Id,
            isSystemAdmin: false);

        Assert.Equal(TransferRequestStatusConstants.PendingPayment, decided.Status);
        Assert.Equal(data.CrossFacSameTierUnit.Id, decided.ToUnitId);
        Assert.Equal(150_000m, decided.ProcessingFee);

        var invoice = await db.Invoices
            .Include(i => i.InvoiceLines)
            .SingleAsync(i => i.BillingPeriod == $"{TransferConstants.BillingPeriodPrefix}{created.Id}");
        Assert.Equal(150_000m, invoice.TotalAmount);
        Assert.Contains(invoice.InvoiceLines, l => l.LineType == InvoiceLineTypeConstants.Fee && l.LineAmount == 150_000m);

        // Webhook after Manager approval -> marks transfer Paid and holds units awaiting 2-stage Staff handover
        var webhookResult = await paymentService.ProcessSePayWebhookWithResultAsync(new SePayWebhookPayload
        {
            Id = 55001,
            TransferAmount = decided.TotalPaidAmount,
            TransferType = "in",
            Content = $"DH{invoice.Id}",
            ReferenceCode = "FT-G1-POST-01"
        });

        Assert.True(webhookResult.Processed);
        Assert.Equal("transfer_paid_awaiting_handover", webhookResult.Action);

        var transferAfterPay = await db.UnitTransferRequests.FindAsync(created.Id);
        Assert.Equal(TransferRequestStatusConstants.Paid, transferAfterPay!.Status);
        Assert.Null(transferAfterPay.CompletedAt);
        Assert.Equal(1, (await db.RentalAgreements.FindAsync(data.Agreement.Id))!.FacilityId);
        Assert.Equal(StorageUnitStatusConstants.Occupied, (await db.StorageUnits.FindAsync(data.FromUnit.Id))!.PhysicalStatus);
        Assert.Equal(StorageUnitStatusConstants.Reserved, (await db.StorageUnits.FindAsync(data.CrossFacSameTierUnit.Id))!.PhysicalStatus);

        // Staff transfer handover queues at both facilities reflect Stage 1 (awaiting_move_out)
        var sourceQueueBefore = await staffService.GetTransferHandoversAsync(data.StaffFac1.Id, 1);
        var sourceRowBefore = Assert.Single(sourceQueueBefore);
        Assert.Equal("awaiting_move_out", sourceRowBefore.Stage);

        var destQueueBefore = await staffService.GetTransferHandoversAsync(21, 2);
        var destRowBefore = Assert.Single(destQueueBefore);
        Assert.Equal("waiting_source_move_out", destRowBefore.Stage);

        // Stage 1: Source Facility Staff inspects old unit, reports minor damage & confirms move-out
        var moveOutResult = await staffService.ConfirmQrActionAsync(
            data.StaffFac1.Id,
            new StaffConfirmQrActionRequest(
                ActionType: StaffActionConstants.TransferMoveOut,
                TransferRequestId: created.Id,
                Notes: "Trầy cửa cuốn nhẹ",
                HasDamage: true,
                DamageCost: 75_000m,
                PhotoUrls: new List<string> { "/uploads/damage-door.jpg" }));

        Assert.True(moveOutResult.Success);
        Assert.NotNull(moveOutResult.ChargeProposalId);
        Assert.Equal(TransferRequestStatusConstants.MovedOutInTransit, (await db.UnitTransferRequests.FindAsync(created.Id))!.Status);
        Assert.Equal(StorageUnitStatusConstants.Maintenance, (await db.StorageUnits.FindAsync(data.FromUnit.Id))!.PhysicalStatus);

        var suspendedOldPin = await db.AccessCredentials.SingleAsync(c => c.AgreementId == data.Agreement.Id && c.CredentialType == CredentialTypeConstants.Pin);
        Assert.Equal(CredentialStatusConstants.Suspended, suspendedOldPin.Status);

        var damageProposal = await db.TicketChargeProposals.Include(p => p.Ticket).SingleAsync(p => p.Id == moveOutResult.ChargeProposalId!.Value);
        Assert.Equal(ProposalStatusConstants.Pending, damageProposal.Status);
        Assert.Equal(75_000m, damageProposal.Amount);
        Assert.Equal(1, damageProposal.Ticket.FacilityId);
        Assert.Null(damageProposal.Ticket.AgreementId);

        var cleaningTicket = await db.SupportTickets.SingleAsync(t => t.Subject.Contains("Dọn vệ sinh") && t.StorageUnitId == data.FromUnit.Id);
        Assert.Equal(TicketCategoryConstants.Maintenance, cleaningTicket.Category);
        Assert.Null(cleaningTicket.AgreementId);

        // Stage 2: Destination Facility Staff inspects new unit, captures baseline photo & issues fresh 6-digit PIN
        var destQueueReady = await staffService.GetTransferHandoversAsync(21, 2);
        Assert.Equal("awaiting_move_in", Assert.Single(destQueueReady).Stage);

        var moveInResult = await staffService.ConfirmQrActionAsync(
            21,
            new StaffConfirmQrActionRequest(
                ActionType: StaffActionConstants.TransferMoveIn,
                TransferRequestId: created.Id,
                Notes: "Ô kho mới sạch sẽ, đã giao PIN",
                PhotoUrls: new List<string> { "/uploads/new-unit-clean.jpg" }));

        Assert.True(moveInResult.Success);
        Assert.Matches(@"^\d{6}$", moveInResult.IssuedPin ?? string.Empty);

        var updatedAgreement = await db.RentalAgreements.FindAsync(data.Agreement.Id);
        Assert.Equal(2, updatedAgreement!.FacilityId);

        var newAlloc = await db.UnitAllocations.SingleAsync(a => a.AgreementId == data.Agreement.Id && a.Status == AllocationStatusConstants.Active);
        Assert.Equal(data.CrossFacSameTierUnit.Id, newAlloc.StorageUnitId);

        var oldUnit = await db.StorageUnits.FindAsync(data.FromUnit.Id);
        Assert.Equal(StorageUnitStatusConstants.Maintenance, oldUnit!.PhysicalStatus);

        var newUnit = await db.StorageUnits.FindAsync(data.CrossFacSameTierUnit.Id);
        Assert.Equal(StorageUnitStatusConstants.Occupied, newUnit!.PhysicalStatus);

        var activeCred = await db.AccessCredentials.SingleAsync(c => c.AgreementId == data.Agreement.Id && c.CredentialType == CredentialTypeConstants.Pin && c.Status == CredentialStatusConstants.Active);
        Assert.NotEqual("INITIAL_DIGEST", activeCred.SecretDigest);
        Assert.Equal(moveInResult.IssuedPin, PinProtectionHelper.Decrypt(activeCred.DisplayHint));
        Assert.True(BCrypt.Net.BCrypt.Verify(moveInResult.IssuedPin!, activeCred.SecretDigest));

        var ticket = await db.SupportTickets.FindAsync(created.SupportTicketId!.Value);
        Assert.Equal(TicketStatusConstants.Resolved, ticket!.Status);

        // Source-facility damage proposal remains Pending at Source Facility (not moved/resolved by destination move-in)
        var damageProposalAfter = await db.TicketChargeProposals.Include(p => p.Ticket).SingleAsync(p => p.Id == moveOutResult.ChargeProposalId!.Value);
        Assert.Equal(ProposalStatusConstants.Pending, damageProposalAfter.Status);
        Assert.Equal(1, damageProposalAfter.Ticket.FacilityId);
        Assert.Equal(TicketStatusConstants.PendingManagerReview, damageProposalAfter.Ticket.Status);
    }

    [Fact]
    public async Task PayOsWebhook_WhenTransferRejectedAfterCheckout_QuarantinesPaymentForRefundWithoutExecuting()
    {
        await using var db = CreateDbContext();
        var data = await SeedScenarioAsync(db);
        var rentalService = CreateRentalService(db);
        const string checksumKey = "a1b2c3d4e5f6g7h8i9j0k1l2m3n4o5p6q7r8s9t0";
        var realGateway = new PayOsGateway(
            new HttpClient(),
            Options.Create(new PaymentSettings { PayOs = new PayOsConfig { ClientId = "c", ApiKey = "k", ChecksumKey = checksumKey } }),
            NullLogger<PayOsGateway>.Instance);
        var gatewayMock = new Mock<IPayOsGateway>();
        gatewayMock
            .Setup(g => g.CreatePaymentLinkAsync(It.IsAny<PayOsCreatePaymentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PayOsCreatePaymentRequest req, CancellationToken _) => new PayOsCreatePaymentResult(
                OrderCode: req.OrderCode,
                PaymentLinkId: "link-g1",
                CheckoutUrl: "https://pay.payos.vn/web/link-g1",
                QrCode: "000201",
                Bin: "970422",
                AccountNumber: "0001234567",
                AccountName: "SELF STORAGE TEST",
                Amount: req.Amount,
                Description: req.Description,
                Status: "PENDING"));
        gatewayMock
            .Setup(g => g.VerifyWebhookSignature(It.IsAny<JsonElement>(), It.IsAny<string>()))
            .Returns((JsonElement d, string sig) => realGateway.VerifyWebhookSignature(d, sig));

        var paymentService = CreatePaymentService(db, checksumKey, gatewayMock.Object);
        var managerService = CreateManagerService(db);
        var moveOut = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);

        var created = await rentalService.RequestUnitTransferAsync(
            data.Customer.Id,
            data.Agreement.Id,
            new CreateTransferRequest(1, 2, moveOut, moveOut.AddDays(1), "Relocate District 7", AcceptFeeQuote: true));

        var approved = await managerService.DecideTransferRequestAsync(
            created.Id,
            new ManagerDecideTransferRequest { Decision = ApprovalDecisionConstants.Approved },
            data.ManagerBothFacilities.Id,
            isSystemAdmin: false);

        var invoice = await db.Invoices.SingleAsync(i => i.BillingPeriod == $"{TransferConstants.BillingPeriodPrefix}{created.Id}");

        var checkout = await paymentService.CreateCheckoutAsync(
            data.Customer.Id,
            new CreateCheckoutRequest
            {
                InvoiceId = invoice.Id,
                PaymentMethod = PaymentConstants.MethodPayOs
            });

        // Simulate late cancellation before webhook lands
        var transferEntity = await db.UnitTransferRequests.FindAsync(created.Id);
        transferEntity!.Status = TransferRequestStatusConstants.Rejected;
        await db.SaveChangesAsync();

        var amountInt = (long)approved.TotalPaidAmount;
        var dataJson = $$"""
        {
          "orderCode": {{checkout.OrderCode}},
          "amount": {{amountInt}},
          "description": "DH{{invoice.Id}}",
          "accountNumber": "0001234567",
          "reference": "PAYOS-G1-01",
          "transactionDateTime": "2026-12-03 10:00:00",
          "currency": "VND",
          "paymentLinkId": "link-g1",
          "code": "00",
          "desc": "success"
        }
        """;
        using var dataDoc = JsonDocument.Parse(dataJson);
        var sig = SignPayOsData(dataDoc.RootElement, checksumKey);
        var envelopeJson = $$"""{"code":"00","desc":"success","success":true,"data":{{dataJson}},"signature":"{{sig}}"}""";
        using var payloadDoc = JsonDocument.Parse(envelopeJson);

        var payOsResult = await paymentService.ProcessPayOsWebhookAsync(payloadDoc.RootElement);
        Assert.True(payOsResult.Processed);
        Assert.Equal("transfer_blocked_requires_reconciliation", payOsResult.Action);

        Assert.Equal(1, (await db.RentalAgreements.FindAsync(data.Agreement.Id))!.FacilityId);
        var refund = await db.Refunds.SingleAsync(r => r.PaymentId == checkout.PaymentId);
        Assert.Equal(approved.TotalPaidAmount, refund.Amount);
        Assert.Equal(RefundStatusConstants.Pending, refund.Status);
    }

    [Fact]
    public async Task SePayWebhook_AfterManagerApproval_ExecutesTransferAndResolvesTicket()
    {
        await using var db = CreateDbContext();
        var data = await SeedScenarioAsync(db);
        var rentalService = CreateRentalService(db);
        var managerService = CreateManagerService(db);
        var paymentService = CreatePaymentService(db);
        var moveOut = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);

        var created = await rentalService.RequestUnitTransferAsync(
            data.Customer.Id,
            data.Agreement.Id,
            new CreateTransferRequest(2, 2, moveOut, moveOut.AddDays(1), "Need larger unit in District 7", AcceptFeeQuote: true));

        var approved = await managerService.DecideTransferRequestAsync(
            created.Id,
            new ManagerDecideTransferRequest { Decision = ApprovalDecisionConstants.Approved },
            data.ManagerBothFacilities.Id,
            isSystemAdmin: false);

        Assert.Equal(TransferRequestStatusConstants.PendingPayment, approved.Status);
        Assert.Equal(data.CrossFacUpgradeUnit.Id, approved.ToUnitId);

        var invoice = await db.Invoices.SingleAsync(i => i.BillingPeriod == $"{TransferConstants.BillingPeriodPrefix}{created.Id}");

        var targetBeforePay = await db.StorageUnits.FindAsync(data.CrossFacUpgradeUnit.Id);
        Assert.Equal(StorageUnitStatusConstants.Reserved, targetBeforePay!.PhysicalStatus);
        Assert.Equal(1, (await db.RentalAgreements.FindAsync(data.Agreement.Id))!.FacilityId);

        var webhookResult = await paymentService.ProcessSePayWebhookWithResultAsync(new SePayWebhookPayload
        {
            Id = 55002,
            TransferAmount = approved.TotalPaidAmount,
            TransferType = "in",
            Content = $"DH{invoice.Id}",
            ReferenceCode = "FT-G1-POST-02"
        });

        Assert.True(webhookResult.Processed);
        Assert.Equal("transfer_paid_awaiting_handover", webhookResult.Action);

        var transferAfterPay = await db.UnitTransferRequests.FindAsync(created.Id);
        Assert.Equal(TransferRequestStatusConstants.Paid, transferAfterPay!.Status);
        Assert.Null(transferAfterPay.CompletedAt);
        Assert.Equal(1, (await db.RentalAgreements.FindAsync(data.Agreement.Id))!.FacilityId);

        // Complete 2-stage Staff handover (Source Staff move-out -> Destination Staff move-in)
        var staffService = CreateStaffService(db);
        var moveOutRes = await staffService.ConfirmQrActionAsync(
            data.StaffFac1.Id,
            new StaffConfirmQrActionRequest(
                ActionType: StaffActionConstants.TransferMoveOut,
                TransferRequestId: created.Id,
                Notes: "Old unit verified clean"));
        Assert.True(moveOutRes.Success);

        var moveInRes = await staffService.ConfirmQrActionAsync(
            21,
            new StaffConfirmQrActionRequest(
                ActionType: StaffActionConstants.TransferMoveIn,
                TransferRequestId: created.Id,
                Notes: "New unit handed over with PIN"));
        Assert.True(moveInRes.Success);
        Assert.Matches(@"^\d{6}$", moveInRes.IssuedPin ?? string.Empty);

        var transferAfterHandover = await db.UnitTransferRequests.FindAsync(created.Id);
        Assert.Equal(TransferRequestStatusConstants.Completed, transferAfterHandover!.Status);
        Assert.NotNull(transferAfterHandover.CompletedAt);

        var updatedAgreement = await db.RentalAgreements.FindAsync(data.Agreement.Id);
        Assert.Equal(2, updatedAgreement!.FacilityId);
        Assert.Equal(1_400_000m, updatedAgreement.MonthlyRateSnapshot);

        var updatedCred = await db.AccessCredentials.SingleAsync(c => c.AgreementId == data.Agreement.Id && c.CredentialType == CredentialTypeConstants.Pin && c.Status == CredentialStatusConstants.Active);
        Assert.NotEqual("INITIAL_DIGEST", updatedCred.SecretDigest);
        Assert.Equal(moveInRes.IssuedPin, PinProtectionHelper.Decrypt(updatedCred.DisplayHint));

        Assert.Equal(StorageUnitStatusConstants.Maintenance, (await db.StorageUnits.FindAsync(data.FromUnit.Id))!.PhysicalStatus);
        Assert.Equal(StorageUnitStatusConstants.Occupied, (await db.StorageUnits.FindAsync(data.CrossFacUpgradeUnit.Id))!.PhysicalStatus);
        Assert.Equal(TicketStatusConstants.Resolved, (await db.SupportTickets.FindAsync(created.SupportTicketId!.Value))!.Status);
    }

    [Fact]
    public async Task ManagerDecideTransfer_RequiresOnlySourceFacilityManagerOrAdmin_DestinationOnlyAndOtherManagersForbidden()
    {
        await using var db = CreateDbContext();
        var data = await SeedScenarioAsync(db);
        var now = DateTimeOffset.UtcNow;
        // Seed a Manager assigned ONLY to destination Fac2 (not source Fac1)
        var mgrDestOnly = new User { Id = 33, Email = "mgrfac2@g1.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        db.Users.Add(mgrDestOnly);
        db.EmployeeProfiles.Add(new EmployeeProfile { UserId = 33, EmployeeCode = "MGR-2", FullName = "Manager Fac2 Only", EmploymentStatus = "active", CreatedAt = now, UpdatedAt = now });
        db.StaffFacilityAssignments.Add(new StaffFacilityAssignment { Id = 6, EmployeeId = 33, FacilityId = 2, AssignmentRole = StaffAssignmentRoles.FacilityManager, StartsAt = now.AddDays(-5) });
        await db.SaveChangesAsync();

        var rentalService = CreateRentalService(db);
        var managerService = CreateManagerService(db);
        var moveOut = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);

        var created = await rentalService.RequestUnitTransferAsync(
            data.Customer.Id,
            data.Agreement.Id,
            new CreateTransferRequest(1, 2, moveOut, moveOut.AddDays(1), "Transfer Fac1 to Fac2", AcceptFeeQuote: true));

        // 1. Manager assigned ONLY to unrelated Fac3 cannot decide
        var exOther = await Assert.ThrowsAnyAsync<Exception>(() =>
            managerService.DecideTransferRequestAsync(
                created.Id,
                new ManagerDecideTransferRequest { Decision = ApprovalDecisionConstants.Approved },
                data.ManagerUnassigned.Id,
                isSystemAdmin: false));
        Assert.Equal(ManagerErrors.NotAssignedToFacility.Code, Assert.IsAssignableFrom<IHasAppError>(exOther).Error.Code);

        // 2. Manager assigned ONLY to destination Fac2 cannot decide outbound transfer from Fac1
        var exDestOnly = await Assert.ThrowsAnyAsync<Exception>(() =>
            managerService.DecideTransferRequestAsync(
                created.Id,
                new ManagerDecideTransferRequest { Decision = ApprovalDecisionConstants.Approved },
                mgrDestOnly.Id,
                isSystemAdmin: false));
        Assert.Equal(ManagerErrors.NotAssignedToFacility.Code, Assert.IsAssignableFrom<IHasAppError>(exDestOnly).Error.Code);

        // 3. Manager assigned ONLY to source Fac1 CAN approve cross-facility transfer to Fac2 (single-side approval, no dual-facility role needed)
        var decidedBySourceMgr = await managerService.DecideTransferRequestAsync(
            created.Id,
            new ManagerDecideTransferRequest { Decision = ApprovalDecisionConstants.Approved },
            data.ManagerFac1Only.Id,
            isSystemAdmin: false);
        Assert.Equal(TransferRequestStatusConstants.PendingPayment, decidedBySourceMgr.Status);
        Assert.Equal(data.ManagerFac1Only.Id, (await db.UnitTransferRequests.FindAsync(created.Id))!.ReviewedBy);

        // 4. Create another transfer and verify SystemAdmin can also approve cross-facility transfer
        await rentalService.CancelTransferRequestAsync(data.Customer.Id, created.Id);
        var created2 = await rentalService.RequestUnitTransferAsync(
            data.Customer.Id,
            data.Agreement.Id,
            new CreateTransferRequest(1, 2, moveOut, moveOut.AddDays(1), "Transfer Fac1 to Fac2 (Admin)", AcceptFeeQuote: true));

        var decidedByAdmin = await managerService.DecideTransferRequestAsync(
            created2.Id,
            new ManagerDecideTransferRequest { Decision = ApprovalDecisionConstants.Approved },
            999,
            isSystemAdmin: true);
        Assert.Equal(TransferRequestStatusConstants.PendingPayment, decidedByAdmin.Status);
        Assert.Equal(999, (await db.UnitTransferRequests.FindAsync(created2.Id))!.ReviewedBy);
    }

    [Fact]
    public async Task HttpPipeline_MissingTargetRateReturns422_AndTransferRequiresConsentAndApprovalBeforePayment()
    {
        await using var factory = new Phase3Group1WebFactory();
        await factory.SeedBaselineAsync();

        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ThreeKnightStorageDbContext>();
            var basePolicy = await db.PolicyVersions.FindAsync(1L);
            if (basePolicy != null)
            {
                basePolicy.Content = """{"basic_cleaning_included":true}""";
            }
            db.FeeRules.Add(new FeeRule
            {
                Id = 10,
                FacilityId = null,
                Code = OperationsConstants.CrossFacilityProcessingFeeCode,
                FeeType = FeeRuleTypeConstants.TransferProcessingFee,
                CalculationMethod = OperationsConstants.FlatCalculationMethod,
                Amount = 150_000m,
                Conditions = """{"scope":"cross_facility"}""",
                ValidFrom = today.AddDays(-30),
                IsActive = true,
                CreatedAt = now
            });
            db.StorageUnits.Add(new StorageUnit
            {
                Id = 201,
                FacilityId = 2,
                UnitTypeId = 1,
                UnitCode = "F2-A201",
                FloorLabel = "1",
                ZoneLabel = "A",
                PhysicalStatus = StorageUnitStatusConstants.Available,
                IsListed = true,
                CreatedAt = now,
                UpdatedAt = now
            });
            db.RentalAgreements.Add(new RentalAgreement
            {
                Id = 500,
                AgreementNo = "AGR-HTTP-500",
                ReservationId = 400,
                CustomerId = 10,
                FacilityId = 1,
                PolicyVersionId = 1,
                StartDate = today.AddDays(-2),
                EndDate = today.AddDays(30),
                MonthlyRateSnapshot = 1_000_000m,
                DepositSnapshot = 1_000_000m,
                DepositBalance = 1_000_000m,
                Status = RentalAgreementStatusConstants.Active,
                CheckedInAt = now.AddDays(-2),
                CreatedAt = now.AddDays(-2),
                UpdatedAt = now
            });
            var unit101 = await db.StorageUnits.FindAsync(101L);
            unit101!.PhysicalStatus = StorageUnitStatusConstants.Occupied;
            db.UnitAllocations.Add(new UnitAllocation
            {
                Id = 600,
                AgreementId = 500,
                StorageUnitId = 101,
                AllocationKind = AllocationKindConstants.Rental,
                AllocationStartDate = today.AddDays(-2),
                AllocationEndDate = today.AddDays(30),
                Status = AllocationStatusConstants.Active,
                CreatedAt = now.AddDays(-2)
            });
            db.AccessCredentials.Add(new AccessCredential
            {
                Id = 700,
                AgreementId = 500,
                CredentialType = CredentialTypeConstants.Pin,
                SecretDigest = "INITIAL_DIGEST",
                DisplayHint = PinProtectionHelper.Encrypt("135790"),
                IssuedAt = now.AddDays(-2),
                ExpiresAt = now.AddDays(35),
                Status = CredentialStatusConstants.Active,
                CreatedAt = now.AddDays(-2)
            });
            await db.SaveChangesAsync();
        }

        var client = factory.CreateClient();

        // Login customer & manager
        var custLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = "cust1@test.local", Password = "Pass@123" });
        custLogin.EnsureSuccessStatusCode();
        var custToken = (await custLogin.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(JsonOpts))!.Data!.AccessToken;

        var mgrLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = "mgr1@test.local", Password = "Pass@123" });
        mgrLogin.EnsureSuccessStatusCode();
        var mgrToken = (await mgrLogin.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(JsonOpts))!.Data!.AccessToken;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", custToken);
        var moveOutStr = today.AddDays(2).ToString("yyyy-MM-dd");

        // 1. Facility 2 has NO FacilityRate -> strict 422 UnprocessableEntity
        var preview422 = await client.GetAsync($"/api/customer/rentals/500/transfer-preview?requestedFacilityId=2&requestedUnitTypeId=1&moveOutDate={moveOutStr}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, preview422.StatusCode);
        using (var errDoc = JsonDocument.Parse(await preview422.Content.ReadAsStringAsync()))
        {
            Assert.Equal(RentalErrors.TargetFacilityRateNotFound.Code, errDoc.RootElement.GetProperty("errorCode").GetString());
        }

        // 2. Seed FacilityRate for Facility 2 ONLY (Manager 30 still assigned ONLY to Facility 1)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ThreeKnightStorageDbContext>();
            db.FacilityRates.Add(new FacilityRate
            {
                Id = 2,
                FacilityId = 2,
                UnitTypeId = 1,
                MonthlyRate = 1_000_000m,
                DepositAmount = 1_000_000m,
                BookingFee = 0m,
                ValidFrom = today.AddDays(-10),
                CreatedAt = now
            });
            await db.SaveChangesAsync();
        }

        var createResp = await client.PostAsJsonAsync("/api/customer/rentals/500/transfer-request", new
        {
            requestedUnitTypeId = 1,
            requestedFacilityId = 2,
            moveOutDate = today.AddDays(2),
            moveInDate = today.AddDays(3),
            reason = "Moving near District 7",
            acceptFeeQuote = false
        });
        createResp.EnsureSuccessStatusCode();
        var createdDto = (await createResp.Content.ReadFromJsonAsync<ApiResponse<UnitTransferRequestDto>>(JsonOpts))!.Data!;
        Assert.Equal(TransferRequestStatusConstants.Pending, createdDto.Status);
        Assert.Equal(TransferTypeConstants.SameTier, createdDto.TransferType);
        Assert.Equal(150_000m, createdDto.ProcessingFee);
        Assert.Equal(0m, createdDto.ShippingFee);
        Assert.NotNull(createdDto.SupportTicketId);
        Assert.Null(createdDto.InvoiceId);
        Assert.Null(createdDto.CustomerAcceptedAt);

        // 3. Customer accepts itemized fee quote before Manager approval
        var acceptResp = await client.PostAsJsonAsync($"/api/customer/rentals/transfer-requests/{createdDto.Id}/accept-fees", new AcceptTransferFeesRequest(true));
        acceptResp.EnsureSuccessStatusCode();
        var acceptedDto = (await acceptResp.Content.ReadFromJsonAsync<ApiResponse<UnitTransferRequestDto>>(JsonOpts))!.Data!;
        Assert.NotNull(acceptedDto.CustomerAcceptedAt);

        // 4. Manager assigned ONLY to destination Facility 2 attempts to approve -> 403 Forbidden; source Manager 30 (Facility 1) approves directly -> 200 PendingPayment
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ThreeKnightStorageDbContext>();
            var pwHash = BCrypt.Net.BCrypt.HashPassword("Pass@123");
            db.Users.Add(new User { Id = 31, Email = "mgr2@test.local", PhoneNumber = "0903000031", PasswordHash = pwHash, Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now });
            db.EmployeeProfiles.Add(new EmployeeProfile { UserId = 31, EmployeeCode = "MGR-02", FullName = "Manager Fac2", EmploymentStatus = "active", CreatedAt = now, UpdatedAt = now });
            db.UserRoles.Add(new UserRole { UserId = 31, RoleId = 3, GrantedAt = now });
            db.StaffFacilityAssignments.Add(new StaffFacilityAssignment
            {
                Id = 10,
                EmployeeId = 31,
                FacilityId = 2,
                AssignmentRole = StaffAssignmentRoles.FacilityManager,
                StartsAt = now.AddDays(-5)
            });
            await db.SaveChangesAsync();
        }

        var mgr2Login = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = "mgr2@test.local", Password = "Pass@123" });
        mgr2Login.EnsureSuccessStatusCode();
        var mgr2Token = (await mgr2Login.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(JsonOpts))!.Data!.AccessToken;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", mgr2Token);
        var forbiddenDest = await client.PutAsJsonAsync(
            $"/api/manager/transfer-requests/{createdDto.Id}/decide",
            new ManagerDecideTransferRequest { Decision = ApprovalDecisionConstants.Approved });
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenDest.StatusCode);

        // Source Manager (Facility 1 ONLY) lists & approves transfer to Facility 2 without needing Fac2 permission -> 200 PendingPayment + Invoice created
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", mgrToken);
        var listResp = await client.GetFromJsonAsync<ApiResponse<IReadOnlyList<ManagerTransferRequestDto>>>("/api/manager/facilities/1/transfer-requests", JsonOpts);
        var listed = Assert.Single(listResp!.Data!);
        Assert.Equal(createdDto.Id, listed.Id);
        Assert.Equal(createdDto.SupportTicketId, listed.SupportTicketId);
        Assert.Equal(150_000m, listed.ProcessingFee);

        var decideResp = await client.PutAsJsonAsync(
            $"/api/manager/transfer-requests/{createdDto.Id}/decide",
            new ManagerDecideTransferRequest { Decision = ApprovalDecisionConstants.Approved });
        decideResp.EnsureSuccessStatusCode();
        var decidedDto = (await decideResp.Content.ReadFromJsonAsync<ApiResponse<ManagerTransferRequestDto>>(JsonOpts))!.Data!;
        Assert.Equal(TransferRequestStatusConstants.PendingPayment, decidedDto.Status);
        Assert.Equal(201L, decidedDto.ToUnitId);

        long approvedInvoiceId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ThreeKnightStorageDbContext>();
            var inv = await db.Invoices.SingleAsync(i => i.BillingPeriod == $"{TransferConstants.BillingPeriodPrefix}{createdDto.Id}");
            approvedInvoiceId = inv.Id;
        }

        // 6. SePay webhook after customer consent & Manager approval -> Paid, awaiting 2-stage Staff handover
        var webhookReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay")
        {
            Content = JsonContent.Create(new SePayWebhookPayload
            {
                Id = 88001,
                TransferAmount = decidedDto.TotalPaidAmount,
                TransferType = "in",
                Content = $"DH{approvedInvoiceId}",
                ReferenceCode = "FT-HTTP-G1"
            })
        };
        webhookReq.Headers.Add("X-Api-Key", factory.SePayApiKey);
        var webhookResp = await client.SendAsync(webhookReq);
        webhookResp.EnsureSuccessStatusCode();
        var webhookBody = await webhookResp.Content.ReadFromJsonAsync<ApiResponse<SePayWebhookResultDto>>(JsonOpts);
        Assert.Equal("transfer_paid_awaiting_handover", webhookBody!.Data!.Action);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ThreeKnightStorageDbContext>();
            var paidTransfer = await db.UnitTransferRequests.FindAsync(createdDto.Id);
            Assert.Equal(TransferRequestStatusConstants.Paid, paidTransfer!.Status);
        }

        // 7. Source facility staff/manager lists handover queue & confirms transfer_move_out
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", mgrToken);
        var sourceHandovers = await client.GetFromJsonAsync<ApiResponse<IReadOnlyList<StaffTransferHandoverDto>>>("/api/staff/transfer-handovers?facilityId=1", JsonOpts);
        Assert.Equal("awaiting_move_out", Assert.Single(sourceHandovers!.Data!).Stage);

        var moveOutResp = await client.PostAsJsonAsync("/api/staff/qr/confirm-action", new StaffConfirmQrActionRequest(
            ActionType: StaffActionConstants.TransferMoveOut,
            TransferRequestId: createdDto.Id,
            Notes: "Source unit verified empty"));
        moveOutResp.EnsureSuccessStatusCode();

        // 8. Destination facility staff/manager lists handover queue & confirms transfer_move_in -> issues new 6-digit PIN
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", mgr2Token);
        var destHandovers = await client.GetFromJsonAsync<ApiResponse<IReadOnlyList<StaffTransferHandoverDto>>>("/api/staff/transfer-handovers?facilityId=2", JsonOpts);
        Assert.Equal("awaiting_move_in", Assert.Single(destHandovers!.Data!).Stage);

        var moveInResp = await client.PostAsJsonAsync("/api/staff/qr/confirm-action", new StaffConfirmQrActionRequest(
            ActionType: StaffActionConstants.TransferMoveIn,
            TransferRequestId: createdDto.Id,
            Notes: "Destination unit handed over"));
        moveInResp.EnsureSuccessStatusCode();
        var moveInBody = await moveInResp.Content.ReadFromJsonAsync<ApiResponse<StaffConfirmQrActionResultDto>>(JsonOpts);
        Assert.Matches(@"^\d{6}$", moveInBody!.Data!.IssuedPin ?? string.Empty);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ThreeKnightStorageDbContext>();
            var completedTransfer = await db.UnitTransferRequests.FindAsync(createdDto.Id);
            Assert.Equal(TransferRequestStatusConstants.Completed, completedTransfer!.Status);
            Assert.Equal(2, (await db.RentalAgreements.FindAsync(500L))!.FacilityId);
        }
    }

    [Fact]
    public void SqlServerDesignModel_MapsSupportTicketIdForeignKeyAndFilteredIndex()
    {
        using var db = new ThreeKnightStorageDbContext(
            new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
                .UseSqlServer("Server=localhost;Database=Group1TransferModelInspectionOnly;Trusted_Connection=True;TrustServerCertificate=True;")
                .Options);
        var designModel = db.GetService<IDesignTimeModel>().Model;
        var transferEntity = designModel.FindEntityType(typeof(UnitTransferRequest))!;

        var prop = transferEntity.FindProperty(nameof(UnitTransferRequest.SupportTicketId));
        Assert.NotNull(prop);
        Assert.True(prop!.IsNullable);
        Assert.Equal("support_ticket_id", prop.GetColumnName());

        Assert.Contains(transferEntity.GetForeignKeys(), fk =>
            fk.GetConstraintName() == "FK_unit_transfer_requests_support_ticket" &&
            fk.DeleteBehavior == DeleteBehavior.ClientSetNull);

        var idx = Assert.Single(transferEntity.GetIndexes(), i =>
            i.GetDatabaseName() == "unit_transfer_requests_support_ticket_id_idx");
        Assert.Equal("([support_ticket_id] IS NOT NULL)", idx.GetFilter());
    }
}
