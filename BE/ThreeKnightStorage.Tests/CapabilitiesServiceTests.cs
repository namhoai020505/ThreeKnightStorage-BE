using Microsoft.EntityFrameworkCore;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;
using Xunit;

namespace ThreeKnightStorage.Tests;

public class CapabilitiesServiceTests
{
    private static ThreeKnightStorageDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new ThreeKnightStorageDbContext(options);
    }

    [Fact]
    public async Task GetUserCapabilities_FacilityManager_ReturnsMergedCapabilities()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var managerRole = new Role { Id = 3, Code = RoleConstants.FacilityManager, DisplayName = "Facility Manager" };
        var user = new User
        {
            Id = 10,
            Email = "manager@storage.local",
            PasswordHash = "hash",
            Status = UserStatusConstants.Active
        };
        db.Roles.Add(managerRole);
        db.Users.Add(user);
        db.UserRoles.Add(new UserRole { UserId = 10, RoleId = 3, Role = managerRole, User = user });
        db.StaffFacilityAssignments.Add(new StaffFacilityAssignment
        {
            EmployeeId = 10,
            FacilityId = 1,
            AssignmentRole = StaffAssignmentRoles.FacilityManager,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-10)
        });
        await db.SaveChangesAsync();

        var service = new CapabilitiesService(db);

        // Act
        var result = await service.GetUserCapabilitiesAsync(10);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(10, result.UserId);
        Assert.Contains(RoleConstants.FacilityManager, result.Roles);
        Assert.Contains("pricing:rates_view", result.Permissions);
        Assert.Contains("pricing:rate_change_request", result.Permissions);
        Assert.DoesNotContain("pricing:rates_manage", result.Permissions);
        Assert.DoesNotContain("pricing:ranges_view", result.Permissions);
        Assert.Contains("pricing:fees_view", result.Permissions);
        Assert.Contains("policies:view", result.Permissions);
        Assert.DoesNotContain("promotions:manage", result.Permissions);
        Assert.Contains("facility:dashboard", result.Permissions);
        Assert.Contains("shift:view", result.Permissions);
        Assert.NotNull(result.AssignedFacilityIds);
        Assert.Contains(1L, result.AssignedFacilityIds);
    }

    [Fact]
    public async Task GetUserCapabilities_BusinessOperationsAndAdmin_AreStrictlySeparated()
    {
        await using var db = CreateInMemoryDbContext();
        var opsRole = new Role { Id = 5, Code = RoleConstants.BusinessOperationsManager, DisplayName = "Business Operations Manager" };
        var adminRole = new Role { Id = 4, Code = RoleConstants.SystemAdministrator, DisplayName = "System Administrator" };
        var opsUser = new User { Id = 50, Email = "ops@storage.local", PasswordHash = "hash", Status = UserStatusConstants.Active };
        var adminUser = new User { Id = 60, Email = "admin@storage.local", PasswordHash = "hash", Status = UserStatusConstants.Active };
        db.Roles.AddRange(opsRole, adminRole);
        db.Users.AddRange(opsUser, adminUser);
        db.UserRoles.AddRange(
            new UserRole { UserId = 50, RoleId = 5, Role = opsRole, User = opsUser },
            new UserRole { UserId = 60, RoleId = 4, Role = adminRole, User = adminUser });
        await db.SaveChangesAsync();

        var service = new CapabilitiesService(db);

        var opsCaps = await service.GetUserCapabilitiesAsync(50);
        Assert.Contains("operations:facilities_manage", opsCaps.Permissions);
        Assert.Contains("operations:policies_manage", opsCaps.Permissions);
        Assert.Contains("pricing:rates_manage", opsCaps.Permissions);
        Assert.Contains("pricing:rate_change_approve", opsCaps.Permissions);
        Assert.DoesNotContain("pricing:ranges_manage", opsCaps.Permissions);
        Assert.Contains("pricing:fees_manage", opsCaps.Permissions);
        Assert.Contains("promotions:manage", opsCaps.Permissions);
        Assert.Contains("reports:system_export", opsCaps.Permissions);
        Assert.DoesNotContain("admin:users_manage", opsCaps.Permissions);

        var adminCaps = await service.GetUserCapabilitiesAsync(60);
        Assert.Contains("admin:users_manage", adminCaps.Permissions);
        Assert.Contains("admin:roles_manage", adminCaps.Permissions);
        Assert.Contains("admin:staff_assignments", adminCaps.Permissions);
        Assert.Contains("admin:audit_logs", adminCaps.Permissions);
        Assert.Contains("admin:login_histories", adminCaps.Permissions);
        Assert.DoesNotContain("pricing:fees_manage", adminCaps.Permissions);
        Assert.DoesNotContain("operations:policies_manage", adminCaps.Permissions);
    }

    [Fact]
    public async Task GetUserCapabilities_FacilityStaff_ReturnsStaffCapabilitiesIncludingShiftView()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var staffRole = new Role { Id = 2, Code = RoleConstants.FacilityStaff, DisplayName = "Facility Staff" };
        var user = new User
        {
            Id = 15,
            Email = "staff@storage.local",
            PasswordHash = "hash",
            Status = UserStatusConstants.Active
        };
        db.Roles.Add(staffRole);
        db.Users.Add(user);
        db.UserRoles.Add(new UserRole { UserId = 15, RoleId = 2, Role = staffRole, User = user });
        db.StaffFacilityAssignments.Add(new StaffFacilityAssignment
        {
            EmployeeId = 15,
            FacilityId = 1,
            AssignmentRole = StaffAssignmentRoles.FacilityStaff,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-5)
        });
        await db.SaveChangesAsync();

        var service = new CapabilitiesService(db);

        // Act
        var result = await service.GetUserCapabilitiesAsync(15);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(15, result.UserId);
        Assert.Contains(RoleConstants.FacilityStaff, result.Roles);
        Assert.Contains("shift:view", result.Permissions);
        Assert.Contains("handover:check", result.Permissions);
        Assert.Contains("qr:verify", result.Permissions);
        Assert.DoesNotContain("pricing:rates_manage", result.Permissions);
    }

    [Fact]
    public async Task GetUserCapabilities_Customer_ReturnsCustomerCapabilities()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var customerRole = new Role { Id = 1, Code = RoleConstants.Customer, DisplayName = "Customer" };
        var user = new User
        {
            Id = 20,
            Email = "customer@storage.local",
            PasswordHash = "hash",
            Status = UserStatusConstants.Active
        };
        db.Roles.Add(customerRole);
        db.Users.Add(user);
        db.UserRoles.Add(new UserRole { UserId = 20, RoleId = 1, Role = customerRole, User = user });
        await db.SaveChangesAsync();

        var service = new CapabilitiesService(db);

        // Act
        var result = await service.GetUserCapabilitiesAsync(20);

        // Assert
        Assert.NotNull(result);
        Assert.Contains(RoleConstants.Customer, result.Roles);
        Assert.Contains("catalog:view", result.Permissions);
        Assert.Contains("reservation:create", result.Permissions);
        Assert.Contains("unit:transfer", result.Permissions);
        Assert.DoesNotContain("pricing:rates_manage", result.Permissions);
    }

    [Fact]
    public async Task GetUserCapabilities_UserNotFound_ThrowsNotFound()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var service = new CapabilitiesService(db);

        // Act & Assert
        await Assert.ThrowsAsync<AppNotFoundException>(() => service.GetUserCapabilitiesAsync(999));
    }
}
