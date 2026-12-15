using System.Text.Json;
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

public class FacilityManagerServiceTests
{
    private ThreeKnightStorageDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new ThreeKnightStorageDbContext(options);
    }

    private async Task SeedFacilityAndManagerAsync(ThreeKnightStorageDbContext db, long facilityId, long managerUserId)
    {
        var facility = new Facility
        {
            Id = facilityId,
            Code = $"FAC-{facilityId}",
            Name = $"Facility {facilityId}",
            AddressLine = "123 Street",
            City = "City",
            Timezone = "Asia/Ho_Chi_Minh",
            Status = "active",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Facilities.Add(facility);

        var managerUser = new User
        {
            Id = managerUserId,
            Email = $"manager{managerUserId}@storage.local",
            Status = UserStatusConstants.Active,
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Users.Add(managerUser);

        var managerEmployee = new EmployeeProfile
        {
            UserId = managerUserId,
            EmployeeCode = $"EMP-MGR-{managerUserId}",
            FullName = $"Manager {managerUserId}",
            HireDate = new DateOnly(2024, 1, 1),
            EmploymentStatus = "active"
        };
        db.EmployeeProfiles.Add(managerEmployee);

        var assignment = new StaffFacilityAssignment
        {
            Id = managerUserId,
            FacilityId = facilityId,
            EmployeeId = managerUserId,
            AssignmentRole = RoleConstants.FacilityManager,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-10),
            EndsAt = null
        };
        db.StaffFacilityAssignments.Add(assignment);

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task EnsureAccess_NonAssignedManager_ThrowsDomainException()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);

        await SeedFacilityAndManagerAsync(db, 1, 10);

        // Act & Assert - Manager 99 has no assignment to facility 1
        var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.GetUnitsAsync(1, null, null, null, 1, 10, currentUserId: 99, isSystemAdmin: false));

        var hasError = Assert.IsAssignableFrom<IHasAppError>(ex);
        Assert.Equal(ManagerErrors.NotAssignedToFacility.Code, hasError.Error.Code);
    }

    [Fact]
    public async Task EnsureAccess_SystemAdmin_BypassesAssignmentCheck()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);

        await SeedFacilityAndManagerAsync(db, 1, 10);

        // Act - Admin user 999 with isSystemAdmin: true
        var result = await service.GetUnitsAsync(1, null, null, null, 1, 10, currentUserId: 999, isSystemAdmin: true);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(0, result.TotalCount);
    }

    [Fact]
    public async Task CreateUnitAsync_WithDuplicateUnitCode_ThrowsConflictException()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var unitType = new UnitType
        {
            Id = 1,
            Code = "SMALL",
            Name = "Small Unit",
            WidthM = 2,
            LengthM = 2,
            HeightM = 2,
            AreaM2 = 4,
            VolumeM3 = 8,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.UnitTypes.Add(unitType);

        var existingUnit = new StorageUnit
        {
            Id = 1,
            FacilityId = 1,
            UnitTypeId = 1,
            UnitCode = "U-101",
            PhysicalStatus = StorageUnitStatusConstants.Available,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.StorageUnits.Add(existingUnit);
        await db.SaveChangesAsync();

        // Act & Assert
        var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.CreateUnitAsync(1, new ManagerCreateStorageUnitRequest
            {
                UnitCode = "U-101",
                UnitTypeId = 1
            }, 10, false));

        var hasError = Assert.IsAssignableFrom<IHasAppError>(ex);
        Assert.Equal(ManagerErrors.UnitCodeAlreadyExists.Code, hasError.Error.Code);
    }

    [Fact]
    public async Task CreateUnitAsync_Success_ReturnsNewUnit()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var unitType = new UnitType
        {
            Id = 1,
            Code = "MED",
            Name = "Medium Unit",
            WidthM = 3,
            LengthM = 3,
            HeightM = 2.5m,
            AreaM2 = 9,
            VolumeM3 = 22.5m,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.UnitTypes.Add(unitType);
        await db.SaveChangesAsync();

        // Act
        var result = await service.CreateUnitAsync(1, new ManagerCreateStorageUnitRequest
        {
            UnitCode = "U-201",
            UnitTypeId = 1,
            FloorLabel = "Floor 2",
            ZoneLabel = "Zone B",
            PhysicalStatus = StorageUnitStatusConstants.Available,
            IsListed = true
        }, 10, false);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("U-201", result.UnitCode);
        Assert.Equal("MED", result.UnitTypeCode);
        Assert.Equal(9m, result.AreaM2);
        Assert.Equal(22.5m, result.VolumeM3);

        var saved = await db.StorageUnits.FirstOrDefaultAsync(u => u.UnitCode == "U-201");
        Assert.NotNull(saved);
        Assert.Equal("Floor 2", saved.FloorLabel);
    }

    [Fact]
    public async Task UpdateUnitAsync_OccupiedUnitChangePhysicalStatus_ThrowsException()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var unitType = new UnitType
        {
            Id = 1,
            Code = "MED",
            Name = "Medium Unit",
            WidthM = 3,
            LengthM = 3,
            HeightM = 2.5m,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.UnitTypes.Add(unitType);

        var occupiedUnit = new StorageUnit
        {
            Id = 5,
            FacilityId = 1,
            UnitTypeId = 1,
            UnitCode = "U-500",
            PhysicalStatus = StorageUnitStatusConstants.Occupied,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.StorageUnits.Add(occupiedUnit);
        await db.SaveChangesAsync();

        // Act & Assert - Attempting to change physical status of occupied unit to available
        var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.UpdateUnitAsync(5, new ManagerUpdateStorageUnitRequest
            {
                UnitCode = "U-500",
                UnitTypeId = 1,
                PhysicalStatus = StorageUnitStatusConstants.Available
            }, 10, false));

        var hasError = Assert.IsAssignableFrom<IHasAppError>(ex);
        Assert.Equal(ManagerErrors.UnitOccupiedCannotModify.Code, hasError.Error.Code);
    }

    [Fact]
    public async Task MapLayout_GetAndUpdate_SavesPositions()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var area = new FacilityArea
        {
            Id = 1,
            FacilityId = 1,
            Code = "A1",
            Name = "Zone A",
            AreaType = "zone",
            DisplayOrder = 1,
            MapMetadata = "{}"
        };
        db.FacilityAreas.Add(area);

        var unitType = new UnitType
        {
            Id = 1,
            Code = "U-T",
            Name = "Type 1",
            WidthM = 2,
            LengthM = 2,
            HeightM = 2,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.UnitTypes.Add(unitType);

        var unit = new StorageUnit
        {
            Id = 10,
            FacilityId = 1,
            UnitTypeId = 1,
            UnitCode = "U-10",
            PhysicalStatus = StorageUnitStatusConstants.Available,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.StorageUnits.Add(unit);
        await db.SaveChangesAsync();

        // Act - Update layout
        var count = await service.UpdateMapLayoutAsync(1, new ManagerUpdateMapLayoutRequest
        {
            Positions = new List<ManagerUnitMapPositionDto>
            {
                new ManagerUnitMapPositionDto
                {
                    UnitId = 10,
                    AreaId = 1,
                    X = 15.5m,
                    Y = 20.0m,
                    Width = 50.0m,
                    Height = 60.0m,
                    RotationDegrees = 90
                }
            }
        }, 10, false);

        // Assert
        Assert.Equal(1, count);
        var layout = await service.GetMapLayoutAsync(1, 10, false);
        Assert.NotNull(layout);
        Assert.Single(layout.UnitPositions);
        Assert.Equal(15.5m, layout.UnitPositions[0].X);
        Assert.Equal(90m, layout.UnitPositions[0].RotationDegrees);
    }

    [Fact]
    public async Task GetTransferRequests_SourceOrDestination_ReturnsTransferRequests()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var unitType = new UnitType
        {
            Id = 1,
            Code = "STD",
            Name = "Standard",
            WidthM = 2,
            LengthM = 2,
            HeightM = 2,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.UnitTypes.Add(unitType);

        var oldUnit = new StorageUnit
        {
            Id = 100,
            FacilityId = 1,
            UnitTypeId = 1,
            UnitCode = "U-OLD",
            PhysicalStatus = StorageUnitStatusConstants.Occupied,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var targetUnit = new StorageUnit
        {
            Id = 101,
            FacilityId = 1,
            UnitTypeId = 1,
            UnitCode = "U-NEW",
            PhysicalStatus = StorageUnitStatusConstants.Available,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.StorageUnits.AddRange(oldUnit, targetUnit);

        var customer = new User
        {
            Id = 20,
            Email = "cust@storage.local",
            Status = UserStatusConstants.Active,
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UtcNow,
            CustomerProfile = new CustomerProfile { UserId = 20, FullName = "Customer Test" }
        };
        db.Users.Add(customer);

        var agreement = new RentalAgreement
        {
            Id = 50,
            FacilityId = 1,
            CustomerId = 20,
            AgreementNo = "AGR-050",
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10)),
            EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(2)),
            MonthlyRateSnapshot = 500000,
            DepositSnapshot = 1000000,
            DepositBalance = 1000000,
            Status = RentalAgreementStatusConstants.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.RentalAgreements.Add(agreement);

        var transferRequest = new UnitTransferRequest
        {
            Id = 1,
            AgreementId = 50,
            FromUnitId = 100,
            RequestedUnitTypeId = 1,
            RequestedFacilityId = 1,
            RequestedEffectiveDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)),
            Reason = "Want cleaner corner",
            Status = TransferRequestStatusConstants.Paid,
            RequestedBy = 20,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.UnitTransferRequests.Add(transferRequest);
        await db.SaveChangesAsync();

        // Act
        var result = await service.GetTransferRequestsAsync(1, 10, false);

        // Assert
        Assert.NotEmpty(result);
        Assert.Equal(1, result[0].Id);
    }

    [Fact]
    public async Task CreateStaffTask_SyncsSupportTicketAndAssignsStaff()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var staffUser = new User
        {
            Id = 30,
            Email = "staff30@storage.local",
            Status = UserStatusConstants.Active,
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UtcNow,
            EmployeeProfile = new EmployeeProfile
            {
                UserId = 30,
                EmployeeCode = "EMP-030",
                FullName = "Staff Member",
                HireDate = new DateOnly(2025, 1, 1),
                EmploymentStatus = "active"
            }
        };
        db.Users.Add(staffUser);

        var staffAssignment = new StaffFacilityAssignment
        {
            Id = 30,
            FacilityId = 1,
            EmployeeId = 30,
            AssignmentRole = RoleConstants.FacilityStaff,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-10)
        };
        db.StaffFacilityAssignments.Add(staffAssignment);
        await db.SaveChangesAsync();

        // Act: Create staff task
        var task = await service.CreateStaffTaskAsync(1, new ManagerCreateStaffTaskRequest
        {
            TaskType = "inspection",
            Title = "Kiểm tra ô kho dãy A",
            AssignedEmployeeId = 30
        }, 10, false);

        // Assert
        Assert.NotNull(task);
        Assert.Equal("Kiểm tra ô kho dãy A", task.Title);
        Assert.NotNull(task.TicketId);

        // SupportTicket synced
        var ticket = await db.SupportTickets.Include(t => t.TicketAssignment).FirstOrDefaultAsync(t => t.Id == task.TicketId);
        Assert.NotNull(ticket);
        Assert.Equal("inspection", ticket.Category);
        Assert.NotNull(ticket.TicketAssignment);
        Assert.Equal(30, ticket.TicketAssignment.EmployeeId);
    }

    [Fact]
    public async Task ShiftScheduling_PastDate_WithoutAllowPast_ThrowsError_WithAllowPast_Succeeds()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var staffUser = new User
        {
            Id = 30,
            Email = "staff30@storage.local",
            Status = UserStatusConstants.Active,
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UtcNow,
            EmployeeProfile = new EmployeeProfile
            {
                UserId = 30,
                EmployeeCode = "EMP-030",
                FullName = "Staff Member",
                HireDate = new DateOnly(2025, 1, 1),
                EmploymentStatus = "active"
            }
        };
        db.Users.Add(staffUser);
        db.StaffFacilityAssignments.Add(new StaffFacilityAssignment
        {
            Id = 30,
            FacilityId = 1,
            EmployeeId = 30,
            AssignmentRole = RoleConstants.FacilityStaff,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-10)
        });
        await db.SaveChangesAsync();

        var pastStart = DateTimeOffset.UtcNow.AddHours(-5);
        var pastEnd = DateTimeOffset.UtcNow.AddHours(-1);

        // 1. CreateShift without AllowPast -> throws
        var exCreate = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.CreateShiftAsync(1, new ManagerCreateShiftRequest
            {
                ShiftName = "Past Shift",
                StartsAt = pastStart,
                EndsAt = pastEnd,
                AllowPast = false
            }, 10, false));
        var errorCreate = Assert.IsAssignableFrom<IHasAppError>(exCreate);
        Assert.Equal(ManagerErrors.PastShiftCreationNotAllowed.Code, errorCreate.Error.Code);

        // 2. CreateShift with AllowPast = true -> succeeds
        var pastShift = await service.CreateShiftAsync(1, new ManagerCreateShiftRequest
        {
            ShiftName = "Past Shift Allowed",
            StartsAt = pastStart,
            EndsAt = pastEnd,
            AllowPast = true
        }, 10, false);
        Assert.NotNull(pastShift);

        // 3. AssignShift without AllowPast to past shift -> throws
        var exAssign = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.AssignShiftAsync(1, new ManagerCreateShiftAssignmentRequest
            {
                ShiftId = pastShift.Id,
                EmployeeId = 30,
                DutyRole = DutyRoleConstants.Staff,
                AllowPast = false
            }, 10, false));
        var errorAssign = Assert.IsAssignableFrom<IHasAppError>(exAssign);
        Assert.Equal(ManagerErrors.PastShiftAssignmentNotAllowed.Code, errorAssign.Error.Code);

        // 4. AssignShift with AllowPast = true -> succeeds
        var assignment = await service.AssignShiftAsync(1, new ManagerCreateShiftAssignmentRequest
        {
            ShiftId = pastShift.Id,
            EmployeeId = 30,
            DutyRole = DutyRoleConstants.Staff,
            AllowPast = true
        }, 10, false);
        Assert.NotNull(assignment);
        Assert.Equal(30, assignment.EmployeeId);
    }

    [Fact]
    public async Task ShiftAssignment_OverlappingShiftInSameTimeSlot_ThrowsConflict()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var staffUser = new User
        {
            Id = 30,
            Email = "staff30@storage.local",
            Status = UserStatusConstants.Active,
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UtcNow,
            EmployeeProfile = new EmployeeProfile
            {
                UserId = 30,
                EmployeeCode = "EMP-030",
                FullName = "Staff Member",
                HireDate = new DateOnly(2025, 1, 1),
                EmploymentStatus = "active"
            }
        };
        db.Users.Add(staffUser);
        db.StaffFacilityAssignments.Add(new StaffFacilityAssignment
        {
            Id = 30,
            FacilityId = 1,
            EmployeeId = 30,
            AssignmentRole = RoleConstants.FacilityStaff,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-10)
        });
        await db.SaveChangesAsync();

        var baseTime = DateTimeOffset.UtcNow.AddDays(2);
        // Shift 1: 10:00 - 14:00
        var shift1 = await service.CreateShiftAsync(1, new ManagerCreateShiftRequest
        {
            ShiftName = "Shift 10-14",
            StartsAt = baseTime.AddHours(10),
            EndsAt = baseTime.AddHours(14)
        }, 10, false);

        // Shift 2: 12:00 - 16:00 (overlaps with Shift 1 between 12:00 and 14:00)
        var shift2 = await service.CreateShiftAsync(1, new ManagerCreateShiftRequest
        {
            ShiftName = "Shift 12-16",
            StartsAt = baseTime.AddHours(12),
            EndsAt = baseTime.AddHours(16)
        }, 10, false);

        // Act 1: Assign to Shift 1 -> succeeds
        var assign1 = await service.AssignShiftAsync(1, new ManagerCreateShiftAssignmentRequest
        {
            ShiftId = shift1.Id,
            EmployeeId = 30,
            DutyRole = DutyRoleConstants.Staff
        }, 10, false);
        Assert.NotNull(assign1);

        // Act 2: Assign to Shift 2 -> overlapping conflict error
        var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.AssignShiftAsync(1, new ManagerCreateShiftAssignmentRequest
            {
                ShiftId = shift2.Id,
                EmployeeId = 30,
                DutyRole = DutyRoleConstants.Staff
            }, 10, false));

        var error = Assert.IsAssignableFrom<IHasAppError>(ex);
        Assert.Equal(ManagerErrors.OverlappingShiftAssignment.Code, error.Error.Code);
    }

    [Fact]
    public async Task BatchSaveShiftAssignments_ValidAddAndDelete_ExecutesSuccessfully()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var staffUser = new User
        {
            Id = 30,
            Email = "staff30@storage.local",
            Status = UserStatusConstants.Active,
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UtcNow,
            EmployeeProfile = new EmployeeProfile
            {
                UserId = 30,
                EmployeeCode = "EMP-030",
                FullName = "Staff Member",
                HireDate = new DateOnly(2025, 1, 1),
                EmploymentStatus = "active"
            }
        };
        db.Users.Add(staffUser);
        db.StaffFacilityAssignments.Add(new StaffFacilityAssignment
        {
            Id = 30,
            FacilityId = 1,
            EmployeeId = 30,
            AssignmentRole = RoleConstants.FacilityStaff,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-10)
        });
        await db.SaveChangesAsync();

        var tomorrow = DateTimeOffset.UtcNow.AddDays(1);
        var shiftMorning = await service.CreateShiftAsync(1, new ManagerCreateShiftRequest
        {
            ShiftName = "Morning",
            StartsAt = tomorrow.AddHours(8),
            EndsAt = tomorrow.AddHours(12)
        }, 10, false);

        var shiftAfternoon = await service.CreateShiftAsync(1, new ManagerCreateShiftRequest
        {
            ShiftName = "Afternoon",
            StartsAt = tomorrow.AddHours(13),
            EndsAt = tomorrow.AddHours(17)
        }, 10, false);

        // Pre-assign morning shift
        await service.AssignShiftAsync(1, new ManagerCreateShiftAssignmentRequest
        {
            ShiftId = shiftMorning.Id,
            EmployeeId = 30,
            DutyRole = DutyRoleConstants.Staff
        }, 10, false);

        // Act: Batch Save (Remove morning, add afternoon)
        var batchRequest = new ManagerBatchSaveShiftAssignmentsRequest
        {
            AssignmentsToDelete = new List<ManagerBatchDeleteShiftAssignmentItem>
            {
                new() { ShiftId = shiftMorning.Id, EmployeeId = 30 }
            },
            AssignmentsToAdd = new List<ManagerBatchShiftAssignmentItem>
            {
                new() { ShiftId = shiftAfternoon.Id, EmployeeId = 30, DutyRole = DutyRoleConstants.ShiftLead }
            }
        };

        var batchResult = await service.BatchSaveShiftAssignmentsAsync(1, batchRequest, 10, false);

        // Assert
        Assert.Equal(1, batchResult.DeletedCount);
        Assert.Equal(1, batchResult.AddedCount);
        Assert.Single(batchResult.Assignments);
        Assert.Equal(shiftAfternoon.Id, batchResult.Assignments[0].ShiftId);

        var roster = await service.GetShiftRosterAsync(1, null, null, null, 10, false);
        Assert.Single(roster);
        Assert.Equal("Afternoon", roster[0].ShiftName);
        Assert.Equal(DutyRoleConstants.ShiftLead, roster[0].DutyRole);
    }

    [Fact]
    public async Task BatchSaveShiftAssignments_OverlappingInBatch_ThrowsConflict()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var staffUser = new User
        {
            Id = 30,
            Email = "staff30@storage.local",
            Status = UserStatusConstants.Active,
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UtcNow,
            EmployeeProfile = new EmployeeProfile
            {
                UserId = 30,
                EmployeeCode = "EMP-030",
                FullName = "Staff Member",
                HireDate = new DateOnly(2025, 1, 1),
                EmploymentStatus = "active"
            }
        };
        db.Users.Add(staffUser);
        db.StaffFacilityAssignments.Add(new StaffFacilityAssignment
        {
            Id = 30,
            FacilityId = 1,
            EmployeeId = 30,
            AssignmentRole = RoleConstants.FacilityStaff,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-10)
        });
        await db.SaveChangesAsync();

        var tomorrow = DateTimeOffset.UtcNow.AddDays(1);
        var shift1 = await service.CreateShiftAsync(1, new ManagerCreateShiftRequest
        {
            ShiftName = "Shift 08-12",
            StartsAt = tomorrow.AddHours(8),
            EndsAt = tomorrow.AddHours(12)
        }, 10, false);

        var shift2 = await service.CreateShiftAsync(1, new ManagerCreateShiftRequest
        {
            ShiftName = "Shift 10-14",
            StartsAt = tomorrow.AddHours(10),
            EndsAt = tomorrow.AddHours(14)
        }, 10, false);

        // Act: Batch Save tries to assign employee 30 to both overlapping shifts
        var batchRequest = new ManagerBatchSaveShiftAssignmentsRequest
        {
            AssignmentsToAdd = new List<ManagerBatchShiftAssignmentItem>
            {
                new() { ShiftId = shift1.Id, EmployeeId = 30, DutyRole = DutyRoleConstants.Staff },
                new() { ShiftId = shift2.Id, EmployeeId = 30, DutyRole = DutyRoleConstants.Staff }
            }
        };

        var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.BatchSaveShiftAssignmentsAsync(1, batchRequest, 10, false));

        var error = Assert.IsAssignableFrom<IHasAppError>(ex);
        Assert.Equal(ManagerErrors.OverlappingShiftAssignment.Code, error.Error.Code);
    }

    [Fact]
    public async Task DecideChargeProposal_Approved_GeneratesInvoiceAndApprovesProposal()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var customer = new User
        {
            Id = 50,
            Email = "customer50@storage.local",
            Status = UserStatusConstants.Active,
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UtcNow,
            CustomerProfile = new CustomerProfile { UserId = 50, FullName = "Customer Damage" }
        };
        db.Users.Add(customer);

        var staff = new User
        {
            Id = 60,
            Email = "staff60@storage.local",
            Status = UserStatusConstants.Active,
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UtcNow,
            EmployeeProfile = new EmployeeProfile { UserId = 60, EmployeeCode = "EMP-060", FullName = "Staff Reporter", HireDate = new DateOnly(2025, 1, 1), EmploymentStatus = "active" }
        };
        db.Users.Add(staff);

        var ticket = new SupportTicket
        {
            Id = 70,
            FacilityId = 1,
            CustomerId = 50,
            TicketNo = "TCK-70",
            Subject = "Broken latch",
            Description = "Door latch broken by user",
            Category = "damage",
            Priority = "medium",
            Status = TicketStatusConstants.InProgress,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.SupportTickets.Add(ticket);

        var proposal = new TicketChargeProposal
        {
            Id = 1,
            TicketId = 70,
            ProposedBy = 60,
            Description = "Door handle replacement fee",
            Amount = 350000,
            Status = ProposalStatusConstants.Pending,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.TicketChargeProposals.Add(proposal);
        await db.SaveChangesAsync();

        // Act - Approve charge proposal
        var decision = await service.DecideChargeProposalAsync(1, new ManagerDecideChargeProposalRequest
        {
            Decision = ApprovalDecisionConstants.Approved,
            Reason = "Damage verified"
        }, 10, false);

        // Assert
        Assert.NotNull(decision);
        Assert.Equal(ApprovalDecisionConstants.Approved, decision.Decision);
        Assert.NotNull(decision.GeneratedInvoiceNo);
        Assert.NotNull(decision.GeneratedInvoiceId);
        Assert.Equal(350000, decision.Amount);

        // Verify generated invoice in database
        var invoice = await db.Invoices.Include(i => i.InvoiceLines).FirstOrDefaultAsync(i => i.Id == decision.GeneratedInvoiceId);
        Assert.NotNull(invoice);
        Assert.Equal(350000, invoice.TotalAmount);
        Assert.Single(invoice.InvoiceLines);
        Assert.Equal(InvoiceLineTypeConstants.Damage, invoice.InvoiceLines.First().LineType);
    }

    [Fact]
    public async Task RefundApprovals_CalculationFormula_AndDecisionWorkflow()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var customer = new User
        {
            Id = 75,
            Email = "customer75@storage.local",
            Status = UserStatusConstants.Active,
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UtcNow,
            CustomerProfile = new CustomerProfile { UserId = 75, FullName = "Customer Refund" }
        };
        db.Users.Add(customer);

        var unitType = new UnitType { Id = 1, Code = "U1", Name = "U1", WidthM = 2, LengthM = 2, HeightM = 2, IsActive = true, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        db.UnitTypes.Add(unitType);

        var unit = new StorageUnit { Id = 10, FacilityId = 1, UnitTypeId = 1, UnitCode = "U-10", PhysicalStatus = StorageUnitStatusConstants.Available, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        db.StorageUnits.Add(unit);

        var agreement = new RentalAgreement
        {
            Id = 88,
            FacilityId = 1,
            CustomerId = 75,
            AgreementNo = "AGR-088",
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(-2)),
            EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),
            MonthlyRateSnapshot = 500000,
            DepositSnapshot = 1000000, // Cọc: 1,000,000
            DepositBalance = 1000000,
            Status = RentalAgreementStatusConstants.Terminated,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.RentalAgreements.Add(agreement);

        var allocation = new UnitAllocation
        {
            Id = 1,
            AgreementId = 88,
            StorageUnitId = 10,
            AllocationKind = "primary",
            AllocationStartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(-2)),
            AllocationEndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),
            Status = AllocationStatusConstants.Active,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.UnitAllocations.Add(allocation);

        // Hóa đơn quá hạn chưa thanh toán (Phạt/nợ: 200,000)
        var unpaidInvoice = new Invoice
        {
            Id = 99,
            AgreementId = 88,
            CustomerId = 75,
            InvoiceNo = "INV-OVERDUE",
            IssueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10)),
            DueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)),
            TotalAmount = 200000,
            PaidAmount = 0,
            Status = InvoiceStatusConstants.Overdue,
            Currency = "VND",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Invoices.Add(unpaidInvoice);

        var ticket = new SupportTicket
        {
            Id = 1,
            FacilityId = 1,
            CustomerId = 75,
            TicketNo = "TCK-1",
            Subject = "Scratch",
            Description = "Wall scratch",
            Category = "damage",
            Priority = "low",
            Status = TicketStatusConstants.InProgress,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.SupportTickets.Add(ticket);

        // Phụ phí hư hại đã duyệt (150,000)
        var damageProposal = new TicketChargeProposal
        {
            Id = 2,
            TicketId = 1,
            ProposedBy = 10,
            Description = "Wall scratch",
            Amount = 150000,
            Status = ProposalStatusConstants.Approved,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.TicketChargeProposals.Add(damageProposal);

        var payment = new Payment
        {
            Id = 200,
            CustomerId = 75,
            TargetInvoiceId = 99,
            Method = "vnpay",
            Provider = "vnpay",
            Currency = "VND",
            IdempotencyKey = "key-200",
            Metadata = "{}",
            Amount = 1000000,
            Status = PaymentConstants.StatusSucceeded,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Payments.Add(payment);

        var refund = new Refund
        {
            Id = 1,
            PaymentId = 200,
            AgreementId = 88,
            Amount = 1000000,
            Reason = "Deposit return on check-out",
            Status = RefundStatusConstants.Pending,
            Currency = "VND",
            Provider = "vnpay",
            IdempotencyKey = "ref-1",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Refunds.Add(refund);
        await db.SaveChangesAsync();

        // Act 1: Get list and check recommended refund calculation
        // Cọc: 1,000,000 - Hư hại (0 vì proposal chưa có invoice liên kết) - Phạt quá hạn (200,000) = 800,000
        var refundApprovals = await service.GetRefundApprovalsAsync(1, 10, false);
        Assert.Single(refundApprovals);
        Assert.Equal(1000000m, refundApprovals[0].OriginalDeposit);
        Assert.Equal(200000m, refundApprovals[0].EstimatedDeductions);
        Assert.Equal(800000m, refundApprovals[0].RecommendedRefundAmount);

        // Act 2: Decide refund approval with recommended amount
        var decision = await service.DecideRefundApprovalAsync(1, new ManagerDecideRefundApprovalRequest
        {
            Decision = ApprovalDecisionConstants.Approved,
            OverrideAmount = 800000m,
            Reason = "Deducted damages and overdue rent"
        }, 10, false);

        // Assert
        Assert.NotNull(decision);
        Assert.Equal(ApprovalDecisionConstants.Approved, decision.Decision);
        Assert.Equal(800000m, decision.ApprovedAmount);

        var updatedRefund = await db.Refunds.FindAsync(1L);
        Assert.Equal(RefundStatusConstants.Approved, updatedRefund!.Status);
        Assert.Equal(800000m, updatedRefund.Amount);
    }

    [Fact]
    public async Task Delinquency_Actions_BR_REN_04_Compliance()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var unitType = new UnitType { Id = 1, Code = "U1", Name = "U1", WidthM = 2, LengthM = 2, HeightM = 2, IsActive = true, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        db.UnitTypes.Add(unitType);

        var unit = new StorageUnit { Id = 10, FacilityId = 1, UnitTypeId = 1, UnitCode = "U-OVERDUE", PhysicalStatus = StorageUnitStatusConstants.Occupied, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        db.StorageUnits.Add(unit);

        var customer = new User
        {
            Id = 80,
            Email = "delinquent@storage.local",
            Status = UserStatusConstants.Active,
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UtcNow,
            CustomerProfile = new CustomerProfile { UserId = 80, FullName = "Delinquent User", User = new User { Id = 80, Email = "delinquent@storage.local", Status = "active", PasswordHash = "h" } }
        };
        db.Users.Add(customer);

        var agreement = new RentalAgreement
        {
            Id = 90,
            FacilityId = 1,
            CustomerId = 80,
            AgreementNo = "AGR-090",
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(-3)),
            EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(1)),
            MonthlyRateSnapshot = 500000,
            DepositSnapshot = 1000000,
            DepositBalance = 1000000,
            Status = RentalAgreementStatusConstants.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.RentalAgreements.Add(agreement);

        var allocation = new UnitAllocation
        {
            Id = 1,
            AgreementId = 90,
            StorageUnitId = 10,
            AllocationKind = "primary",
            AllocationStartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(-3)),
            AllocationEndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(1)),
            Status = AllocationStatusConstants.Active,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.UnitAllocations.Add(allocation);

        var delinqCase = new DelinquencyCase
        {
            Id = 1,
            AgreementId = 90,
            InvoiceId = 1,
            OutstandingSnapshot = 1500000,
            OpenedAt = DateTimeOffset.UtcNow.AddDays(-35),
            GraceEndsAt = DateTimeOffset.UtcNow.AddDays(-5),
            Status = DelinquencyCaseStatusConstants.Delinquent
        };
        db.DelinquencyCases.Add(delinqCase);
        await db.SaveChangesAsync();

        // Act 1: Get delinquent cases
        var cases = await service.GetDelinquentCasesAsync(1, 10, false);
        Assert.Single(cases);
        Assert.Equal("U-OVERDUE", cases[0].UnitCode);

        // Act 2: Record lock access / seal action (BR-REN-04)
        var actionResult = await service.AddDelinquencyActionAsync(1, new ManagerAddDelinquencyActionRequest
        {
            ActionType = DelinquencyActionTypeConstants.CredentialSuspended,
            Note = "Door access suspended due to 35-day delinquency",
            UpdateCaseStatus = DelinquencyCaseStatusConstants.TerminationStarted
        }, 10, false);

        // Assert
        Assert.NotNull(actionResult);
        Assert.Equal(DelinquencyActionTypeConstants.CredentialSuspended, actionResult.ActionType);
        Assert.Equal(10, actionResult.PerformedBy);

        var updatedCase = await db.DelinquencyCases.Include(c => c.DelinquencyActions).FirstOrDefaultAsync(c => c.Id == 1);
        Assert.NotNull(updatedCase);
        Assert.Equal(DelinquencyCaseStatusConstants.TerminationStarted, updatedCase.Status);
        Assert.Single(updatedCase.DelinquencyActions);
    }

    [Fact]
    public async Task Dashboard_CalculatesOccupancy_AndFinancialsAccurately()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var unitType = new UnitType { Id = 1, Code = "U1", Name = "U1", WidthM = 2, LengthM = 2, HeightM = 2, IsActive = true, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        db.UnitTypes.Add(unitType);

        // 4 units: 2 occupied, 1 reserved, 1 available -> Total 4, Occupied 2, Reserved 1 -> Occupancy rate = (2+1)/4 * 100 = 75%
        db.StorageUnits.AddRange(
            new StorageUnit { Id = 1, FacilityId = 1, UnitTypeId = 1, UnitCode = "U1", PhysicalStatus = StorageUnitStatusConstants.Occupied, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow },
            new StorageUnit { Id = 2, FacilityId = 1, UnitTypeId = 1, UnitCode = "U2", PhysicalStatus = StorageUnitStatusConstants.Occupied, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow },
            new StorageUnit { Id = 3, FacilityId = 1, UnitTypeId = 1, UnitCode = "U3", PhysicalStatus = StorageUnitStatusConstants.Reserved, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow },
            new StorageUnit { Id = 4, FacilityId = 1, UnitTypeId = 1, UnitCode = "U4", PhysicalStatus = StorageUnitStatusConstants.Available, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow }
        );

        var customer = new User { Id = 100, Email = "c100@storage.local", Status = UserStatusConstants.Active, PasswordHash = "hash", CreatedAt = DateTimeOffset.UtcNow };
        db.Users.Add(customer);

        var agreement = new RentalAgreement
        {
            Id = 1,
            FacilityId = 1,
            CustomerId = 100,
            AgreementNo = "AGR-100",
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(-1)),
            EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(1)),
            MonthlyRateSnapshot = 500000,
            DepositSnapshot = 1000000,
            DepositBalance = 1000000,
            Status = RentalAgreementStatusConstants.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.RentalAgreements.Add(agreement);

        // Invoice: Total 1,000,000, Paid 400,000 => Outstanding 600,000
        var invoice = new Invoice
        {
            Id = 1,
            AgreementId = 1,
            CustomerId = 100,
            InvoiceNo = "INV-100",
            IssueDate = DateOnly.FromDateTime(DateTime.UtcNow),
            DueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)),
            TotalAmount = 1000000,
            PaidAmount = 400000,
            Status = InvoiceStatusConstants.Open,
            Currency = "VND",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Invoices.Add(invoice);

        // Completed Payment this month: 400,000
        var payment = new Payment
        {
            Id = 1,
            CustomerId = 100,
            TargetInvoiceId = 1,
            Method = "vnpay",
            Provider = "vnpay",
            Currency = "VND",
            IdempotencyKey = "key-1",
            Metadata = "{}",
            Amount = 400000,
            Status = PaymentConstants.StatusSucceeded,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Payments.Add(payment);

        var ticket = new SupportTicket
        {
            Id = 1,
            FacilityId = 1,
            CustomerId = 100,
            TicketNo = "TCK-1",
            Subject = "Help",
            Description = "Urgent help needed",
            Priority = TicketPriorityConstants.Urgent,
            Category = "support",
            Status = TicketStatusConstants.Open,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.SupportTickets.Add(ticket);
        await db.SaveChangesAsync();

        // Act
        var dashboard = await service.GetFacilityDashboardAsync(1, 10, false);

        // Assert
        Assert.NotNull(dashboard);
        Assert.Equal(4, dashboard.TotalUnits);
        Assert.Equal(2, dashboard.OccupiedUnits);
        Assert.Equal(1, dashboard.ReservedUnits);
        Assert.Equal(1, dashboard.AvailableUnits);
        Assert.Equal(75.0, dashboard.OccupancyRate);
        Assert.Equal(400000m, dashboard.ThisMonthRevenue);
        Assert.Equal(600000m, dashboard.TotalOutstandingDebt);
        Assert.Equal(1, dashboard.OpenTicketsCount);
        Assert.Equal(1, dashboard.UrgentTicketsCount);
    }

    [Fact]
    public async Task GetMyFacilities_AsAdmin_ReturnsAllFacilities()
    {
        await using var db = CreateInMemoryDbContext();
        await SeedFacilityAndManagerAsync(db, 1, 10);
        db.Facilities.Add(new Facility { Id = 2, Code = "FAC-02", Name = "Branch 2", AddressLine = "Address 2", City = "HCM", Timezone = "Asia/Ho_Chi_Minh", Status = FacilityStatusConstants.Active });
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        var facilities = await service.GetMyFacilitiesAsync(currentUserId: 10, isSystemAdmin: true);

        Assert.Equal(2, facilities.Count);
    }

    [Fact]
    public async Task GetMyFacilities_AsManager_ReturnsOnlyAssignedFacilities()
    {
        await using var db = CreateInMemoryDbContext();
        await SeedFacilityAndManagerAsync(db, 1, 10);
        db.Facilities.Add(new Facility { Id = 2, Code = "FAC-02", Name = "Branch 2", AddressLine = "Address 2", City = "HCM", Timezone = "Asia/Ho_Chi_Minh", Status = FacilityStatusConstants.Active });
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        var facilities = await service.GetMyFacilitiesAsync(currentUserId: 10, isSystemAdmin: false);

        Assert.Single(facilities);
        Assert.Equal(1, facilities[0].Id);
        Assert.Equal(StaffAssignmentRoles.FacilityManager, facilities[0].AssignmentRole);
    }

    [Fact]
    public async Task EmergencyCancelAndRefundAgreement_CancelsAgreement_SetsUnitMaintenance_AndApprovesFullRefund()
    {
        await using var db = CreateInMemoryDbContext();
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var unit = new StorageUnit
        {
            Id = 55,
            FacilityId = 1,
            UnitTypeId = 1,
            UnitCode = "U-55",
            FloorLabel = "1",
            ZoneLabel = "A",
            PhysicalStatus = StorageUnitStatusConstants.Occupied,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.StorageUnits.Add(unit);

        var customer = new User
        {
            Id = 100,
            Email = "customer100@storage.local",
            Status = UserStatusConstants.Active,
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UtcNow,
            CustomerProfile = new CustomerProfile { UserId = 100, FullName = "Customer 100" }
        };
        db.Users.Add(customer);

        var agreement = new RentalAgreement
        {
            Id = 999,
            AgreementNo = "AGR-999",
            FacilityId = 1,
            CustomerId = 100,
            Status = RentalAgreementStatusConstants.Active,
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10)),
            EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(20)),
            MonthlyRateSnapshot = 1500000m,
            DepositSnapshot = 1500000m,
            DepositBalance = 1500000m,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.RentalAgreements.Add(agreement);

        var alloc = new UnitAllocation
        {
            Id = 888,
            AgreementId = 999,
            StorageUnitId = 55,
            AllocationKind = AllocationKindConstants.Rental,
            AllocationStartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10)),
            AllocationEndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(20)),
            Status = AllocationStatusConstants.Active,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.UnitAllocations.Add(alloc);

        var cred = new AccessCredential
        {
            Id = 777,
            AgreementId = 999,
            CredentialType = CredentialTypeConstants.Pin,
            Status = CredentialStatusConstants.Active,
            IssuedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.AccessCredentials.Add(cred);
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);

        var req = new ManagerEmergencyCancelRefundRequest
        {
            Reason = "No replacement unit available",
            Notes = "Full refund approved"
        };

        // Act
        var result = await service.EmergencyCancelAndRefundAgreementAsync(999, req, currentUserId: 10, isSystemAdmin: false);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(RentalAgreementStatusConstants.Cancelled, result.AgreementStatus);
        Assert.Equal(StorageUnitStatusConstants.Maintenance, result.UnitStatus);
        Assert.Equal(3000000m, result.TotalRefundAmount);

        var updatedAgreement = await db.RentalAgreements.FindAsync(999L);
        Assert.NotNull(updatedAgreement);
        Assert.Equal(RentalAgreementStatusConstants.Cancelled, updatedAgreement.Status);

        var updatedUnit = await db.StorageUnits.FindAsync(55L);
        Assert.NotNull(updatedUnit);
        Assert.Equal(StorageUnitStatusConstants.Maintenance, updatedUnit.PhysicalStatus);
        Assert.Contains("Sự cố Check-in - Hết kho thay thế", updatedUnit.Notes);

        var updatedAlloc = await db.UnitAllocations.FindAsync(888L);
        Assert.NotNull(updatedAlloc);
        Assert.Equal(AllocationStatusConstants.Released, updatedAlloc.Status);
        Assert.NotNull(updatedAlloc.EndedAt);

        var updatedCred = await db.AccessCredentials.FindAsync(777L);
        Assert.NotNull(updatedCred);
        Assert.Equal(CredentialStatusConstants.Revoked, updatedCred.Status);
        Assert.NotNull(updatedCred.RevokedAt);

        var refund = await db.Refunds.FindAsync(result.RefundId);
        Assert.NotNull(refund);
        Assert.Equal(RefundStatusConstants.Approved, refund.Status);
        Assert.Equal(3000000m, refund.Amount);
    }

