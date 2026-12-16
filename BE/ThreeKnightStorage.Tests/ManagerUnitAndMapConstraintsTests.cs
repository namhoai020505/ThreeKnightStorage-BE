using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using ThreeKnightStorage.Contracts.Manager;
using ThreeKnightStorage.Domain.Common;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;
using Xunit;

namespace ThreeKnightStorage.Tests;

public class ManagerUnitAndMapConstraintsTests
{
    private static ThreeKnightStorageDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static async Task SeedBaseFacilityAsync(ThreeKnightStorageDbContext db, long facilityId = 1, long managerUserId = 10)
    {
        var now = DateTimeOffset.UtcNow;
        db.Facilities.Add(new Facility
        {
            Id = facilityId,
            Code = $"FAC-{facilityId}",
            Name = $"Facility {facilityId}",
            AddressLine = "123 Main St",
            City = "HCM",
            Timezone = "Asia/Ho_Chi_Minh",
            Status = "active",
            CreatedAt = now,
            UpdatedAt = now
        });

        db.Users.Add(new User
        {
            Id = managerUserId,
            Email = $"manager{managerUserId}@test.local",
            PasswordHash = "hash",
            Status = UserStatusConstants.Active,
            CreatedAt = now,
            UpdatedAt = now
        });
        db.EmployeeProfiles.Add(new EmployeeProfile
        {
            UserId = managerUserId,
            EmployeeCode = $"MGR-{managerUserId}",
            FullName = "Manager Test",
            EmploymentStatus = "active",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.StaffFacilityAssignments.Add(new StaffFacilityAssignment
        {
            Id = facilityId * 100 + managerUserId,
            EmployeeId = managerUserId,
            FacilityId = facilityId,
            AssignmentRole = RoleConstants.FacilityManager,
            StartsAt = now.AddDays(-5)
        });

        db.UnitTypes.Add(new UnitType
        {
            Id = 1,
            Code = "DRY-S",
            Name = "Kho hàng khô",
            WidthM = 1.5m,
            LengthM = 2m,
            HeightM = 2.5m,
            AreaM2 = 3m,
            VolumeM3 = 7.5m,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        });

        db.FacilityAreas.AddRange(
            new FacilityArea
            {
                Id = 1,
                FacilityId = facilityId,
                Code = "F1-ZA",
                Name = "Tầng 1 - Khu A",
                AreaType = "zone",
                DisplayOrder = 1,
                MapMetadata = "{}"
            },
            new FacilityArea
            {
                Id = 2,
                FacilityId = facilityId,
                Code = "F2-ZB",
                Name = "Tầng 2 - Khu B",
                AreaType = "zone",
                DisplayOrder = 2,
                MapMetadata = "{}"
            });

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task CreateUnit_EnforcesStatusCodeDimensionImageAndCategoryInvariants()
    {
        await using var db = CreateDb();
        await SeedBaseFacilityAsync(db);
        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);

        // INV-01: Cannot manually create unit in occupied / reserved / pending_inspection
        var exOccupied = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.CreateUnitAsync(1, new ManagerCreateStorageUnitRequest
            {
                UnitCode = "A-101",
                UnitTypeId = 1,
                PhysicalStatus = StorageUnitStatusConstants.Occupied
            }, 10, false));
        Assert.Equal(ManagerErrors.UnitSystemManagedStatusForbidden.Code, Assert.IsAssignableFrom<IHasAppError>(exOccupied).Error.Code);

        var exPendingInsp = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.CreateUnitAsync(1, new ManagerCreateStorageUnitRequest
            {
                UnitCode = "A-102",
                UnitTypeId = 1,
                PhysicalStatus = StorageUnitStatusConstants.PendingInspection
            }, 10, false));
        Assert.Equal(ManagerErrors.UnitCreateStatusNotAllowed.Code, Assert.IsAssignableFrom<IHasAppError>(exPendingInsp).Error.Code);

        // INV-05: Reject invalid code with spaces/special chars
        var exCode = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.CreateUnitAsync(1, new ManagerCreateStorageUnitRequest
            {
                UnitCode = "A 101 !@#",
                UnitTypeId = 1
            }, 10, false));
        Assert.Equal(ManagerErrors.UnitInvalidCodeFormat.Code, Assert.IsAssignableFrom<IHasAppError>(exCode).Error.Code);

