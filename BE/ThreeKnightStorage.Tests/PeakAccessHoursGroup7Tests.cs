using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Auth;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Manager;
using ThreeKnightStorage.Contracts.Operations;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;

namespace ThreeKnightStorage.Tests;

public class PeakAccessHoursGroup7Tests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private static ThreeKnightStorageDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase($"PeakAccessG7_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static FacilityManagerService CreateManagerService(
        ThreeKnightStorageDbContext db,
        OperationsAnalyticsSettings? settings = null) =>
        new(
            db,
            NullLogger<FacilityManagerService>.Instance,
            analyticsOptions: settings is null ? null : Options.Create(settings));

    private static async Task SeedFacilitiesAndEmployeesAsync(ThreeKnightStorageDbContext db, DateTimeOffset now)
    {
        db.Users.AddRange(
            new User { Id = 1, Email = "ops@g7.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new User { Id = 10, Email = "mgr1@g7.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new User { Id = 11, Email = "mgr2@g7.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new User { Id = 12, Email = "mgrNone@g7.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new User { Id = 20, Email = "stf1@g7.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new User { Id = 21, Email = "stf2@g7.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now });

        db.EmployeeProfiles.AddRange(
            new EmployeeProfile { UserId = 10, EmployeeCode = "MGR-1", FullName = "Manager One", EmploymentStatus = EmploymentStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 11, EmployeeCode = "MGR-2", FullName = "Manager Two", EmploymentStatus = EmploymentStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 20, EmployeeCode = "STF-1", FullName = "Staff One", EmploymentStatus = EmploymentStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 21, EmployeeCode = "STF-2", FullName = "Staff Two", EmploymentStatus = EmploymentStatusConstants.Active, CreatedAt = now, UpdatedAt = now });

        db.Facilities.AddRange(
            new Facility { Id = 1, Code = "VN-1", Name = "HCM Hub", AddressLine = "1 St", City = "HCM", Timezone = "Asia/Ho_Chi_Minh", Status = FacilityStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new Facility { Id = 2, Code = "US-1", Name = "New York Hub", AddressLine = "2 St", City = "NYC", Timezone = "America/New_York", Status = FacilityStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new Facility { Id = 3, Code = "BAD-TZ", Name = "Fallback TZ Hub", AddressLine = "3 St", City = "HCM", Timezone = "Invalid/Mars_Zone", Status = FacilityStatusConstants.Active, CreatedAt = now, UpdatedAt = now });

        db.StaffFacilityAssignments.AddRange(
            new StaffFacilityAssignment { Id = 1, EmployeeId = 10, FacilityId = 1, AssignmentRole = StaffAssignmentRoles.FacilityManager, StartsAt = now.AddDays(-60) },
            new StaffFacilityAssignment { Id = 2, EmployeeId = 11, FacilityId = 2, AssignmentRole = StaffAssignmentRoles.FacilityManager, StartsAt = now.AddDays(-60) },
            new StaffFacilityAssignment { Id = 3, EmployeeId = 20, FacilityId = 1, AssignmentRole = StaffAssignmentRoles.FacilityStaff, StartsAt = now.AddDays(-60) },
            new StaffFacilityAssignment { Id = 4, EmployeeId = 21, FacilityId = 1, AssignmentRole = StaffAssignmentRoles.FacilityStaff, StartsAt = now.AddDays(-60) });

        db.AccessPoints.AddRange(
            new AccessPoint { Id = 101, FacilityId = 1, Code = "AP-VN", Name = "Gate VN", AccessPointType = "gate", Status = "active" },
            new AccessPoint { Id = 102, FacilityId = 2, Code = "AP-US", Name = "Gate US", AccessPointType = "gate", Status = "active" },
            new AccessPoint { Id = 103, FacilityId = 3, Code = "AP-BAD", Name = "Gate Fallback", AccessPointType = "gate", Status = "active" });

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task TimezoneConversion_UtcToVietnam_DstAmericaNewYork_AndInvalidTimezoneFallback()
    {
        await using var db = CreateDbContext();
        var now = DateTimeOffset.UtcNow;
        await SeedFacilitiesAndEmployeesAsync(db, now);

        // AC-7.3: 01:00 UTC on 2026-06-15 -> 08:00 Asia/Ho_Chi_Minh (UTC+7) -> slot 2 (08:00-12:00)
        var vnEventUtc = new DateTimeOffset(2026, 6, 15, 1, 0, 0, TimeSpan.Zero);

        // DST spring-forward / summer in America/New_York (EDT = UTC-4):
        // 2026-06-15 12:30 UTC = 08:30 EDT -> slot 2 (08:00-12:00)
        // Standard time in America/New_York (EST = UTC-5):
        // 2026-01-15 12:30 UTC = 07:30 EST -> slot 1 (04:00-08:00)
        var nySummerUtc = new DateTimeOffset(2026, 6, 15, 12, 30, 0, TimeSpan.Zero);
        var nyWinterUtc = new DateTimeOffset(2026, 1, 15, 12, 30, 0, TimeSpan.Zero);

        // Invalid timezone facility safely falls back to Asia/Ho_Chi_Minh (UTC+7):
        // 2026-06-15 01:00 UTC -> 08:00 local -> slot 2 (08:00-12:00)
        db.AccessEvents.AddRange(
            new AccessEvent { Id = 1, AccessPointId = 101, OccurredAt = vnEventUtc, Result = "granted", Metadata = "{}" },
            new AccessEvent { Id = 2, AccessPointId = 102, OccurredAt = nySummerUtc, Result = "granted", Metadata = "{}" },
            new AccessEvent { Id = 3, AccessPointId = 102, OccurredAt = nyWinterUtc, Result = "denied", Metadata = "{}" },
            new AccessEvent { Id = 4, AccessPointId = 103, OccurredAt = vnEventUtc, Result = "granted", Metadata = "{}" });

        // Shift crossing US spring-forward DST gap (2026-03-08 01:00 EST -> 05:00 EDT) must NOT throw
        db.StaffShifts.Add(new StaffShift
        {
            Id = 50,
            FacilityId = 2,
            ShiftName = "DST Gap Night Shift",
            StartsAt = new DateTimeOffset(2026, 3, 8, 6, 0, 0, TimeSpan.Zero), // 01:00 EST
            EndsAt = new DateTimeOffset(2026, 3, 8, 9, 0, 0, TimeSpan.Zero),   // 05:00 EDT
            Status = StaffShiftStatusConstants.Completed,
            CreatedBy = 1,
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        var service = CreateManagerService(db);

        var vnRes = await service.GetPeakAccessHoursAsync(
            new PeakAccessHoursQueryParameters
            {
                FacilityId = 1,
                From = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero),
                To = new DateTimeOffset(2026, 6, 30, 0, 0, 0, TimeSpan.Zero)
            },
            currentUserId: 1,
            isGlobalOperations: true);

        Assert.Equal(6, vnRes.Slots.Count);
        Assert.Equal(1, vnRes.Slots[2].GrantedCount); // 08:00-12:00, NOT 00:00-04:00 UTC!
        Assert.Equal(0, vnRes.Slots[0].TotalEvents);
        Assert.Equal("08:00-12:00", vnRes.PeakSlot!.Label);

        var nyRes = await service.GetPeakAccessHoursAsync(
            new PeakAccessHoursQueryParameters
            {
                FacilityId = 2,
                From = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
                To = new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero)
            },
            currentUserId: 1,
            isGlobalOperations: true);

        Assert.Equal(1, nyRes.Slots[1].DeniedCount);  // 07:30 EST -> 04:00-08:00
        Assert.Equal(1, nyRes.Slots[2].GrantedCount); // 08:30 EDT -> 08:00-12:00
        Assert.Equal(1, nyRes.Slots[0].ShiftCount);   // DST night shift overlaps 00:00-04:00
        Assert.Equal(1, nyRes.Slots[1].ShiftCount);   // DST night shift overlaps 04:00-08:00

        var badTzRes = await service.GetPeakAccessHoursAsync(
            new PeakAccessHoursQueryParameters
            {
                FacilityId = 3,
                From = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero),
                To = new DateTimeOffset(2026, 6, 30, 0, 0, 0, TimeSpan.Zero)
            },
            currentUserId: 1,
            isGlobalOperations: true);

        Assert.Equal(1, badTzRes.Slots[2].GrantedCount); // Fallback UTC+7 -> 08:00-12:00
    }

    [Fact]
    public async Task SlotBoundaries_00_00_04_00_23_59_And_24_00_NextDay_BucketAccurately()
    {
        await using var db = CreateDbContext();
        var now = DateTimeOffset.UtcNow;
        await SeedFacilitiesAndEmployeesAsync(db, now);

        var vnOffset = TimeSpan.FromHours(7);
        var at0000 = new DateTimeOffset(2026, 11, 10, 0, 0, 0, vnOffset);
        var at035959 = new DateTimeOffset(2026, 11, 10, 3, 59, 59, vnOffset);
        var at0400 = new DateTimeOffset(2026, 11, 10, 4, 0, 0, vnOffset);
        var at235959 = new DateTimeOffset(2026, 11, 10, 23, 59, 59, vnOffset);
        var at2400NextDay = new DateTimeOffset(2026, 11, 11, 0, 0, 0, vnOffset);

        db.AccessEvents.AddRange(
            new AccessEvent { Id = 1, AccessPointId = 101, OccurredAt = at0000.ToUniversalTime(), Result = "granted", Metadata = "{}" },
            new AccessEvent { Id = 2, AccessPointId = 101, OccurredAt = at035959.ToUniversalTime(), Result = "granted", Metadata = "{}" },
            new AccessEvent { Id = 3, AccessPointId = 101, OccurredAt = at0400.ToUniversalTime(), Result = "denied", Metadata = "{}" },
            new AccessEvent { Id = 4, AccessPointId = 101, OccurredAt = at235959.ToUniversalTime(), Result = "granted", Metadata = "{}" },
            new AccessEvent { Id = 5, AccessPointId = 101, OccurredAt = at2400NextDay.ToUniversalTime(), Result = "denied", Metadata = "{}" });
        await db.SaveChangesAsync();

        var service = CreateManagerService(db);
        var res = await service.GetPeakAccessHoursAsync(
            new PeakAccessHoursQueryParameters
            {
                FacilityId = 1,
                From = at0000,
                To = at2400NextDay
            },
            currentUserId: 1,
            isGlobalOperations: true);

        Assert.Equal(3, res.Slots[0].TotalEvents);  // 00:00, 03:59:59, and next-day 00:00 (24:00)
        Assert.Equal(2, res.Slots[0].GrantedCount);
        Assert.Equal(1, res.Slots[0].DeniedCount);
        Assert.Equal(1, res.Slots[1].TotalEvents);  // exact 04:00 belongs to [04:00, 08:00)
        Assert.Equal(1, res.Slots[1].DeniedCount);
        Assert.Equal(1, res.Slots[5].TotalEvents);  // 23:59:59 belongs to [20:00, 24:00)
        Assert.Equal(5, res.TotalEvents);
    }

    [Fact]
    public async Task Default30DayWindow_ResultFilters_DateValidation_AndRealShiftIntersection()
    {
        await using var db = CreateDbContext();
        var now = DateTimeOffset.UtcNow;
        await SeedFacilitiesAndEmployeesAsync(db, now);

        var vnOffset = TimeSpan.FromHours(7);
        var recentDay = DateOnly.FromDateTime(now.ToOffset(vnOffset).DateTime.AddDays(-2));
        var eventTime = new DateTimeOffset(recentDay.ToDateTime(new TimeOnly(9, 30)), vnOffset).ToUniversalTime();
        var oldEventOutside30d = now.AddDays(-35);

        db.AccessEvents.AddRange(
            new AccessEvent { Id = 1, AccessPointId = 101, OccurredAt = eventTime, Result = "granted", Metadata = "{}" },
            new AccessEvent { Id = 2, AccessPointId = 101, OccurredAt = eventTime.AddMinutes(5), Result = "granted", Metadata = "{}" },
            new AccessEvent { Id = 3, AccessPointId = 101, OccurredAt = eventTime.AddMinutes(10), Result = "denied", Metadata = "{}" },
            new AccessEvent { Id = 4, AccessPointId = 101, OccurredAt = eventTime.AddMinutes(15), Result = "error", Metadata = "{}" },
            new AccessEvent { Id = 5, AccessPointId = 101, OccurredAt = oldEventOutside30d, Result = "granted", Metadata = "{}" });

        // Overnight shift 22:00 -> 06:00 next day with 2 assignments (1 checked_in, 1 absent) + 1 cancelled shift
        var overnightStart = new DateTimeOffset(recentDay.ToDateTime(new TimeOnly(22, 0)), vnOffset).ToUniversalTime();
        var overnightEnd = new DateTimeOffset(recentDay.AddDays(1).ToDateTime(new TimeOnly(6, 0)), vnOffset).ToUniversalTime();
        var morningStart = new DateTimeOffset(recentDay.ToDateTime(new TimeOnly(8, 0)), vnOffset).ToUniversalTime();
        var morningEnd = new DateTimeOffset(recentDay.ToDateTime(new TimeOnly(12, 0)), vnOffset).ToUniversalTime();

        db.StaffShifts.AddRange(
            new StaffShift { Id = 1, FacilityId = 1, ShiftName = "Ca Đêm", StartsAt = overnightStart, EndsAt = overnightEnd, Status = StaffShiftStatusConstants.Completed, CreatedBy = 10, CreatedAt = now },
            new StaffShift { Id = 2, FacilityId = 1, ShiftName = "Ca Sáng", StartsAt = morningStart, EndsAt = morningEnd, Status = StaffShiftStatusConstants.Completed, CreatedBy = 10, CreatedAt = now },
            new StaffShift { Id = 3, FacilityId = 1, ShiftName = "Ca Hủy", StartsAt = morningStart, EndsAt = morningEnd, Status = StaffShiftStatusConstants.Cancelled, CreatedBy = 10, CreatedAt = now });

        db.ShiftAssignments.AddRange(
            new ShiftAssignment { ShiftId = 1, EmployeeId = 20, DutyRole = DutyRoleConstants.Staff, Status = ShiftAssignmentStatusConstants.CheckedOut, CheckInAt = overnightStart, CheckOutAt = overnightEnd },
            new ShiftAssignment { ShiftId = 1, EmployeeId = 21, DutyRole = DutyRoleConstants.Staff, Status = ShiftAssignmentStatusConstants.Absent },
            new ShiftAssignment { ShiftId = 2, EmployeeId = 20, DutyRole = DutyRoleConstants.Staff, Status = ShiftAssignmentStatusConstants.Scheduled },
            new ShiftAssignment { ShiftId = 2, EmployeeId = 21, DutyRole = DutyRoleConstants.ShiftLead, Status = ShiftAssignmentStatusConstants.CheckedIn, CheckInAt = morningStart },
            new ShiftAssignment { ShiftId = 3, EmployeeId = 20, DutyRole = DutyRoleConstants.Staff, Status = ShiftAssignmentStatusConstants.Scheduled });

        await db.SaveChangesAsync();

        var service = CreateManagerService(db);

        // 1. Default query: last 30 days, granted + denied (excludes 'error' and 35-day-old event)
        var def = await service.GetPeakAccessHoursAsync(new PeakAccessHoursQueryParameters { FacilityId = 1 }, 1, true);
        Assert.Equal(PeakAccessAnalyticsConstants.ResultFilterGrantedAndDenied, def.ResultFilter);
        Assert.InRange((def.To - def.From).TotalDays, 29.99, 30.01);
        Assert.Equal(2, def.TotalGrantedCount);
        Assert.Equal(1, def.TotalDeniedCount);
        Assert.Equal(0, def.TotalErrorCount);
        Assert.Equal(3, def.TotalEvents);

        // Morning shift 08:00-12:00 intersects ONLY slot 2 (not slot 1 or 3); cancelled shift ignored
        Assert.Equal(1, def.Slots[2].ShiftCount);
        Assert.Equal(2, def.Slots[2].AssignedStaffCount);
        Assert.Equal(2, def.Slots[2].ShiftAssignmentCount);
        Assert.Equal(1, def.Slots[2].AttendedAssignmentCount);
        Assert.Equal(0, def.Slots[3].ShiftCount);

        // Overnight shift 22:00-06:00 intersects slots 5, 0, 1; absent staff (21) excluded!
        foreach (var idx in new[] { 5, 0, 1 })
        {
            Assert.Equal(1, def.Slots[idx].ShiftCount);
            Assert.Equal(1, def.Slots[idx].AssignedStaffCount);
            Assert.Equal(1, def.Slots[idx].AttendedAssignmentCount);
        }

        // 2. Filter = granted
        var grantedOnly = await service.GetPeakAccessHoursAsync(new PeakAccessHoursQueryParameters { FacilityId = 1, Result = "granted" }, 1, true);
        Assert.Equal(2, grantedOnly.TotalGrantedCount);
        Assert.Equal(0, grantedOnly.TotalDeniedCount);
        Assert.Equal(2, grantedOnly.TotalEvents);

        // 3. Filter = denied
        var deniedOnly = await service.GetPeakAccessHoursAsync(new PeakAccessHoursQueryParameters { FacilityId = 1, Result = "denied" }, 1, true);
        Assert.Equal(0, deniedOnly.TotalGrantedCount);
        Assert.Equal(1, deniedOnly.TotalDeniedCount);
        Assert.Equal(1, deniedOnly.TotalEvents);

        // 4. Filter = error
        var errorOnly = await service.GetPeakAccessHoursAsync(new PeakAccessHoursQueryParameters { FacilityId = 1, Result = "error" }, 1, true);
        Assert.Equal(1, errorOnly.TotalErrorCount);
        Assert.Equal(1, errorOnly.TotalEvents);

        // 5. Invalid filter & invalid date range & range too large
        var badFilterEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.GetPeakAccessHoursAsync(new PeakAccessHoursQueryParameters { FacilityId = 1, Result = "bogus" }, 1, true));
        Assert.Equal(OperationsErrors.InvalidAccessEventResultFilter.Code, badFilterEx.Error.Code);

        var badDatesEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.GetPeakAccessHoursAsync(new PeakAccessHoursQueryParameters { FacilityId = 1, From = now, To = now.AddHours(-1) }, 1, true));
        Assert.Equal(OperationsErrors.InvalidDates.Code, badDatesEx.Error.Code);

        var tooLargeEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.GetPeakAccessHoursAsync(new PeakAccessHoursQueryParameters { FacilityId = 1, From = now.AddDays(-400), To = now }, 1, true));
        Assert.Equal(OperationsErrors.DateRangeTooLargeCode, tooLargeEx.Error.Code);
    }

    [Fact]
    public async Task FacilityScope_OperationsGlobalVsManagerScoped_ServiceAndHttpPipeline_AndOperationsCanAssignShifts()
    {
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
                new User { Id = 98, Email = "ops.g7@test.local", PhoneNumber = "0909000098", PasswordHash = pwHash, Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
                new User { Id = 99, Email = "admin.g7@test.local", PhoneNumber = "0909000099", PasswordHash = pwHash, Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now });
            db.UserRoles.AddRange(
                new UserRole { UserId = 98, RoleId = 5, GrantedAt = now },
                new UserRole { UserId = 99, RoleId = 4, GrantedAt = now });

            var ap1 = new AccessPoint { Id = 901, FacilityId = 1, Code = "AP-G7-1", Name = "Gate 1", AccessPointType = "gate", Status = "active" };
            var ap2 = new AccessPoint { Id = 902, FacilityId = 2, Code = "AP-G7-2", Name = "Gate 2", AccessPointType = "gate", Status = "active" };
            db.AccessPoints.AddRange(ap1, ap2);
            db.AccessEvents.AddRange(
                new AccessEvent { Id = 901, AccessPointId = 901, OccurredAt = now.AddHours(-2), Result = "granted", Metadata = "{}" },
                new AccessEvent { Id = 902, AccessPointId = 902, OccurredAt = now.AddHours(-2), Result = "denied", Metadata = "{}" });

            await db.SaveChangesAsync();
        }

        var client = factory.CreateClient();

        async Task<string> LoginAsync(string email)
        {
            var resp = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = email, Password = "Pass@123" });
            resp.EnsureSuccessStatusCode();
            return (await resp.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(JsonOpts))!.Data!.AccessToken;
        }

        var opsToken = await LoginAsync("ops.g7@test.local");
        var adminToken = await LoginAsync("admin.g7@test.local");
        var mgrToken = await LoginAsync("mgr1@test.local");
        var staffToken = await LoginAsync("staff1@test.local");
        var custToken = await LoginAsync("cust1@test.local");

        // 1. Business Operations Manager: queries system-wide (both Fac 1 & Fac 2) AND creates/assigns shifts via existing API
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opsToken);
        var opsGlobal = await client.GetFromJsonAsync<ApiResponse<PeakAccessHoursResponseDto>>("/api/operations/analytics/peak-access-hours", JsonOpts);
        Assert.NotNull(opsGlobal?.Data);
        Assert.Equal(2, opsGlobal!.Data!.TotalEvents);
        Assert.Contains(1L, opsGlobal.Data.ScopedFacilityIds);
        Assert.Contains(2L, opsGlobal.Data.ScopedFacilityIds);

        var createShiftResp = await client.PostAsJsonAsync("/api/manager/facilities/1/shifts", new ManagerCreateShiftRequest
        {
            ShiftName = "Ca Tăng Cường Giờ Cao Điểm",
            StartsAt = now.AddDays(2),
            EndsAt = now.AddDays(2).AddHours(4),
            Status = StaffShiftStatusConstants.Planned
        });
        createShiftResp.EnsureSuccessStatusCode();
        var createdShift = (await createShiftResp.Content.ReadFromJsonAsync<ApiResponse<ManagerStaffShiftDto>>(JsonOpts))!.Data!;

        var assignResp = await client.PostAsJsonAsync("/api/manager/facilities/1/shift-assignments", new ManagerCreateShiftAssignmentRequest
        {
            ShiftId = createdShift.Id,
            EmployeeId = 20, // staff1 assigned to facility 1 in baseline
            DutyRole = DutyRoleConstants.Staff
        });
        assignResp.EnsureSuccessStatusCode();

        // 2. Facility Manager (assigned only to Facility 1): CAN query Facility 1 (and null -> scoped to Fac 1 only), FORBIDDEN on Facility 2
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", mgrToken);
        var mgrOwn = await client.GetFromJsonAsync<ApiResponse<PeakAccessHoursResponseDto>>("/api/manager/analytics/peak-access-hours?facilityId=1", JsonOpts);
        Assert.Equal(1, mgrOwn!.Data!.TotalEvents);
        Assert.Equal([1L], mgrOwn.Data.ScopedFacilityIds);

        var mgrDefault = await client.GetFromJsonAsync<ApiResponse<PeakAccessHoursResponseDto>>("/api/manager/analytics/peak-access-hours", JsonOpts);
        Assert.Equal([1L], mgrDefault!.Data!.ScopedFacilityIds);
        Assert.Equal(1, mgrDefault.Data.TotalEvents);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/manager/analytics/peak-access-hours?facilityId=2")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/manager/facilities/2/shifts")).StatusCode);

        // 3. Customer, Staff, and System Administrator are ALL forbidden
        foreach (var forbiddenToken in new[] { custToken, staffToken, adminToken })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", forbiddenToken);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/operations/analytics/peak-access-hours")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/manager/analytics/peak-access-hours")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/manager/facilities/1/shifts")).StatusCode);
        }
    }

    [Fact]
    public async Task CheckInAndCheckOutCounts_RespectTimezone_DeduplicateCompletedInspection_AndIgnoreAccessResultFilter()
    {
        await using var db = CreateDbContext();
        var now = DateTimeOffset.UtcNow;
        await SeedFacilitiesAndEmployeesAsync(db, now);

        var from = new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero);
        var to = new DateTimeOffset(2026, 7, 31, 23, 59, 59, TimeSpan.Zero);

        // VN (UTC+7):
        // - Agreement 1001: CheckedInAt 02:00Z => 09:00 local (slot 2); completed check_out inspection at 08:30Z => 15:30 local (slot 3)
        //                   AND CheckedOutAt at 11:00Z => 18:00 local (slot 4) -> MUST NOT double-count slot 4!
        // - Agreement 1002: CheckedInAt 02:30Z => 09:30 local (slot 2); NO completed inspection, CheckedOutAt 11:15Z => 18:15 local (slot 4) -> counted via fallback
        // - Agreement 1003: CheckedInAt 07:00Z => 14:00 local (slot 3); legacy 'move_out' completed inspection with InspectedAt=null, CreatedAt 08:45Z => 15:45 local (slot 3)
        // - Agreement 1004: CheckedInAt null (not checked in yet) -> excluded
        // - Agreement 1005: CheckedInAt outside [from, to] -> excluded
        // NY (UTC-4 in July EDT):
        // - Agreement 2001: CheckedInAt 17:30Z => 13:30 local (slot 3)
        db.RentalAgreements.AddRange(
            new RentalAgreement
            {
                Id = 1001, AgreementNo = "AGR-1001", ReservationId = 1, CustomerId = 1, FacilityId = 1, PolicyVersionId = 1,
                StartDate = new DateOnly(2026, 7, 10), EndDate = new DateOnly(2026, 8, 10), Status = RentalAgreementStatusConstants.Completed,
                CheckedInAt = new DateTimeOffset(2026, 7, 10, 2, 0, 0, TimeSpan.Zero),
                CheckedOutAt = new DateTimeOffset(2026, 7, 20, 11, 0, 0, TimeSpan.Zero),
                CreatedAt = from, UpdatedAt = from
            },
            new RentalAgreement
            {
                Id = 1002, AgreementNo = "AGR-1002", ReservationId = 2, CustomerId = 1, FacilityId = 1, PolicyVersionId = 1,
                StartDate = new DateOnly(2026, 7, 11), EndDate = new DateOnly(2026, 8, 11), Status = RentalAgreementStatusConstants.Completed,
                CheckedInAt = new DateTimeOffset(2026, 7, 11, 2, 30, 0, TimeSpan.Zero),
                CheckedOutAt = new DateTimeOffset(2026, 7, 21, 11, 15, 0, TimeSpan.Zero),
                CreatedAt = from, UpdatedAt = from
            },
            new RentalAgreement
            {
                Id = 1003, AgreementNo = "AGR-1003", ReservationId = 3, CustomerId = 1, FacilityId = 1, PolicyVersionId = 1,
                StartDate = new DateOnly(2026, 7, 12), EndDate = new DateOnly(2026, 8, 12), Status = RentalAgreementStatusConstants.Completed,
                CheckedInAt = new DateTimeOffset(2026, 7, 12, 7, 0, 0, TimeSpan.Zero),
                CreatedAt = from, UpdatedAt = from
            },
            new RentalAgreement
            {
                Id = 1004, AgreementNo = "AGR-1004", ReservationId = 4, CustomerId = 1, FacilityId = 1, PolicyVersionId = 1,
                StartDate = new DateOnly(2026, 7, 13), EndDate = new DateOnly(2026, 8, 13), Status = RentalAgreementStatusConstants.Active,
                CheckedInAt = null, CreatedAt = from, UpdatedAt = from
            },
            new RentalAgreement
            {
                Id = 1005, AgreementNo = "AGR-1005", ReservationId = 5, CustomerId = 1, FacilityId = 1, PolicyVersionId = 1,
                StartDate = new DateOnly(2026, 5, 1), EndDate = new DateOnly(2026, 6, 1), Status = RentalAgreementStatusConstants.Completed,
                CheckedInAt = new DateTimeOffset(2026, 5, 1, 2, 0, 0, TimeSpan.Zero),
                CheckedOutAt = new DateTimeOffset(2026, 5, 30, 8, 0, 0, TimeSpan.Zero),
                CreatedAt = from.AddMonths(-2), UpdatedAt = from.AddMonths(-2)
            },
            new RentalAgreement
            {
                Id = 2001, AgreementNo = "AGR-2001", ReservationId = 6, CustomerId = 1, FacilityId = 2, PolicyVersionId = 1,
                StartDate = new DateOnly(2026, 7, 15), EndDate = new DateOnly(2026, 8, 15), Status = RentalAgreementStatusConstants.Active,
                CheckedInAt = new DateTimeOffset(2026, 7, 15, 17, 30, 0, TimeSpan.Zero),
                CreatedAt = from, UpdatedAt = from
            });

        db.Inspections.AddRange(
            // Completed check_out for AGR-1001 (supersedes CheckedOutAt to avoid double-counting)
            new Inspection
            {
                Id = 501, FacilityId = 1, AgreementId = 1001, InspectedBy = 20,
                InspectionType = InspectionTypeConstants.CheckOut, Status = InspectionStatusConstants.Completed,
                InspectedAt = new DateTimeOffset(2026, 7, 20, 8, 30, 0, TimeSpan.Zero),
                CreatedAt = new DateTimeOffset(2026, 7, 20, 8, 0, 0, TimeSpan.Zero)
            },
            // Draft check_out for AGR-1002 -> ignored, so AGR-1002 falls back to CheckedOutAt (slot 4)
            new Inspection
            {
                Id = 502, FacilityId = 1, AgreementId = 1002, InspectedBy = 20,
                InspectionType = InspectionTypeConstants.CheckOut, Status = InspectionStatusConstants.Draft,
                InspectedAt = new DateTimeOffset(2026, 7, 21, 1, 0, 0, TimeSpan.Zero),
                CreatedAt = new DateTimeOffset(2026, 7, 21, 1, 0, 0, TimeSpan.Zero)
            },
            // Legacy completed move_out with null InspectedAt -> uses CreatedAt (08:45Z = 15:45 VN -> slot 3)
            new Inspection
            {
                Id = 503, FacilityId = 1, AgreementId = 1003, InspectedBy = 20,
                InspectionType = PeakAccessAnalyticsConstants.LegacyMoveOutInspectionType, Status = InspectionStatusConstants.Completed,
                InspectedAt = null,
                CreatedAt = new DateTimeOffset(2026, 7, 22, 8, 45, 0, TimeSpan.Zero)
            },
            // Completed check_in inspection -> must NOT be counted as check-out
            new Inspection
            {
                Id = 504, FacilityId = 1, AgreementId = 1001, InspectedBy = 20,
                InspectionType = InspectionTypeConstants.CheckIn, Status = InspectionStatusConstants.Completed,
                InspectedAt = new DateTimeOffset(2026, 7, 10, 2, 0, 0, TimeSpan.Zero),
                CreatedAt = new DateTimeOffset(2026, 7, 10, 2, 0, 0, TimeSpan.Zero)
            });

        // Only 1 granted access event so filtering result=denied yields 0 access events
        db.AccessEvents.Add(new AccessEvent
        {
            Id = 701, AccessPointId = 101,
            OccurredAt = new DateTimeOffset(2026, 7, 10, 13, 0, 0, TimeSpan.Zero), // 20:00 VN (slot 5)
            Result = "granted", Metadata = "{}"
        });

        await db.SaveChangesAsync();
        var service = CreateManagerService(db);

        // Manager of Facility 1 querying with Result = "denied" -> access events = 0, check-in/out unaffected & scoped to Fac 1
        var mgrRes = await service.GetPeakAccessHoursAsync(
            new PeakAccessHoursQueryParameters { From = from, To = to, Result = "denied" },
            currentUserId: 10,
            isGlobalOperations: false);

        Assert.Equal(0, mgrRes.TotalEvents);
        Assert.Null(mgrRes.PeakSlot);

        Assert.Equal(3, mgrRes.TotalCheckInCount);
        Assert.Equal(2, mgrRes.Slots[2].CheckInCount); // 09:00 & 09:30 VN
        Assert.Equal(1, mgrRes.Slots[3].CheckInCount); // 14:00 VN
        Assert.Equal(2, mgrRes.PeakCheckInSlot!.SlotIndex);
        Assert.Equal("08:00-12:00", mgrRes.PeakCheckInSlot.Label);

        Assert.Equal(3, mgrRes.TotalCheckOutCount);
        Assert.Equal(2, mgrRes.Slots[3].CheckOutCount); // 15:30 & 15:45 VN
        Assert.Equal(1, mgrRes.Slots[4].CheckOutCount); // 18:15 VN fallback only (AGR-1001 NOT double-counted)
        Assert.Equal(3, mgrRes.PeakCheckOutSlot!.SlotIndex);
        Assert.Equal("12:00-16:00", mgrRes.PeakCheckOutSlot.Label);

        // Operations querying globally: includes NY AGR-2001 (13:30 EDT => slot 3) -> tie 2 vs 2 on check-in (slot 2 wins tie-break!)
        var opsRes = await service.GetPeakAccessHoursAsync(
            new PeakAccessHoursQueryParameters { From = from, To = to },
            currentUserId: 1,
            isGlobalOperations: true);

        Assert.Equal(4, opsRes.TotalCheckInCount);
        Assert.Equal(2, opsRes.Slots[2].CheckInCount);
        Assert.Equal(2, opsRes.Slots[3].CheckInCount);
        Assert.Equal(2, opsRes.PeakCheckInSlot!.SlotIndex);
        Assert.Equal(1, opsRes.TotalEvents);
        Assert.Equal(5, opsRes.PeakSlot!.SlotIndex);

        // Facility 3 has zero activity -> all peak slots null
        var emptyRes = await service.GetPeakAccessHoursAsync(
            new PeakAccessHoursQueryParameters { FacilityId = 3, From = from, To = to },
            currentUserId: 1,
            isGlobalOperations: true);

        Assert.Equal(0, emptyRes.TotalCheckInCount);
        Assert.Equal(0, emptyRes.TotalCheckOutCount);
        Assert.Null(emptyRes.PeakSlot);
        Assert.Null(emptyRes.PeakCheckInSlot);
        Assert.Null(emptyRes.PeakCheckOutSlot);
    }
}
