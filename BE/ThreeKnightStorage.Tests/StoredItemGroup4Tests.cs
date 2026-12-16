using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Customer.Rentals;
using ThreeKnightStorage.Contracts.Customer.SupportTickets;
using ThreeKnightStorage.Controllers;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;
using Xunit;

namespace ThreeKnightStorage.Tests;

public class StoredItemGroup4Tests
{
    private static ThreeKnightStorageDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase($"StoredItemsG4_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static FacilityStaffService CreateStaffService(ThreeKnightStorageDbContext db) =>
        new(db, Options.Create(new PaymentSettings { SePay = new SePayConfig { InvoicePrefix = "DH" } }));

    private static async Task<(
        User Customer,
        User OtherCustomer,
        User StaffFac1,
        User StaffFac2,
        Facility Facility1,
        RentalAgreement Agreement,
        StorageUnit Unit,
        DateTimeOffset Now)> SeedScenarioAsync(ThreeKnightStorageDbContext db)
    {
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        var customer = new User { Id = 10, Email = "cust10@g4.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var otherCustomer = new User { Id = 11, Email = "cust11@g4.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var staffFac1 = new User { Id = 20, Email = "staff20@g4.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var staffFac2 = new User { Id = 21, Email = "staff21@g4.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        db.Users.AddRange(customer, otherCustomer, staffFac1, staffFac2);

        db.CustomerProfiles.AddRange(
            new CustomerProfile { UserId = 10, FullName = "Customer Ten", CreatedAt = now, UpdatedAt = now },
            new CustomerProfile { UserId = 11, FullName = "Customer Eleven", CreatedAt = now, UpdatedAt = now });
        db.EmployeeProfiles.AddRange(
            new EmployeeProfile { UserId = 20, EmployeeCode = "STF-20", FullName = "Staff Fac1", EmploymentStatus = "active", CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 21, EmployeeCode = "STF-21", FullName = "Staff Fac2", EmploymentStatus = "active", CreatedAt = now, UpdatedAt = now });

        var fac1 = new Facility { Id = 1, Code = "FAC-1", Name = "Facility 1", AddressLine = "1 St", City = "HCMC", Timezone = "Asia/Ho_Chi_Minh", Status = FacilityStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var fac2 = new Facility { Id = 2, Code = "FAC-2", Name = "Facility 2", AddressLine = "2 St", City = "HCMC", Timezone = "Asia/Ho_Chi_Minh", Status = FacilityStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        db.Facilities.AddRange(fac1, fac2);

        db.StaffFacilityAssignments.AddRange(
            new StaffFacilityAssignment { Id = 1, EmployeeId = 20, FacilityId = 1, AssignmentRole = StaffAssignmentRoles.FacilityStaff, StartsAt = now.AddDays(-5) },
            new StaffFacilityAssignment { Id = 2, EmployeeId = 21, FacilityId = 2, AssignmentRole = StaffAssignmentRoles.FacilityStaff, StartsAt = now.AddDays(-5) });

        var smallType = new UnitType
        {
            Id = 1,
            Code = "S",
            Name = "Small 3m2",
            WidthM = 1.5m,
            LengthM = 2m,
            HeightM = 2.5m,
            AreaM2 = 3m,
            VolumeM3 = 7.5m,
            MaxWeightKg = 500m,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.UnitTypes.Add(smallType);

        var unit = new StorageUnit
        {
            Id = 101,
            FacilityId = 1,
            UnitTypeId = 1,
            UnitCode = "F1-S01",
            PhysicalStatus = StorageUnitStatusConstants.Occupied,
            IsListed = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.StorageUnits.Add(unit);

        var agreement = new RentalAgreement
        {
            Id = 500,
            AgreementNo = "AGR-G4-500",
            ReservationId = 400,
            CustomerId = 10,
            FacilityId = 1,
            PolicyVersionId = 1,
            StartDate = today.AddDays(-10),
            EndDate = today.AddDays(50),
            MonthlyRateSnapshot = 1_000_000m,
            DepositSnapshot = 1_000_000m,
            DepositBalance = 1_000_000m,
            Status = RentalAgreementStatusConstants.Active,
            CheckedInAt = now.AddDays(-10),
            CreatedAt = now.AddDays(-10),
            UpdatedAt = now
        };
        db.RentalAgreements.Add(agreement);

        db.UnitAllocations.Add(new UnitAllocation
        {
            Id = 600,
            AgreementId = 500,
            StorageUnitId = 101,
            AllocationKind = AllocationKindConstants.Rental,
            AllocationStartDate = today.AddDays(-10),
            AllocationEndDate = today.AddDays(50),
            Status = AllocationStatusConstants.Active
        });

        await db.SaveChangesAsync();
        return (customer, otherCustomer, staffFac1, staffFac2, fac1, agreement, unit, now);
    }

    [Fact]
    public async Task StoredItemDeclarationAndStaffVerification_AreDecommissioned()
    {
        await using var db = CreateDbContext();
        var (customer, _, staffFac1, _, _, agreement, _, _) = await SeedScenarioAsync(db);
        var itemService = new CustomerStoredItemService(db);
        var staffService = CreateStaffService(db);

        var declareEx = await Assert.ThrowsAsync<AppForbiddenException>(() =>
            itemService.DeclareStoredItemsAsync(customer.Id, agreement.Id, new DeclareStoredItemsRequest(
                [new CreateStoredItemDto("Hộp hồ sơ", StoredItemCategoryConstants.Documents, null, 2, 100_000m)])));
        Assert.Equal(StoredItemErrors.FeatureDecommissioned.Code, declareEx.Error.Code);

        var updateEx = await Assert.ThrowsAsync<AppForbiddenException>(() =>
            itemService.UpdateStoredItemAsync(customer.Id, agreement.Id, 1L, new UpdateStoredItemRequest(
                "Hộp hồ sơ", StoredItemCategoryConstants.Documents, null, 2, 100_000m, ItemRiskClassificationConstants.Standard, null)));
        Assert.Equal(StoredItemErrors.FeatureDecommissioned.Code, updateEx.Error.Code);

        var deleteEx = await Assert.ThrowsAsync<AppForbiddenException>(() =>
            itemService.DeleteStoredItemAsync(customer.Id, agreement.Id, 1L));
        Assert.Equal(StoredItemErrors.FeatureDecommissioned.Code, deleteEx.Error.Code);

        var verifyEx = await Assert.ThrowsAsync<AppForbiddenException>(() =>
            staffService.VerifyStoredItemAsync(staffFac1.Id, agreement.Id, 1L, new VerifyStoredItemRequest(null, "Checked")));
        Assert.Equal(StoredItemErrors.FeatureDecommissioned.Code, verifyEx.Error.Code);
    }

    [Fact]
    public async Task NewSupportTicket_DoesNotCaptureStoredItemSnapshot()
    {
        await using var db = CreateDbContext();
        var (customer, _, _, _, fac1, agreement, unit, now) = await SeedScenarioAsync(db);

        // Even if legacy stored item rows exist in DB, newly created support tickets must not snapshot stored items
        db.StoredItems.Add(new StoredItem
        {
            Id = 900,
            AgreementId = agreement.Id,
            ItemName = "Legacy Item",
            Category = StoredItemCategoryConstants.Personal,
            Quantity = 1,
            EstimatedValue = 500_000m,
            DeclaredAt = now.AddDays(-5),
            UpdatedAt = now.AddDays(-5)
        });
        await db.SaveChangesAsync();

        var ticketService = new CustomerSupportTicketService(db);
        var createdTicket = await ticketService.CreateTicketAsync(customer.Id, new CreateSupportTicketRequest(
            FacilityId: fac1.Id,
            AgreementId: agreement.Id,
            StorageUnitId: unit.Id,
            Category: TicketCategoryConstants.Maintenance,
            Priority: TicketPriorityConstants.High,
            Subject: "Rò rỉ nước trần kho",
            Description: "Đề nghị kiểm tra chống thấm khu vực ô kho",
            Attachments: null));

        var ticketDetail = await ticketService.GetTicketDetailAsync(customer.Id, createdTicket.Id);
        Assert.Null(ticketDetail.StoredItemsSnapshot);
    }

    [Fact]
    public async Task LegacyReadCompatibility_EnforcesOwnershipAndFacilityScope_AndControllersRemoveItemRoutes()
    {
        await using var db = CreateDbContext();
        var (_, otherCustomer, _, staffFac2, _, agreement, _, _) = await SeedScenarioAsync(db);
        var itemService = new CustomerStoredItemService(db);
        var staffService = CreateStaffService(db);

        await Assert.ThrowsAsync<AppNotFoundException>(() =>
            itemService.GetStoredItemHistoryAsync(otherCustomer.Id, agreement.Id));

        await Assert.ThrowsAsync<AppForbiddenException>(() =>
            staffService.GetAgreementStoredItemsAsync(staffFac2.Id, agreement.Id));
        await Assert.ThrowsAsync<AppForbiddenException>(() =>
            staffService.GetAgreementStoredItemHistoryAsync(staffFac2.Id, agreement.Id));

        // Verify stored-item mutation/verification endpoints were removed from Customer & Staff controllers
        Assert.Null(typeof(CustomerRentalsController).GetMethod("DeclareStoredItems"));
        Assert.Null(typeof(CustomerRentalsController).GetMethod("UpdateStoredItem"));
        Assert.Null(typeof(CustomerRentalsController).GetMethod("DeleteStoredItem"));
        Assert.Null(typeof(CustomerRentalsController).GetMethod("GetDeclaredStoredItems"));

        Assert.Null(typeof(RentalsV1Controller).GetMethod("DeclareStoredItems"));
        Assert.Null(typeof(RentalsV1Controller).GetMethod("UpdateStoredItem"));
        Assert.Null(typeof(RentalsV1Controller).GetMethod("DeleteStoredItem"));
        Assert.Null(typeof(RentalsV1Controller).GetMethod("GetStoredItems"));

        Assert.Null(typeof(StaffController).GetMethod("VerifyAgreementStoredItem"));
        Assert.Null(typeof(StaffController).GetMethod("GetAgreementStoredItems"));

        // Verify new handover baseline comparison endpoint exists on both StaffController and StaffV1Controller
        Assert.NotNull(typeof(StaffController).GetMethod("GetAgreementHandoverComparison"));
        Assert.NotNull(typeof(StaffV1Controller).GetMethod("GetAgreementHandoverComparison"));

        // Verify controller-level RBAC attributes remain strictly enforced
        var staffAuth = typeof(StaffController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(staffAuth);
        Assert.Equal(RoleConstants.StaffOrManager, staffAuth!.Roles);
        Assert.DoesNotContain(RoleConstants.Customer, staffAuth.Roles!);

        var customerAuth = typeof(CustomerRentalsController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(customerAuth);
        Assert.Contains(RoleConstants.Customer, customerAuth!.Roles!);
    }
}
