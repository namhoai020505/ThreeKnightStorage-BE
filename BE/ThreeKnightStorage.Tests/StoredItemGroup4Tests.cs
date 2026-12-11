using System.Reflection;
using System.Text.Json;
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
    public async Task DeclareStoredItems_SmallUnit_HasNoItemCountQuota()
    {
        await using var db = CreateDbContext();
        var (customer, _, _, _, _, agreement, _, _) = await SeedScenarioAsync(db);
        var service = new CustomerStoredItemService(db);

        // 25 distinct small items (total quantity = 125) on a Small unit type must NOT be blocked by any quota
        var manyItems = Enumerable.Range(1, 25)
            .Select(i => new CreateStoredItemDto(
                ItemName: $"Hộp phụ kiện nhỏ #{i}",
                Category: StoredItemCategoryConstants.Personal,
                Description: "Nhiều vật dụng nhỏ gọn",
                Quantity: 5,
                EstimatedValue: 100_000m,
                RiskClassification: ItemRiskClassificationConstants.Standard))
            .ToList();

        var result = await service.DeclareStoredItemsAsync(customer.Id, agreement.Id, new DeclareStoredItemsRequest(manyItems));

        Assert.Equal(25, result.Items.Count);
        Assert.Equal(125, result.TotalItemsCount);
        Assert.Equal(12_500_000m, result.TotalEstimatedValue);
        Assert.All(result.Items, item =>
        {
            Assert.Equal(StoredItemDeclarationSourceConstants.CustomerDeclared, item.DeclarationSource);
            Assert.Equal(StoredItemVerificationStatusConstants.Unverified, item.VerificationStatus);
            Assert.Null(item.VerifiedBy);
            Assert.Null(item.VerifiedAt);
        });
    }

    [Fact]
    public async Task DeclareAndUpdate_KeepQuantityEstimatedValueAndProhibitedValidations()
    {
        await using var db = CreateDbContext();
        var (customer, _, _, _, _, agreement, _, _) = await SeedScenarioAsync(db);
        var service = new CustomerStoredItemService(db);

        // Quantity <= 0 on create
        var zeroQtyEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.DeclareStoredItemsAsync(customer.Id, agreement.Id, new DeclareStoredItemsRequest(
                [new CreateStoredItemDto("Sách", StoredItemCategoryConstants.Documents, null, Quantity: 0, EstimatedValue: 100m)])));
        Assert.Equal(StoredItemErrors.InvalidQuantity.Code, zeroQtyEx.Error.Code);

        // EstimatedValue < 0 on create
        var negValEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.DeclareStoredItemsAsync(customer.Id, agreement.Id, new DeclareStoredItemsRequest(
                [new CreateStoredItemDto("Sách", StoredItemCategoryConstants.Documents, null, Quantity: 1, EstimatedValue: -1m)])));
        Assert.Equal(StoredItemErrors.InvalidEstimatedValue.Code, negValEx.Error.Code);

        // Prohibited keywords on create
        var prohibCreateEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.DeclareStoredItemsAsync(customer.Id, agreement.Id, new DeclareStoredItemsRequest(
                [new CreateStoredItemDto("Bình xăng flammable", StoredItemCategoryConstants.Other, "dễ cháy", Quantity: 1, EstimatedValue: 50_000m)])));
        Assert.Equal(StoredItemErrors.ProhibitedItem.Code, prohibCreateEx.Error.Code);

        // Create valid item (estimated_value = 0 is valid)
        var declared = await service.DeclareStoredItemsAsync(customer.Id, agreement.Id, new DeclareStoredItemsRequest(
            [new CreateStoredItemDto("Sách giáo khoa", StoredItemCategoryConstants.Documents, "Sách cũ", Quantity: 2, EstimatedValue: 0m)]));
        var itemId = declared.Items[0].Id;

        // Prohibited keyword on update
        var prohibUpdateEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.UpdateStoredItemAsync(customer.Id, agreement.Id, itemId, new UpdateStoredItemRequest(
                "Hộp vũ khí cổ", StoredItemCategoryConstants.Other, null, 1, 100_000m, ItemRiskClassificationConstants.Standard, null)));
        Assert.Equal(StoredItemErrors.ProhibitedItem.Code, prohibUpdateEx.Error.Code);

        // Quantity <= 0 on update
        var updateQtyEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.UpdateStoredItemAsync(customer.Id, agreement.Id, itemId, new UpdateStoredItemRequest(
                "Sách giáo khoa", StoredItemCategoryConstants.Documents, null, 0, 100_000m, ItemRiskClassificationConstants.Standard, null)));
        Assert.Equal(StoredItemErrors.InvalidQuantity.Code, updateQtyEx.Error.Code);

        // EstimatedValue < 0 on update
        var updateNegEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.UpdateStoredItemAsync(customer.Id, agreement.Id, itemId, new UpdateStoredItemRequest(
                "Sách giáo khoa", StoredItemCategoryConstants.Documents, null, 1, -50m, ItemRiskClassificationConstants.Standard, null)));
        Assert.Equal(StoredItemErrors.InvalidEstimatedValue.Code, updateNegEx.Error.Code);
    }

    [Fact]
    public async Task CustomerCrudAfterCheckIn_WithOpenIncidentTicket_NotBlocked_AndPreservesAuditHistoryAndTicketSnapshot()
    {
        await using var db = CreateDbContext();
        var (customer, _, _, _, fac1, agreement, unit, _) = await SeedScenarioAsync(db);
        var itemService = new CustomerStoredItemService(db);
        var ticketService = new CustomerSupportTicketService(db);

        // 1. Customer declares 2 items after check-in (both unverified, no staff approval required)
        var declared = await itemService.DeclareStoredItemsAsync(customer.Id, agreement.Id, new DeclareStoredItemsRequest(
        [
            new CreateStoredItemDto("Laptop Dell XPS", StoredItemCategoryConstants.Electronics, "Còn nguyên hộp", 1, 25_000_000m, ItemRiskClassificationConstants.HighValue),
            new CreateStoredItemDto("Vali quần áo", StoredItemCategoryConstants.Clothing, "Vali xanh", 2, 1_500_000m, ItemRiskClassificationConstants.Standard)
        ]));
        var laptopId = declared.Items.Single(i => i.ItemName == "Laptop Dell XPS").Id;
        var suitcaseId = declared.Items.Single(i => i.ItemName == "Vali quần áo").Id;

        // 2. Customer creates an incident ticket while items are unverified -> allowed (AC-4.5) & captures snapshot (AC-4.3)
        var createdTicket = await ticketService.CreateTicketAsync(customer.Id, new CreateSupportTicketRequest(
            FacilityId: fac1.Id,
            AgreementId: agreement.Id,
            StorageUnitId: unit.Id,
            Category: TicketCategoryConstants.StoredItem,
            Priority: TicketPriorityConstants.High,
            Subject: "Phát hiện ẩm mốc gần thùng đồ",
            Description: "Kiểm tra giúp tình trạng hàng hóa trong kho",
            Attachments: null));

        // 3. Even while the incident ticket is OPEN, customer can still add, update, and delete items (not blocked)
        await itemService.DeclareStoredItemsAsync(customer.Id, agreement.Id, new DeclareStoredItemsRequest(
            [new CreateStoredItemDto("Thùng sách bổ sung", StoredItemCategoryConstants.Documents, "Mới mang thêm", 3, 200_000m)]));

        await itemService.UpdateStoredItemAsync(customer.Id, agreement.Id, laptopId, new UpdateStoredItemRequest(
            ItemName: "Laptop Dell XPS 15 (đã sửa)",
            Category: StoredItemCategoryConstants.Electronics,
            Description: "Đã đổi ghi chú",
            Quantity: 2,
            EstimatedValue: 30_000_000m,
            RiskClassification: ItemRiskClassificationConstants.HighValue,
            PhotoUrl: null));

        await itemService.DeleteStoredItemAsync(customer.Id, agreement.Id, suitcaseId);

        // 4. Verify immutable change history preserves old declarations for CREATE, UPDATE, and DELETE
        var history = await itemService.GetStoredItemHistoryAsync(customer.Id, agreement.Id);
        Assert.Contains(history, h => h.StoredItemId == laptopId && h.Action == AuditActionConstants.Create && h.OldValuesJson == null && h.NewValuesJson!.Contains("Laptop Dell XPS"));
        var laptopUpdateLog = Assert.Single(history, h => h.StoredItemId == laptopId && h.Action == AuditActionConstants.Update);
        Assert.Contains("Laptop Dell XPS", laptopUpdateLog.OldValuesJson);
        Assert.DoesNotContain("đã sửa", laptopUpdateLog.OldValuesJson);
        Assert.Contains("Laptop Dell XPS 15 (đã sửa)", laptopUpdateLog.NewValuesJson);

        var deleteLog = Assert.Single(history, h => h.StoredItemId == suitcaseId && h.Action == AuditActionConstants.Delete);
        Assert.Contains("Vali quần áo", deleteLog.OldValuesJson);
        Assert.Null(deleteLog.NewValuesJson);

        // 5. Verify ticket snapshot captured at ticket creation was NEVER overwritten by later edits or deletes
        var ticketDetail = await ticketService.GetTicketDetailAsync(customer.Id, createdTicket.Id);
        Assert.NotNull(ticketDetail.StoredItemsSnapshot);
        Assert.Equal(createdTicket.Id, ticketDetail.StoredItemsSnapshot!.TicketId);
        Assert.Equal(agreement.Id, ticketDetail.StoredItemsSnapshot.AgreementId);
        Assert.Equal(2, ticketDetail.StoredItemsSnapshot.Items.Count);
        Assert.Equal(3, ticketDetail.StoredItemsSnapshot.TotalItemsCount); // 1 laptop + 2 suitcases
        Assert.Equal(28_000_000m, ticketDetail.StoredItemsSnapshot.TotalEstimatedValue);
        Assert.Contains(ticketDetail.StoredItemsSnapshot.Items, i => i.Id == laptopId && i.ItemName == "Laptop Dell XPS" && i.Quantity == 1);
        Assert.Contains(ticketDetail.StoredItemsSnapshot.Items, i => i.Id == suitcaseId && i.ItemName == "Vali quần áo" && i.Quantity == 2);
    }

    [Fact]
    public async Task StaffVerification_RequiresCompletedPhysicalInspection_EnforcesFacilityScope_AndCustomerEditResetsVerification()
    {
        await using var db = CreateDbContext();
        var (customer, _, staffFac1, staffFac2, fac1, agreement, unit, now) = await SeedScenarioAsync(db);
        var itemService = new CustomerStoredItemService(db);
        var staffService = CreateStaffService(db);

        var declared = await itemService.DeclareStoredItemsAsync(customer.Id, agreement.Id, new DeclareStoredItemsRequest(
        [
            new CreateStoredItemDto("Ghế công thái học", StoredItemCategoryConstants.Furniture, null, 1, 5_000_000m),
            new CreateStoredItemDto("Màn hình 27 inch", StoredItemCategoryConstants.Electronics, null, 1, 6_000_000m)
        ]));
        var chairId = declared.Items.Single(i => i.ItemName == "Ghế công thái học").Id;
        var monitorId = declared.Items.Single(i => i.ItemName == "Màn hình 27 inch").Id;

        // 1. No inspection yet -> staff cannot verify
        var noInspEx = await Assert.ThrowsAsync<AppConflictException>(() =>
            staffService.VerifyStoredItemAsync(staffFac1.Id, agreement.Id, chairId, new VerifyStoredItemRequest(null, "Checked")));
        Assert.Equal(StoredItemErrors.PhysicalInspectionRequired.Code, noInspEx.Error.Code);

        // 2. Draft (incomplete) inspection -> still rejected
        var draftInspection = new Inspection
        {
            Id = 700,
            FacilityId = fac1.Id,
            StorageUnitId = unit.Id,
            AgreementId = agreement.Id,
            InspectedBy = staffFac1.Id,
            InspectionType = InspectionTypeConstants.Routine,
            Status = InspectionStatusConstants.Draft,
            CreatedAt = now
        };
        db.Inspections.Add(draftInspection);
        await db.SaveChangesAsync();

        var draftInspEx = await Assert.ThrowsAsync<AppConflictException>(() =>
            staffService.VerifyStoredItemAsync(staffFac1.Id, agreement.Id, chairId, new VerifyStoredItemRequest(draftInspection.Id, "Draft check")));
        Assert.Equal(StoredItemErrors.PhysicalInspectionRequired.Code, draftInspEx.Error.Code);

        // 3. Completed physical inspection exists
        var completedInspection = new Inspection
        {
            Id = 701,
            FacilityId = fac1.Id,
            StorageUnitId = unit.Id,
            AgreementId = agreement.Id,
            InspectedBy = staffFac1.Id,
            InspectionType = InspectionTypeConstants.CheckIn,
            Status = InspectionStatusConstants.Completed,
            OverallCondition = OverallConditionConstants.Good,
            Summary = "Kiểm tra thực tế tại kho lúc bàn giao",
            InspectedAt = now,
            CreatedAt = now
        };
        db.Inspections.Add(completedInspection);
        await db.SaveChangesAsync();

        // 4. Staff from another facility is forbidden
        var wrongFacEx = await Assert.ThrowsAsync<AppForbiddenException>(() =>
            staffService.VerifyStoredItemAsync(staffFac2.Id, agreement.Id, chairId, new VerifyStoredItemRequest(completedInspection.Id, "Cross-facility attempt")));
        Assert.Equal(StaffErrors.StaffNotAssignedToFacility.Code, wrongFacEx.Error.Code);

        // 5. Staff from assigned facility verifies ONLY the chair -> monitor remains unverified
        var verifiedChair = await staffService.VerifyStoredItemAsync(
            staffFac1.Id,
            agreement.Id,
            chairId,
            new VerifyStoredItemRequest(completedInspection.Id, "Đã đối chiếu trực tiếp còn nguyên tem"));

        Assert.Equal(StoredItemVerificationStatusConstants.Verified, verifiedChair.VerificationStatus);
        Assert.Equal(staffFac1.Id, verifiedChair.VerifiedBy);
        Assert.Equal("Staff Fac1", verifiedChair.VerifiedByName);
        Assert.NotNull(verifiedChair.VerifiedAt);
        Assert.Equal("Đã đối chiếu trực tiếp còn nguyên tem", verifiedChair.VerificationNote);
        Assert.Equal(completedInspection.Id, verifiedChair.VerifiedInspectionId);

        var staffItems = await staffService.GetAgreementStoredItemsAsync(staffFac1.Id, agreement.Id);
        var monitorDto = staffItems.Items.Single(i => i.Id == monitorId);
        Assert.Equal(StoredItemVerificationStatusConstants.Unverified, monitorDto.VerificationStatus);
        Assert.Null(monitorDto.VerifiedBy);

        // 6. Customer edits the verified chair -> resets to customer_declared + unverified (AC-4.4)
        var editedChair = await itemService.UpdateStoredItemAsync(customer.Id, agreement.Id, chairId, new UpdateStoredItemRequest(
            ItemName: "Ghế công thái học (thêm đệm)",
            Category: StoredItemCategoryConstants.Furniture,
            Description: "Khách tự cập nhật sau khi thêm đệm",
            Quantity: 2,
            EstimatedValue: 5_500_000m,
            RiskClassification: ItemRiskClassificationConstants.Standard,
            PhotoUrl: null));

        Assert.Equal(StoredItemDeclarationSourceConstants.CustomerDeclared, editedChair.DeclarationSource);
        Assert.Equal(StoredItemVerificationStatusConstants.Unverified, editedChair.VerificationStatus);
        Assert.Null(editedChair.VerifiedBy);
        Assert.Null(editedChair.VerifiedAt);
        Assert.Null(editedChair.VerificationNote);
        Assert.Null(editedChair.VerifiedInspectionId);

        // Verify staff history includes both VERIFY and the subsequent UPDATE preserving prior verified state in OldValuesJson
        var staffHistory = await staffService.GetAgreementStoredItemHistoryAsync(staffFac1.Id, agreement.Id, chairId);
        Assert.Contains(staffHistory, h => h.Action == AuditActionConstants.Verify && h.ActorUserId == staffFac1.Id);
        var postVerifyEdit = staffHistory.First(h => h.Action == AuditActionConstants.Update);
        using var oldDoc = JsonDocument.Parse(postVerifyEdit.OldValuesJson!);
        Assert.Equal(StoredItemVerificationStatusConstants.Verified, oldDoc.RootElement.GetProperty("verificationStatus").GetString());
        Assert.Equal(staffFac1.Id, oldDoc.RootElement.GetProperty("verifiedBy").GetInt64());
    }

    [Fact]
    public async Task Permissions_CustomerIsolationAndControllerRoles_AreEnforced()
    {
        await using var db = CreateDbContext();
        var (customer, otherCustomer, _, staffFac2, _, agreement, _, _) = await SeedScenarioAsync(db);
        var itemService = new CustomerStoredItemService(db);
        var staffService = CreateStaffService(db);

        // Another customer cannot declare or inspect history on someone else's agreement
        await Assert.ThrowsAsync<AppNotFoundException>(() =>
            itemService.DeclareStoredItemsAsync(otherCustomer.Id, agreement.Id, new DeclareStoredItemsRequest(
                [new CreateStoredItemDto("Đồ lạ", StoredItemCategoryConstants.Other, null, 1, 100m)])));
        await Assert.ThrowsAsync<AppNotFoundException>(() =>
            itemService.GetStoredItemHistoryAsync(otherCustomer.Id, agreement.Id));

        // Staff from another facility cannot inspect items or history
        await Assert.ThrowsAsync<AppForbiddenException>(() =>
            staffService.GetAgreementStoredItemsAsync(staffFac2.Id, agreement.Id));
        await Assert.ThrowsAsync<AppForbiddenException>(() =>
            staffService.GetAgreementStoredItemHistoryAsync(staffFac2.Id, agreement.Id));

        // Verify controller-level RBAC attributes keep Customer and Staff endpoints strictly separated
        var staffAuth = typeof(StaffController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(staffAuth);
        Assert.Equal(RoleConstants.StaffOrManager, staffAuth!.Roles);
        Assert.DoesNotContain(RoleConstants.Customer, staffAuth.Roles!);

        var customerAuth = typeof(CustomerRentalsController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(customerAuth);
        Assert.Contains(RoleConstants.Customer, customerAuth!.Roles!);
    }
}