[Fact]
    public async Task CreateFacilityStaffAsync_AssignsFacilityStaffUserRole_AndSucceeds()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var staffRole = new Role
        {
            Id = 2,
            Code = RoleConstants.FacilityStaff,
            DisplayName = "Facility Staff",
            Description = "Staff"
        };
        db.Roles.Add(staffRole);
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        var req = new ManagerCreateStaffRequest
        {
            FacilityId = 1,
            Email = "newstaff@test.com",
            Password = "Password123!",
            FullName = "New Staff Member",
            PhoneNumber = "0987654321"
        };

        // Act
        var result = await service.CreateFacilityStaffAsync(req, currentUserId: 10, isSystemAdmin: false);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("newstaff@test.com", result.Email);

        var userRole = await db.UserRoles.FirstOrDefaultAsync(ur => ur.UserId == result.UserId);
        Assert.NotNull(userRole);
        Assert.Equal(staffRole.Id, userRole.RoleId);
        Assert.Equal(10, userRole.GrantedBy);
    }

    [Fact]
    public async Task DeleteUnitAsync_WithHistoricalSupportTickets_ThrowsUnitCannotDeleteHasHistory()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var unit = new StorageUnit
        {
            Id = 201,
            FacilityId = 1,
            UnitTypeId = 1,
            UnitCode = "TEST-DEL-01",
            PhysicalStatus = StorageUnitStatusConstants.Available,
            IsListed = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.StorageUnits.Add(unit);

        var ticket = new SupportTicket
        {
            Id = 501,
            TicketNo = "TCK-DEL-01",
            FacilityId = 1,
            CustomerId = 1,
            StorageUnitId = 201,
            Category = "unit",
            Priority = "normal",
            Subject = "Test Subject",
            Description = "Test Desc",
            Status = "closed",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.SupportTickets.Add(ticket);
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);

        // Act & Assert
        var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.DeleteUnitAsync(201, currentUserId: 10, isSystemAdmin: false));
        var hasError = Assert.IsAssignableFrom<IHasAppError>(ex);
        Assert.Equal(ManagerErrors.UnitCannotDeleteHasHistory.Code, hasError.Error.Code);
    }

    [Fact]
    public async Task DeleteUnitAsync_CleanUnit_DeletesSuccessfully()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var unit = new StorageUnit
        {
            Id = 202,
            FacilityId = 1,
            UnitTypeId = 1,
            UnitCode = "TEST-DEL-CLEAN",
            PhysicalStatus = StorageUnitStatusConstants.Available,
            IsListed = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.StorageUnits.Add(unit);

        var mapPos = new UnitMapPosition
        {
            UnitId = 202,
            AreaId = 1,
            X = 10,
            Y = 20,
            Width = 2,
            Height = 2.5m,
            RotationDegrees = 0,
            Metadata = "{}"
        };
        db.UnitMapPositions.Add(mapPos);
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);

        // Act
        await service.DeleteUnitAsync(202, currentUserId: 10, isSystemAdmin: false);

        // Assert
        var deletedUnit = await db.StorageUnits.FindAsync(202L);
        Assert.Null(deletedUnit);
        var deletedMap = await db.UnitMapPositions.FindAsync(202L);
        Assert.Null(deletedMap);
    }

    [Fact]
    public async Task CreateFacilityStaffAsync_NonAdminAttemptsAdminRole_PreventsRoleEscalation_AssignsFacilityStaff()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var adminRole = new Role
        {
            Id = 1,
            Code = RoleConstants.SystemAdministrator,
            DisplayName = "Admin",
            Description = "Admin"
        };
        var staffRole = new Role
        {
            Id = 2,
            Code = RoleConstants.FacilityStaff,
            DisplayName = "Facility Staff",
            Description = "Staff"
        };
        db.Roles.AddRange(adminRole, staffRole);
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        var req = new ManagerCreateStaffRequest
        {
            FacilityId = 1,
            Email = "escalation_attempt@test.com",
            Password = "Password123!",
            FullName = "Hacker Staff",
            PhoneNumber = "0987654321",
            AssignmentRole = RoleConstants.SystemAdministrator
        };

        // Act
        var result = await service.CreateFacilityStaffAsync(req, currentUserId: 10, isSystemAdmin: false);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(RoleConstants.FacilityStaff, result.AssignmentRole);

        var userRole = await db.UserRoles.FirstOrDefaultAsync(ur => ur.UserId == result.UserId);
        Assert.NotNull(userRole);
        Assert.Equal(staffRole.Id, userRole.RoleId);
        Assert.NotEqual(adminRole.Id, userRole.RoleId);
    }

    [Fact]
    public async Task UpdateFacilityStaffStatusAsync_WithIsActiveFalse_DeactivatesUserAndEndsAssignment()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var staffRole = new Role { Id = 2, Code = RoleConstants.FacilityStaff, DisplayName = "Staff", Description = "Staff" };
        db.Roles.Add(staffRole);

        var staffUser = new User
        {
            Id = 20,
            Email = "staff20@test.com",
            PasswordHash = "hash",
            Status = "active",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Users.Add(staffUser);

        var emp = new EmployeeProfile
        {
            UserId = 20,
            EmployeeCode = "EMP-001",
            FullName = "Staff Member 20",
            HireDate = new DateOnly(2025, 1, 1),
            EmploymentStatus = "active",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.EmployeeProfiles.Add(emp);

        var assignment = new StaffFacilityAssignment
        {
            Id = 100,
            EmployeeId = 20,
            FacilityId = 1,
            AssignmentRole = RoleConstants.FacilityStaff,
            StartsAt = DateTimeOffset.UtcNow,
            AssignedBy = 10,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.StaffFacilityAssignments.Add(assignment);
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);

        // Act - send IsActive = false (the DTO format sent by FE)
        var result = await service.UpdateFacilityStaffStatusAsync(
            20,
            new ManagerUpdateStaffStatusRequest { IsActive = false, Status = null },
            currentUserId: 10,
            isSystemAdmin: false);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("inactive", result.UserStatus);
        Assert.False(result.IsActive);

        var updatedUser = await db.Users.FindAsync(20L);
        Assert.NotNull(updatedUser);
        Assert.Equal("inactive", updatedUser.Status);

        var updatedEmp = await db.EmployeeProfiles.FindAsync(20L);
        Assert.NotNull(updatedEmp);
        Assert.Equal("terminated", updatedEmp.EmploymentStatus);

        var updatedAssignment = await db.StaffFacilityAssignments.FindAsync(100L);
        Assert.NotNull(updatedAssignment);
        Assert.NotNull(updatedAssignment.EndsAt);
    }


    [Fact]
    public async Task GetFacilityStaffsAsync_IncludesInactiveStaff_WithUserStatusInactive()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var staffRole = new Role { Id = 2, Code = RoleConstants.FacilityStaff, DisplayName = "Staff", Description = "Staff" };
        db.Roles.Add(staffRole);

        // Active Staff
        var activeUser = new User { Id = 31, Email = "active@test.com", PasswordHash = "hash", Status = "active", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        var activeEmp = new EmployeeProfile { UserId = 31, EmployeeCode = "EMP-031", FullName = "Active Staff", HireDate = new DateOnly(2025, 1, 1), EmploymentStatus = "active", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        var activeAssign = new StaffFacilityAssignment { Id = 101, EmployeeId = 31, FacilityId = 1, AssignmentRole = RoleConstants.FacilityStaff, StartsAt = DateTimeOffset.UtcNow, AssignedBy = 10, CreatedAt = DateTimeOffset.UtcNow };

        // Inactive Staff (EndsAt set in the past)
        var inactiveUser = new User { Id = 32, Email = "inactive@test.com", PasswordHash = "hash", Status = "inactive", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        var inactiveEmp = new EmployeeProfile { UserId = 32, EmployeeCode = "EMP-032", FullName = "Inactive Staff", HireDate = new DateOnly(2024, 1, 1), EmploymentStatus = "terminated", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        var inactiveAssign = new StaffFacilityAssignment { Id = 102, EmployeeId = 32, FacilityId = 1, AssignmentRole = RoleConstants.FacilityStaff, StartsAt = DateTimeOffset.UtcNow.AddMonths(-6), EndsAt = DateTimeOffset.UtcNow.AddDays(-1), AssignedBy = 10, CreatedAt = DateTimeOffset.UtcNow.AddMonths(-6) };

        db.Users.AddRange(activeUser, inactiveUser);
        db.EmployeeProfiles.AddRange(activeEmp, inactiveEmp);
        db.StaffFacilityAssignments.AddRange(activeAssign, inactiveAssign);
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);

        // Act
        var result = await service.GetFacilityStaffsAsync(1, search: null, pageNumber: 1, pageSize: 10, currentUserId: 10, isSystemAdmin: false);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(2, result.TotalCount); // 1 active staff + 1 inactive staff (managers and currentUserId excluded)
        Assert.Equal(2, result.Items.Count);

        var activeItem = result.Items.FirstOrDefault(i => i.UserId == 31);
        Assert.NotNull(activeItem);
        Assert.True(activeItem.IsActive);
        Assert.Equal("active", activeItem.UserStatus);

        var inactiveItem = result.Items.FirstOrDefault(i => i.UserId == 32);
        Assert.NotNull(inactiveItem);
        Assert.False(inactiveItem.IsActive);
        Assert.Equal("inactive", inactiveItem.UserStatus);
    }

    [Fact]
    public async Task UpdateFacilityStaffAsync_ForInactiveStaff_SucceedsWithout404()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        await SeedFacilityAndManagerAsync(db, 1, 10);

        var staffRole = new Role { Id = 2, Code = RoleConstants.FacilityStaff, DisplayName = "Staff", Description = "Staff" };
        db.Roles.Add(staffRole);

        var inactiveUser = new User { Id = 40, Email = "inactive40@test.com", PasswordHash = "hash", Status = "inactive", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        var inactiveEmp = new EmployeeProfile { UserId = 40, EmployeeCode = "EMP-040", FullName = "Old Inactive Staff", HireDate = new DateOnly(2024, 1, 1), EmploymentStatus = "terminated", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        var inactiveAssign = new StaffFacilityAssignment { Id = 140, EmployeeId = 40, FacilityId = 1, AssignmentRole = RoleConstants.FacilityStaff, StartsAt = DateTimeOffset.UtcNow.AddMonths(-6), EndsAt = DateTimeOffset.UtcNow.AddDays(-5), AssignedBy = 10, CreatedAt = DateTimeOffset.UtcNow.AddMonths(-6) };

        db.Users.Add(inactiveUser);
        db.EmployeeProfiles.Add(inactiveEmp);
        db.StaffFacilityAssignments.Add(inactiveAssign);
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);

        // Act - Manager updates phone and reactivates staff via UpdateFacilityStaffAsync
        var updateReq = new ManagerUpdateStaffRequest
        {
            FullName = "Reactivated Staff",
            PhoneNumber = "0911223344",
            IsActive = true,
            Position = "maintenance_staff"
        };
        var result = await service.UpdateFacilityStaffAsync(40, updateReq, currentUserId: 10, isSystemAdmin: false);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("Reactivated Staff", result.FullName);
        Assert.Equal("0911223344", result.PhoneNumber);
        Assert.Equal("maintenance_staff", result.AssignmentRole);
        Assert.Equal("active", result.UserStatus);

        var updatedAssign = await db.StaffFacilityAssignments.FindAsync(140L);
        Assert.NotNull(updatedAssign);
        Assert.Null(updatedAssign.EndsAt); // Reactivated clears EndsAt
    }


    [Fact]
    public async Task CreateStaffTask_WhenManagerIsNotCustomer_ResolvesValidCustomerId()
    {
        // Arrange
        using var db = CreateInMemoryDbContext();
        var managerUserId = 10L;
        await SeedFacilityAndManagerAsync(db, 1L, managerUserId);

        var custUser = new User { Id = 20L, Email = "cust@test.com", PasswordHash = "hash", Status = "active" };
        var custProfile = new CustomerProfile { UserId = 20L, FullName = "Existing Customer" };
        var agr = new RentalAgreement
        {
            Id = 1L,
            AgreementNo = "AGR-101",
            CustomerId = 20L,
            FacilityId = 1L,
            Status = RentalAgreementStatusConstants.Active,
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
            EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
            MonthlyRateSnapshot = 1000m,
            DepositSnapshot = 1000m
        };
        db.Users.Add(custUser);
        db.CustomerProfiles.Add(custProfile);
        db.RentalAgreements.Add(agr);
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        var req = new ManagerCreateStaffTaskRequest
        {
            TaskType = "inspection",
            Title = "Kiem tra dinh ky kho",
            AssignedEmployeeId = managerUserId
        };

        // Act
        var result = await service.CreateStaffTaskAsync(1L, req, currentUserId: managerUserId, isSystemAdmin: false);

        // Assert
        Assert.NotNull(result);
        Assert.NotNull(result.TicketId);
        var createdTicket = await db.SupportTickets.FindAsync(result.TicketId.Value);
        Assert.NotNull(createdTicket);
        Assert.Equal(20L, createdTicket.CustomerId);
    }

    [Fact]
    public async Task UpdateUnit_PartialUpdate_PreservesExistingUnitCodeAndType()
    {
        // Arrange
        using var db = CreateInMemoryDbContext();
        await SeedFacilityAndManagerAsync(db, 1L, 10L);

        var unitType = new UnitType { Id = 1L, Name = "Standard", Code = "STD", HeightM = 2, WidthM = 2, LengthM = 2, VolumeM3 = 8 };
        var unit = new StorageUnit
        {
            Id = 1L,
            FacilityId = 1L,
            UnitCode = "U-101",
            UnitTypeId = 1L,
            PhysicalStatus = StorageUnitStatusConstants.Available,
            IsListed = true
        };
        db.UnitTypes.Add(unitType);
        db.StorageUnits.Add(unit);
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);

        // Act - partial update: change only physicalStatus and isListed, omit unitCode and unitTypeId
        var updateReq = new ManagerUpdateStorageUnitRequest
        {
            PhysicalStatus = StorageUnitStatusConstants.Maintenance,
            IsListed = false
        };
        var result = await service.UpdateUnitAsync(1L, updateReq, currentUserId: 10L, isSystemAdmin: false);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("U-101", result.UnitCode); // Preserved original
        Assert.Equal(1L, result.UnitTypeId); // Preserved original
        Assert.Equal(StorageUnitStatusConstants.Maintenance, result.PhysicalStatus);
        Assert.False(result.IsListed);
    }

    [Fact]
    public async Task Dashboard_TodayCheckInsAndOuts_FiltersOnlyCurrentDay()
    {
        // Arrange
        using var db = CreateInMemoryDbContext();
        await SeedFacilityAndManagerAsync(db, 1L, 10L);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var tomorrow = today.AddDays(1);

        db.Reservations.Add(new Reservation
        {
            Id = 100L,
            ReservationCode = "RES-TODAY",
            FacilityId = 1L,
            CustomerId = 2L,
            UnitTypeId = 1L,
            StartDate = today,
            EndDate = today.AddDays(30),
            Status = ReservationStatusConstants.Confirmed
        });
        db.Reservations.Add(new Reservation
        {
            Id = 101L,
            ReservationCode = "RES-TOMORROW",
            FacilityId = 1L,
            CustomerId = 2L,
            UnitTypeId = 1L,
            StartDate = tomorrow,
            EndDate = tomorrow.AddDays(30),
            Status = ReservationStatusConstants.Confirmed
        });

        var agr1 = new RentalAgreement { Id = 1L, AgreementNo = "AGR-1", CustomerId = 2L, FacilityId = 1L, Status = "active", StartDate = today, EndDate = today.AddDays(30), MonthlyRateSnapshot = 1000m, DepositSnapshot = 1000m };
        var agr2 = new RentalAgreement { Id = 2L, AgreementNo = "AGR-2", CustomerId = 2L, FacilityId = 1L, Status = "active", StartDate = today, EndDate = today.AddDays(30), MonthlyRateSnapshot = 1000m, DepositSnapshot = 1000m };
        db.RentalAgreements.AddRange(agr1, agr2);

        db.MoveOutRequests.Add(new MoveOutRequest
        {
            Id = 200L,
            AgreementId = 1L,
            RequestedBy = 2L,
            RequestedMoveOutDate = today,
            Status = MoveOutStatusConstants.Requested
        });
        db.MoveOutRequests.Add(new MoveOutRequest
        {
            Id = 201L,
            AgreementId = 2L,
            RequestedBy = 2L,
            RequestedMoveOutDate = tomorrow,
            Status = MoveOutStatusConstants.Requested
        });
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);

        // Act
        var dashboard = await service.GetFacilityDashboardAsync(1L, currentUserId: 10L, isSystemAdmin: false);

        // Assert - Only today items counted
        Assert.Equal(1, dashboard.DailySchedule.TodayCheckInsCount);
        Assert.Equal(1, dashboard.DailySchedule.TodayCheckOutsCount);
    }

    [Fact]
    public async Task ProcessRefundPayout_UsesNormalizedTransactionRefAndProofUrl()
    {
        // Arrange
        using var db = CreateInMemoryDbContext();
        await SeedFacilityAndManagerAsync(db, 1L, 10L);

        var custUser = new User { Id = 2L, Email = "cust2@test.com", PasswordHash = "hash", Status = "active" };
        var custProfile = new CustomerProfile { UserId = 2L, FullName = "Customer Two" };
        db.Users.Add(custUser);
        db.CustomerProfiles.Add(custProfile);

        var agreement = new RentalAgreement
        {
            Id = 1L,
            AgreementNo = "AGR-101",
            CustomerId = 2L,
            FacilityId = 1L,
            Status = RentalAgreementStatusConstants.Active,
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
            EndDate = DateOnly.FromDateTime(DateTime.UtcNow),
            MonthlyRateSnapshot = 1000m,
            DepositSnapshot = 1000m
        };
        db.RentalAgreements.Add(agreement);

        var payment = new Payment
        {
            Id = 1L,
            CustomerId = 2L,
            Amount = 1000m,
            Currency = "VND",
            Method = "vnpay", Provider = "vnpay", Metadata = "{}",
            Status = "completed",
            IdempotencyKey = "pmt-1"
        };
        db.Payments.Add(payment);

        var refund = new Refund
        {
            Id = 99L,
            PaymentId = 1L,
            AgreementId = 1L,
            Amount = 500000m,
            Currency = "VND",
            Reason = "{\"bank\":\"VCB\",\"account\":\"123456\",\"name\":\"Nguyen Van A\"}",
            Provider = "manual_bank_transfer",
            IdempotencyKey = "key-99",
            Status = "approved",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Refunds.Add(refund);
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);
        var req = new ManagerProcessRefundPayoutRequest
        {
            TransactionReference = "  TX-REF-999  ",
            ProofImageUrl = "  https://cdn.example.com/proof.jpg  ",
            Notes = "Chuyen khoan thanh cong"
        };

        // Act
        var result = await service.ProcessRefundPayoutAsync(99L, req, currentUserId: 10L, isSystemAdmin: false);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("TX-REF-999", result.TransactionReference); // Trimmed/normalized
        Assert.Equal("https://cdn.example.com/proof.jpg", result.ProofImageUrl);

        var notif = await db.Notifications.FirstOrDefaultAsync(n => n.TemplateCode == "REFUND_PAYOUT_COMPLETED");
        Assert.NotNull(notif);
        Assert.Contains("TX-REF-999", notif.Payload);

        var approval = await db.RefundApprovals.FirstOrDefaultAsync(a => a.RefundId == 99L);
        Assert.NotNull(approval);
        Assert.Equal(ApprovalDecisionConstants.Approved, approval!.Decision);
        Assert.NotNull(approval.Reason);
        Assert.True(approval.Reason!.Length <= 255, $"Approval reason length {approval.Reason.Length} exceeded 255");
    }

    [Fact]
    public async Task GetExpiringOrMoveOutAgreements_WhenInspectionStatusIsDraft_MapsToAssignedAndInspecting()
    {
        // Arrange
        using var db = CreateInMemoryDbContext();
        await SeedFacilityAndManagerAsync(db, 1L, 10L);

        var custUser = new User { Id = 20L, Email = "cust20@test.com", PasswordHash = "hash", Status = "active", PhoneNumber = "0909111222" };
        var custProfile = new CustomerProfile { UserId = 20L, FullName = "Customer Twenty" };
        var staffUser = new User { Id = 30L, Email = "staff30@test.com", PasswordHash = "hash", Status = "active" };
        var staffProfile = new EmployeeProfile { UserId = 30L, EmployeeCode = "EMP-030", FullName = "Inspector Staff", EmploymentStatus = "active" };
        var unitType = new UnitType { Id = 1L, Name = "Small", Code = "SM", HeightM = 2, WidthM = 2, LengthM = 2, VolumeM3 = 8 };
        var unit = new StorageUnit { Id = 100L, FacilityId = 1L, UnitTypeId = 1L, UnitCode = "A-100", PhysicalStatus = StorageUnitStatusConstants.Occupied, IsListed = true };

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var agreement = new RentalAgreement
        {
            Id = 500L,
            AgreementNo = "AGR-500",
            CustomerId = 20L,
            FacilityId = 1L,
            Status = RentalAgreementStatusConstants.MoveOutScheduled,
            StartDate = today.AddDays(-30),
            EndDate = today.AddDays(2),
            MonthlyRateSnapshot = 1000000m,
            DepositSnapshot = 1000000m,
            DepositBalance = 1000000m
        };

        var alloc = new UnitAllocation
        {
            Id = 501L,
            AgreementId = 500L,
            StorageUnitId = 100L,
            AllocationKind = AllocationKindConstants.Rental,
            AllocationStartDate = agreement.StartDate,
            AllocationEndDate = agreement.EndDate,
            Status = AllocationStatusConstants.Active
        };

        var moveOut = new MoveOutRequest
        {
            Id = 502L,
            AgreementId = 500L,
            RequestedBy = 20L,
            RequestedMoveOutDate = today.AddDays(1),
            Status = MoveOutStatusConstants.Requested
        };

        var draftInspection = new Inspection
        {
            Id = 503L,
            AgreementId = 500L,
            FacilityId = 1L,
            StorageUnitId = 100L,
            InspectedBy = 30L,
            InspectionType = "check_out",
            OverallCondition = "good",
            Status = InspectionStatusConstants.Draft,
            Summary = "Đã phân công kiểm tra kho trả phòng",
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.Users.AddRange(custUser, staffUser);
        db.CustomerProfiles.Add(custProfile);
        db.EmployeeProfiles.Add(staffProfile);
        db.UnitTypes.Add(unitType);
        db.StorageUnits.Add(unit);
        db.RentalAgreements.Add(agreement);
        db.UnitAllocations.Add(alloc);
        db.MoveOutRequests.Add(moveOut);
        db.Inspections.Add(draftInspection);
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);

        // Act
        var list = await service.GetExpiringOrMoveOutAgreementsAsync(1L, currentUserId: 10L, isSystemAdmin: false);

        // Assert
        var item = Assert.Single(list, x => x.Id == 500L);
        Assert.Equal("assigned", item.InspectionStatus);
        Assert.Equal("inspecting", item.PostInspectionStatus);
        Assert.Equal(30L, item.AssignedStaffId);
        Assert.Equal("Inspector Staff", item.AssignedStaffName);
    }

    [Fact]
    public async Task GetUnits_WhenNotesContainImgTag_ExtractsImageUrlAndCleansNotes()
    {
        // Arrange
        using var db = CreateInMemoryDbContext();
        await SeedFacilityAndManagerAsync(db, 1L, 10L);

        var unitType = new UnitType { Id = 1L, Name = "Small", Code = "SM", HeightM = 2, WidthM = 2, LengthM = 2, VolumeM3 = 8 };
        var unit = new StorageUnit
        {
            Id = 200L,
            FacilityId = 1L,
            UnitTypeId = 1L,
            UnitCode = "A-200",
            PhysicalStatus = StorageUnitStatusConstants.Available,
            IsListed = true,
            Notes = "[IMG:https://cdn.example.com/unit-a200.jpg] Kho sạch sẽ gần thang máy"
        };

        db.UnitTypes.Add(unitType);
        db.StorageUnits.Add(unit);
        await db.SaveChangesAsync();

        var service = new FacilityManagerService(db, NullLogger<FacilityManagerService>.Instance);

        // Act
        var paged = await service.GetUnitsAsync(1L, null, null, null, 1, 10, currentUserId: 10L, isSystemAdmin: false);

        // Assert
        var dto = Assert.Single(paged.Items, u => u.Id == 200L);
        Assert.Equal("https://cdn.example.com/unit-a200.jpg", dto.ImageUrl);
        Assert.Equal("Kho sạch sẽ gần thang máy", dto.Notes);
    }
}