        // INV-05: Reject negative/oversized dimensions & mismatched CustomAreaM2
        var exDim = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.CreateUnitAsync(1, new ManagerCreateStorageUnitRequest
            {
                UnitCode = "A-103",
                UnitTypeId = 1,
                LengthM = -2m,
                WidthM = 2m,
                HeightM = 2.5m
            }, 10, false));
        Assert.Equal("Manager.UnitInvalidDimensions", Assert.IsAssignableFrom<IHasAppError>(exDim).Error.Code);

        var exMismatchArea = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.CreateUnitAsync(1, new ManagerCreateStorageUnitRequest
            {
                UnitCode = "A-104",
                UnitTypeId = 1,
                LengthM = 2m,
                WidthM = 2m,
                HeightM = 2.5m,
                CustomAreaM2 = 15m
            }, 10, false));
        Assert.Equal("Manager.UnitInvalidDimensions", Assert.IsAssignableFrom<IHasAppError>(exMismatchArea).Error.Code);

        // INV-05: Reject Base64 data URI in ImageUrl
        var exBase64 = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.CreateUnitAsync(1, new ManagerCreateStorageUnitRequest
            {
                UnitCode = "A-105",
                UnitTypeId = 1,
                ImageUrl = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAUA"
            }, 10, false));
        Assert.Equal(ManagerErrors.UnitInvalidImageUrl.Code, Assert.IsAssignableFrom<IHasAppError>(exBase64).Error.Code);

        // INV-05: Reject garbage category & non-positive explicit monthly rate
        var exCat = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.CreateUnitAsync(1, new ManagerCreateStorageUnitRequest
            {
                UnitCode = "A-106",
                UnitTypeId = 1,
                StorageCategory = "12345"
            }, 10, false));
        Assert.Equal(ManagerErrors.UnitInvalidCategory.Code, Assert.IsAssignableFrom<IHasAppError>(exCat).Error.Code);

        var exRate = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.CreateUnitAsync(1, new ManagerCreateStorageUnitRequest
            {
                UnitCode = "A-107",
                UnitTypeId = 1,
                CustomMonthlyRate = -500m
            }, 10, false));
        Assert.Equal("Manager.UnitInvalidMonthlyRate", Assert.IsAssignableFrom<IHasAppError>(exRate).Error.Code);

        // INV-03: Creating unit as out_of_service automatically forces IsListed = false
        var outOfSvc = await service.CreateUnitAsync(1, new ManagerCreateStorageUnitRequest
        {
            UnitCode = "A-108",
            UnitTypeId = 1,
            AreaId = 1,
            PhysicalStatus = StorageUnitStatusConstants.OutOfService,
            IsListed = true,
            ImageUrl = "/uploads/unit-a108.png",
            Notes = "Đang sửa cửa"
        }, 10, false);
        Assert.False(outOfSvc.IsListed);
        Assert.Equal("/uploads/unit-a108.png", outOfSvc.ImageUrl);
        Assert.Equal("Đang sửa cửa", outOfSvc.Notes);
        var savedEntity = await db.StorageUnits.SingleAsync(u => u.Id == outOfSvc.Id);
        Assert.Equal("Đang sửa cửa", savedEntity.Notes); // Never polluted with [IMG:...]
    }

    [Fact]
    public async Task UpdateUnit_OccupiedUnit_BlocksAllStatusTransitionsAndStructuralMutations_AllowsNotesAndImage()
    {
        await using var db = CreateDb();
        await SeedBaseFacilityAsync(db);
        var now = DateTimeOffset.UtcNow;

        db.StorageUnits.Add(new StorageUnit
        {
            Id = 50,
            FacilityId = 1,
            UnitTypeId = 1,
            AreaId = 1,
            UnitCode = "A-150",
            FloorLabel = "1",
            ZoneLabel = "A",
            PhysicalStatus = StorageUnitStatusConstants.Occupied,
            CustomLengthM = 2m,
            CustomWidthM = 1.5m,
            CustomHeightM = 2.5m,
            CustomAreaM2 = 3m,
            StorageCategory = "Kho hàng khô",
            CustomMonthlyRate = 600_000m,
            IsListed = true,
            CreatedAt = now,
            UpdatedAt = now
        });
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);

        // INV-02: Previously bypassed 2-step attack (occupied -> cleaning -> available) is NOW BLOCKED!
        var exCleaning = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.UpdateUnitAsync(50, new ManagerUpdateStorageUnitRequest
            {
                PhysicalStatus = StorageUnitStatusConstants.Cleaning
            }, 10, false));
        Assert.Equal(ManagerErrors.UnitOccupiedCannotModify.Code, Assert.IsAssignableFrom<IHasAppError>(exCleaning).Error.Code);

        // INV-02: Structural & pricing fields are locked while occupied
        var exResize = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.UpdateUnitAsync(50, new ManagerUpdateStorageUnitRequest
            {
                LengthM = 5m,
                WidthM = 4m
            }, 10, false));
        Assert.Equal(ManagerErrors.UnitOccupiedSpecsLocked.Code, Assert.IsAssignableFrom<IHasAppError>(exResize).Error.Code);

        var exRename = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.UpdateUnitAsync(50, new ManagerUpdateStorageUnitRequest
            {
                UnitCode = "Z-999"
            }, 10, false));
        Assert.Equal(ManagerErrors.UnitOccupiedSpecsLocked.Code, Assert.IsAssignableFrom<IHasAppError>(exRename).Error.Code);

        // Allowed: updating non-structural metadata (Notes & ImageUrl) succeeds without overwriting price
        var updated = await service.UpdateUnitAsync(50, new ManagerUpdateStorageUnitRequest
        {
            Notes = "Khách cần giữ yên tĩnh",
            ImageUrl = "https://cdn.threeknight.vn/units/a150.webp"
        }, 10, false);
        Assert.Equal("Khách cần giữ yên tĩnh", updated.Notes);
        Assert.Equal("https://cdn.threeknight.vn/units/a150.webp", updated.ImageUrl);
        Assert.Equal(600_000m, updated.CustomMonthlyRate);
    }

    [Fact]
    public async Task UpdateUnit_EnforcesTransitionMatrix_ListingCoherence_PricePreservation_AndAuditHistory()
    {
        await using var db = CreateDb();
        await SeedBaseFacilityAsync(db);
        var now = DateTimeOffset.UtcNow;

        db.PricingConfigs.Add(new PricingConfig { Id = 1, PricePerSquareMeter = 300_000m, UpdatedAt = now });
        db.StorageUnits.Add(new StorageUnit
        {
            Id = 60,
            FacilityId = 1,
            UnitTypeId = 1,
            AreaId = 1,
            UnitCode = "A-160",
            PhysicalStatus = StorageUnitStatusConstants.Available,
            CustomLengthM = 2m,
            CustomWidthM = 1.5m,
            CustomHeightM = 2.5m,
            CustomAreaM2 = 3m,
            StorageCategory = "Kho hàng khô",
            CustomMonthlyRate = 777_000m, // Custom negotiated/override rate
            IsListed = true,
            CreatedAt = now,
            UpdatedAt = now
        });
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);

        // INV-01: Cannot manually transition available -> occupied or reserved
        var exManualOcc = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.UpdateUnitAsync(60, new ManagerUpdateStorageUnitRequest
            {
                PhysicalStatus = StorageUnitStatusConstants.Occupied
            }, 10, false));
        Assert.Equal(ManagerErrors.UnitSystemManagedStatusForbidden.Code, Assert.IsAssignableFrom<IHasAppError>(exManualOcc).Error.Code);

        // INV-03 & INV-04 & INV-07: Transition to out_of_service auto-unlists, PRESERVES 777,000 custom rate, and records UnitStatusHistory with ChangedBy
        var toOutOfSvc = await service.UpdateUnitAsync(60, new ManagerUpdateStorageUnitRequest
        {
            PhysicalStatus = StorageUnitStatusConstants.OutOfService,
            StatusChangeReason = "Sửa chữa hệ thống điện"
        }, 10, false);
        Assert.Equal(StorageUnitStatusConstants.OutOfService, toOutOfSvc.PhysicalStatus);
        Assert.False(toOutOfSvc.IsListed);
        Assert.Equal(777_000m, toOutOfSvc.CustomMonthlyRate); // Preserved, NOT overwritten to 900,000!

        var history = await db.UnitStatusHistories.SingleAsync(h => h.StorageUnitId == 60);
        Assert.Equal(StorageUnitStatusConstants.Available, history.OldStatus);
        Assert.Equal(StorageUnitStatusConstants.OutOfService, history.NewStatus);
        Assert.Equal(10L, history.ChangedBy);
        Assert.Equal("Sửa chữa hệ thống điện", history.Reason);

        // INV-03: Cannot set IsListed = true while out_of_service
        var exListOos = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.UpdateUnitAsync(60, new ManagerUpdateStorageUnitRequest { IsListed = true }, 10, false));
        Assert.Equal(ManagerErrors.UnitOutOfServiceCannotBeListed.Code, Assert.IsAssignableFrom<IHasAppError>(exListOos).Error.Code);

        // INV-03: SQL-aligned state machine forbids out_of_service -> pending_inspection
        var exInvalidTransition = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.UpdateUnitAsync(60, new ManagerUpdateStorageUnitRequest
            {
                PhysicalStatus = StorageUnitStatusConstants.PendingInspection
            }, 10, false));
        Assert.Equal("Manager.UnitInvalidStatusTransition", Assert.IsAssignableFrom<IHasAppError>(exInvalidTransition).Error.Code);
    }

    [Fact]
    public async Task UpdateMapLayout_EnforcesBoundsCollisionOccupancyLock_AndTwoWaySyncsAreaAndLabels()
    {
        await using var db = CreateDb();
        await SeedBaseFacilityAsync(db);
        var now = DateTimeOffset.UtcNow;

        db.StorageUnits.AddRange(
            new StorageUnit
            {
                Id = 71,
                FacilityId = 1,
                UnitTypeId = 1,
                AreaId = 1,
                UnitCode = "A-101",
                FloorLabel = "1",
                ZoneLabel = "A",
                PhysicalStatus = StorageUnitStatusConstants.Available,
                CreatedAt = now,
                UpdatedAt = now
            },
            new StorageUnit
            {
                Id = 72,
                FacilityId = 1,
                UnitTypeId = 1,
                AreaId = 1,
                UnitCode = "A-102",
                FloorLabel = "1",
                ZoneLabel = "A",
                PhysicalStatus = StorageUnitStatusConstants.Occupied,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.UnitMapPositions.AddRange(
            new UnitMapPosition { UnitId = 71, AreaId = 1, X = 5, Y = 5, Width = 22, Height = 16, RotationDegrees = 0, Metadata = "{}" },
            new UnitMapPosition { UnitId = 72, AreaId = 1, X = 32, Y = 5, Width = 22, Height = 16, RotationDegrees = 0, Metadata = "{}" });
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);

        // INV-06: Reject negative coordinates
        var exNeg = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.UpdateMapLayoutAsync(1, new ManagerUpdateMapLayoutRequest
            {
                Positions = [new() { UnitId = 71, AreaId = 1, X = -5, Y = 5, Width = 22, Height = 16 }]
            }, 10, false));
        Assert.Equal("Manager.MapLayoutInvalidPosition", Assert.IsAssignableFrom<IHasAppError>(exNeg).Error.Code);

        // INV-06: Reject invalid JSON metadata
        var exJson = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.UpdateMapLayoutAsync(1, new ManagerUpdateMapLayoutRequest
            {
                Positions = [new() { UnitId = 71, AreaId = 1, X = 5, Y = 5, Width = 22, Height = 16, Metadata = "not-json" }]
            }, 10, false));
        Assert.Equal(ManagerErrors.MapLayoutInvalidMetadata.Code, Assert.IsAssignableFrom<IHasAppError>(exJson).Error.Code);

        // INV-06: Reject duplicate UnitId in same batch
        var exDup = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.UpdateMapLayoutAsync(1, new ManagerUpdateMapLayoutRequest
            {
                Positions =
                [
                    new() { UnitId = 71, AreaId = 1, X = 5, Y = 5, Width = 22, Height = 16 },
                    new() { UnitId = 71, AreaId = 1, X = 60, Y = 5, Width = 22, Height = 16 }
                ]
            }, 10, false));
        Assert.Equal("Manager.MapLayoutDuplicateUnit", Assert.IsAssignableFrom<IHasAppError>(exDup).Error.Code);

        // INV-06: Reject overlap with untouched existing unit A-102 at (32,5,22,16)
        var exOverlap = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.UpdateMapLayoutAsync(1, new ManagerUpdateMapLayoutRequest
            {
                Positions = [new() { UnitId = 71, AreaId = 1, X = 40, Y = 10, Width = 22, Height = 16 }]
            }, 10, false));
        Assert.Equal("Manager.MapLayoutOverlapDetected", Assert.IsAssignableFrom<IHasAppError>(exOverlap).Error.Code);

        // INV-02: Reject moving occupied unit A-102 to another area (Area 2)
        var exOccMove = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.UpdateMapLayoutAsync(1, new ManagerUpdateMapLayoutRequest
            {
                Positions = [new() { UnitId = 72, AreaId = 2, X = 5, Y = 5, Width = 22, Height = 16 }]
            }, 10, false));
        Assert.Equal(ManagerErrors.UnitOccupiedCannotMoveArea.Code, Assert.IsAssignableFrom<IHasAppError>(exOccMove).Error.Code);

        // INV-06: Moving available unit A-101 to Area 2 (F2-ZB) succeeds AND two-way syncs AreaId, FloorLabel="2", ZoneLabel="B"
        var updatedCount = await service.UpdateMapLayoutAsync(1, new ManagerUpdateMapLayoutRequest
        {
            Positions = [new() { UnitId = 71, AreaId = 2, X = 5, Y = 5, Width = 22, Height = 16 }]
        }, 10, false);
        Assert.Equal(1, updatedCount);

        var syncedUnit = await db.StorageUnits.SingleAsync(u => u.Id == 71);
        Assert.Equal(2L, syncedUnit.AreaId);
        Assert.Equal("2", syncedUnit.FloorLabel);
        Assert.Equal("B", syncedUnit.ZoneLabel);
    }
}
