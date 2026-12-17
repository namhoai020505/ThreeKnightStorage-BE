using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Staff;
using ThreeKnightStorage.Controllers;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;

namespace ThreeKnightStorage.Tests;

public class ShiftSwapGroup5Tests
{
    private sealed class FailingOnNextSaveDbContext : ThreeKnightStorageDbContext
    {
        public bool FailNextSave { get; set; }

        public FailingOnNextSaveDbContext(DbContextOptions<ThreeKnightStorageDbContext> options)
            : base(options)
        {
        }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (FailNextSave)
            {
                FailNextSave = false;
                throw new DbUpdateException("Simulated database failure during atomic shift swap.");
            }

            return base.SaveChangesAsync(cancellationToken);
        }
    }

    private static ThreeKnightStorageDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase($"ShiftSwapG5_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static FailingOnNextSaveDbContext CreateFailingDbContext() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase($"ShiftSwapG5Fail_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static FacilityStaffService CreateStaffService(ThreeKnightStorageDbContext db, int cutoffHours = 12) =>
        new(
            db,
            Options.Create(new PaymentSettings { SePay = new SePayConfig { InvoicePrefix = "DH" } }),
            shiftSwapOptions: Options.Create(new ShiftSwapSettings { CutoffHours = cutoffHours }));

    private static FacilityManagerService CreateManagerService(ThreeKnightStorageDbContext db, int cutoffHours = 12) =>
        new(
            db,
            NullLogger<FacilityManagerService>.Instance,
            shiftSwapOptions: Options.Create(new ShiftSwapSettings { CutoffHours = cutoffHours }));

    private static async Task<(
        User StaffA,
        User StaffB,
        User StaffCFac2,
        User ManagerFac1,
        User ManagerFac2,
        StaffShift ShiftX,
        StaffShift ShiftY,
        StaffShift ShiftFac2,
        DateTimeOffset Now)> SeedScenarioAsync(ThreeKnightStorageDbContext db)
    {
        var now = DateTimeOffset.UtcNow;

        var staffA = new User { Id = 20, Email = "staffA@g5.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var staffB = new User { Id = 21, Email = "staffB@g5.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var staffC = new User { Id = 22, Email = "staffC@g5.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var mgr1 = new User { Id = 30, Email = "mgr1@g5.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var mgr2 = new User { Id = 31, Email = "mgr2@g5.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        db.Users.AddRange(staffA, staffB, staffC, mgr1, mgr2);

        db.EmployeeProfiles.AddRange(
            new EmployeeProfile { UserId = 20, EmployeeCode = "STF-A", FullName = "Staff Alpha", EmploymentStatus = EmploymentStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 21, EmployeeCode = "STF-B", FullName = "Staff Beta", EmploymentStatus = EmploymentStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 22, EmployeeCode = "STF-C", FullName = "Staff Charlie", EmploymentStatus = EmploymentStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 30, EmployeeCode = "MGR-1", FullName = "Manager Fac1", EmploymentStatus = EmploymentStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 31, EmployeeCode = "MGR-2", FullName = "Manager Fac2", EmploymentStatus = EmploymentStatusConstants.Active, CreatedAt = now, UpdatedAt = now });

        var fac1 = new Facility { Id = 1, Code = "FAC-1", Name = "Facility 1", AddressLine = "1 St", City = "HCMC", Timezone = "Asia/Ho_Chi_Minh", Status = FacilityStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var fac2 = new Facility { Id = 2, Code = "FAC-2", Name = "Facility 2", AddressLine = "2 St", City = "HCMC", Timezone = "Asia/Ho_Chi_Minh", Status = FacilityStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        db.Facilities.AddRange(fac1, fac2);

        db.StaffFacilityAssignments.AddRange(
            new StaffFacilityAssignment { Id = 1, EmployeeId = 20, FacilityId = 1, AssignmentRole = StaffAssignmentRoles.FacilityStaff, StartsAt = now.AddDays(-10) },
            new StaffFacilityAssignment { Id = 2, EmployeeId = 21, FacilityId = 1, AssignmentRole = StaffAssignmentRoles.FacilityStaff, StartsAt = now.AddDays(-10) },
            new StaffFacilityAssignment { Id = 3, EmployeeId = 22, FacilityId = 2, AssignmentRole = StaffAssignmentRoles.FacilityStaff, StartsAt = now.AddDays(-10) },
            new StaffFacilityAssignment { Id = 4, EmployeeId = 30, FacilityId = 1, AssignmentRole = StaffAssignmentRoles.FacilityManager, StartsAt = now.AddDays(-10) },
            new StaffFacilityAssignment { Id = 5, EmployeeId = 31, FacilityId = 2, AssignmentRole = StaffAssignmentRoles.FacilityManager, StartsAt = now.AddDays(-10) });

        // Shift X (Day +2 Morning) assigned to Staff A; Shift Y (Day +3 Afternoon) assigned to Staff B (both >= 12h away)
        var shiftX = new StaffShift
        {
            Id = 100,
            FacilityId = 1,
            ShiftName = "Ca Sáng Ngày +2",
            StartsAt = now.AddHours(36),
            EndsAt = now.AddHours(44),
            Status = StaffShiftStatusConstants.Planned,
            CreatedBy = 30,
            CreatedAt = now
        };
        var shiftY = new StaffShift
        {
            Id = 101,
            FacilityId = 1,
            ShiftName = "Ca Chiều Ngày +3",
            StartsAt = now.AddHours(60),
            EndsAt = now.AddHours(68),
            Status = StaffShiftStatusConstants.Planned,
            CreatedBy = 30,
            CreatedAt = now
        };
        var shiftFac2 = new StaffShift
        {
            Id = 102,
            FacilityId = 2,
            ShiftName = "Ca Sáng Fac 2",
            StartsAt = now.AddHours(36),
            EndsAt = now.AddHours(44),
            Status = StaffShiftStatusConstants.Planned,
            CreatedBy = 31,
            CreatedAt = now
        };
        db.StaffShifts.AddRange(shiftX, shiftY, shiftFac2);

        db.ShiftAssignments.AddRange(
            new ShiftAssignment { ShiftId = 100, EmployeeId = 20, DutyRole = DutyRoleConstants.Staff, Status = ShiftAssignmentStatusConstants.Scheduled },
            new ShiftAssignment { ShiftId = 101, EmployeeId = 21, DutyRole = DutyRoleConstants.ShiftLead, Status = ShiftAssignmentStatusConstants.Scheduled },
            new ShiftAssignment { ShiftId = 102, EmployeeId = 22, DutyRole = DutyRoleConstants.Staff, Status = ShiftAssignmentStatusConstants.Scheduled });

        await db.SaveChangesAsync();
        return (staffA, staffB, staffC, mgr1, mgr2, shiftX, shiftY, shiftFac2, now);
    }

    [Fact]
    public async Task FullSwapLifecycle_PeerAcceptThenManagerApprove_SwapsAssignmentsAtomically()
    {
        await using var db = CreateDbContext();
        var (staffA, staffB, _, mgr1, _, shiftX, shiftY, _, _) = await SeedScenarioAsync(db);
        var staffService = CreateStaffService(db);
        var managerService = CreateManagerService(db);

        // 1. Staff A requests 1-1 swap (Shift X <-> Shift Y with Staff B)
        var created = await staffService.CreateShiftSwapRequestAsync(
            staffA.Id,
            new CreateShiftSwapRequest(shiftX.Id, shiftY.Id, staffB.Id, "Có việc gia đình buổi sáng"));

        Assert.Equal(ShiftSwapStatusConstants.PendingPeer, created.Status);
        Assert.Equal(1, created.FacilityId);

        // Assignments are NOT changed yet
        Assert.True(await db.ShiftAssignments.AnyAsync(a => a.ShiftId == shiftX.Id && a.EmployeeId == staffA.Id));
        Assert.True(await db.ShiftAssignments.AnyAsync(a => a.ShiftId == shiftY.Id && a.EmployeeId == staffB.Id));

        // 2. Staff B accepts -> peer_accepted (still NOT swapped until Manager approves!)
        var accepted = await staffService.RespondShiftSwapRequestAsync(
            staffB.Id,
            created.Id,
            new RespondShiftSwapRequest(Accept: true, Note: "Đồng ý đổi ngang"));

        Assert.Equal(ShiftSwapStatusConstants.PeerAccepted, accepted.Status);
        Assert.NotNull(accepted.PeerRespondedAt);
        Assert.True(await db.ShiftAssignments.AnyAsync(a => a.ShiftId == shiftX.Id && a.EmployeeId == staffA.Id));
        Assert.True(await db.ShiftAssignments.AnyAsync(a => a.ShiftId == shiftY.Id && a.EmployeeId == staffB.Id));

        // 3. Manager of Facility 1 approves -> atomic swap executes
        var approved = await managerService.DecideShiftSwapRequestAsync(
            created.Id,
            new ManagerDecideShiftSwapRequest(ApprovalDecisionConstants.Approved, "Đã duyệt lịch đổi ca"),
            mgr1.Id,
            isSystemAdmin: false);

        Assert.Equal(ShiftSwapStatusConstants.ManagerApproved, approved.Status);
        Assert.Equal(mgr1.Id, approved.ManagerReviewedBy);
        Assert.NotNull(approved.ManagerReviewedAt);

        // Old assignments removed, swapped assignments created with each shift's duty role preserved
        Assert.False(await db.ShiftAssignments.AnyAsync(a => a.ShiftId == shiftX.Id && a.EmployeeId == staffA.Id));
        Assert.False(await db.ShiftAssignments.AnyAsync(a => a.ShiftId == shiftY.Id && a.EmployeeId == staffB.Id));

        var newShiftXAssignment = await db.ShiftAssignments.SingleAsync(a => a.ShiftId == shiftX.Id && a.EmployeeId == staffB.Id);
        var newShiftYAssignment = await db.ShiftAssignments.SingleAsync(a => a.ShiftId == shiftY.Id && a.EmployeeId == staffA.Id);
        Assert.Equal(ShiftAssignmentStatusConstants.Scheduled, newShiftXAssignment.Status);
        Assert.Equal(DutyRoleConstants.Staff, newShiftXAssignment.DutyRole);
        Assert.Equal(ShiftAssignmentStatusConstants.Scheduled, newShiftYAssignment.Status);
        Assert.Equal(DutyRoleConstants.ShiftLead, newShiftYAssignment.DutyRole);

        // Audit log recorded
        Assert.True(await db.AuditLogs.AnyAsync(l => l.EntityType == AuditEntityTypeConstants.ShiftSwapRequest && l.EntityId == created.Id.ToString()));
    }

    [Fact]
    public async Task PeerReject_And_Cancel_And_ManagerReject_DoNotModifyAssignments()
    {
        await using var db = CreateDbContext();
        var (staffA, staffB, _, mgr1, _, shiftX, shiftY, _, _) = await SeedScenarioAsync(db);
        var staffService = CreateStaffService(db);
        var managerService = CreateManagerService(db);

        // Case 1: Peer rejects
        var swap1 = await staffService.CreateShiftSwapRequestAsync(
            staffA.Id, new CreateShiftSwapRequest(shiftX.Id, shiftY.Id, staffB.Id, "Swap 1"));
        var peerRejected = await staffService.RespondShiftSwapRequestAsync(
            staffB.Id, swap1.Id, new RespondShiftSwapRequest(Accept: false, Note: "Bận ca sáng"));
        Assert.Equal(ShiftSwapStatusConstants.PeerRejected, peerRejected.Status);

        // Case 2: Requester cancels after peer accepted
        var swap2 = await staffService.CreateShiftSwapRequestAsync(
            staffA.Id, new CreateShiftSwapRequest(shiftX.Id, shiftY.Id, staffB.Id, "Swap 2"));
        await staffService.RespondShiftSwapRequestAsync(
            staffB.Id, swap2.Id, new RespondShiftSwapRequest(Accept: true));
        var cancelled = await staffService.CancelShiftSwapRequestAsync(staffA.Id, swap2.Id);
        Assert.Equal(ShiftSwapStatusConstants.Cancelled, cancelled.Status);

        // Case 3: Manager rejects after peer accepted
        var swap3 = await staffService.CreateShiftSwapRequestAsync(
            staffA.Id, new CreateShiftSwapRequest(shiftX.Id, shiftY.Id, staffB.Id, "Swap 3"));
        await staffService.RespondShiftSwapRequestAsync(
            staffB.Id, swap3.Id, new RespondShiftSwapRequest(Accept: true));
        var mgrRejected = await managerService.DecideShiftSwapRequestAsync(
            swap3.Id, new ManagerDecideShiftSwapRequest(ApprovalDecisionConstants.Rejected, "Thiếu nhân sự ca sáng"), mgr1.Id, false);
        Assert.Equal(ShiftSwapStatusConstants.ManagerRejected, mgrRejected.Status);

        // Original assignments completely unchanged
        Assert.True(await db.ShiftAssignments.AnyAsync(a => a.ShiftId == shiftX.Id && a.EmployeeId == staffA.Id));
        Assert.True(await db.ShiftAssignments.AnyAsync(a => a.ShiftId == shiftY.Id && a.EmployeeId == staffB.Id));
        Assert.False(await db.ShiftAssignments.AnyAsync(a => a.ShiftId == shiftX.Id && a.EmployeeId == staffB.Id));
        Assert.False(await db.ShiftAssignments.AnyAsync(a => a.ShiftId == shiftY.Id && a.EmployeeId == staffA.Id));
    }

    [Fact]
    public async Task ManagerApprove_WithoutPeerAcceptance_ThrowsPeerApprovalRequired()
    {
        await using var db = CreateDbContext();
        var (staffA, staffB, _, mgr1, _, shiftX, shiftY, _, _) = await SeedScenarioAsync(db);
        var staffService = CreateStaffService(db);
        var managerService = CreateManagerService(db);

        var swap = await staffService.CreateShiftSwapRequestAsync(
            staffA.Id, new CreateShiftSwapRequest(shiftX.Id, shiftY.Id, staffB.Id, "Waiting for peer"));

        var ex = await Assert.ThrowsAsync<AppConflictException>(() =>
            managerService.DecideShiftSwapRequestAsync(
                swap.Id,
                new ManagerDecideShiftSwapRequest(ApprovalDecisionConstants.Approved),
                mgr1.Id,
                isSystemAdmin: false));

        Assert.Equal(ShiftSwapErrors.PeerApprovalRequired.Code, ex.Error.Code);
        Assert.True(await db.ShiftAssignments.AnyAsync(a => a.ShiftId == shiftX.Id && a.EmployeeId == staffA.Id));
        Assert.True(await db.ShiftAssignments.AnyAsync(a => a.ShiftId == shiftY.Id && a.EmployeeId == staffB.Id));
    }

    [Fact]
    public async Task CreateShiftSwap_Violating12HourCutoffOnEitherShift_ThrowsCutoffDeadlinePassed()
    {
        await using var db = CreateDbContext();
        var (staffA, staffB, _, _, _, shiftX, shiftY, _, now) = await SeedScenarioAsync(db);
        var staffService = CreateStaffService(db, cutoffHours: 12);

        // Requester shift starts in 11 hours (< 12h cutoff)
        var nearShiftA = new StaffShift
        {
            Id = 200,
            FacilityId = 1,
            ShiftName = "Ca Sát Giờ A",
            StartsAt = now.AddHours(11),
            EndsAt = now.AddHours(19),
            Status = StaffShiftStatusConstants.Planned,
            CreatedBy = 30,
            CreatedAt = now
        };
        // Target shift starts in 6 hours (< 12h cutoff)
        var nearShiftB = new StaffShift
        {
            Id = 201,
            FacilityId = 1,
            ShiftName = "Ca Sát Giờ B",
            StartsAt = now.AddHours(6),
            EndsAt = now.AddHours(14),
            Status = StaffShiftStatusConstants.Planned,
            CreatedBy = 30,
            CreatedAt = now
        };
        db.StaffShifts.AddRange(nearShiftA, nearShiftB);
        db.ShiftAssignments.AddRange(
            new ShiftAssignment { ShiftId = 200, EmployeeId = staffA.Id, DutyRole = DutyRoleConstants.Staff, Status = ShiftAssignmentStatusConstants.Scheduled },
            new ShiftAssignment { ShiftId = 201, EmployeeId = staffB.Id, DutyRole = DutyRoleConstants.Staff, Status = ShiftAssignmentStatusConstants.Scheduled });
        await db.SaveChangesAsync();

        var exNearRequester = await Assert.ThrowsAsync<AppValidationException>(() =>
            staffService.CreateShiftSwapRequestAsync(staffA.Id, new CreateShiftSwapRequest(nearShiftA.Id, shiftY.Id, staffB.Id)));
        Assert.Equal(ShiftSwapErrors.CutoffDeadlinePassed.Code, exNearRequester.Error.Code);

        var exNearTarget = await Assert.ThrowsAsync<AppValidationException>(() =>
            staffService.CreateShiftSwapRequestAsync(staffA.Id, new CreateShiftSwapRequest(shiftX.Id, nearShiftB.Id, staffB.Id)));
        Assert.Equal(ShiftSwapErrors.CutoffDeadlinePassed.Code, exNearTarget.Error.Code);
        Assert.Contains("12 hours", exNearTarget.Message);
    }

    [Fact]
    public async Task ShiftSwapCutoff_ConfigurableViaIOptions_EnforcesNonDefaultCutoffAndDynamicMessage()
    {
        // Verify IConfiguration -> IOptions<ShiftSwapSettings> binding
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{ShiftSwapSettings.SectionName}:CutoffHours"] = "24"
            })
            .Build();
        var services = new ServiceCollection();
        services.Configure<ShiftSwapSettings>(config.GetSection(ShiftSwapSettings.SectionName));
        using var sp = services.BuildServiceProvider();
        var boundSettings = sp.GetRequiredService<IOptions<ShiftSwapSettings>>().Value;
        Assert.Equal(24, boundSettings.CutoffHours);

        await using var db = CreateDbContext();
        var (staffA, staffB, _, _, _, _, shiftY, _, now) = await SeedScenarioAsync(db);
        var staffService = CreateStaffService(db, cutoffHours: boundSettings.CutoffHours);

        // Shift starting in 20h would pass default 12h, but MUST fail under configured 24h cutoff with dynamic message
        var shiftIn20Hours = new StaffShift
        {
            Id = 250,
            FacilityId = 1,
            ShiftName = "Ca 20h Tới",
            StartsAt = now.AddHours(20),
            EndsAt = now.AddHours(28),
            Status = StaffShiftStatusConstants.Planned,
            CreatedBy = 30,
            CreatedAt = now
        };
        db.StaffShifts.Add(shiftIn20Hours);
        db.ShiftAssignments.Add(new ShiftAssignment
        {
            ShiftId = 250,
            EmployeeId = staffA.Id,
            DutyRole = DutyRoleConstants.Staff,
            Status = ShiftAssignmentStatusConstants.Scheduled
        });
        await db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<AppValidationException>(() =>
            staffService.CreateShiftSwapRequestAsync(staffA.Id, new CreateShiftSwapRequest(shiftIn20Hours.Id, shiftY.Id, staffB.Id)));
        Assert.Equal(ShiftSwapErrors.CutoffDeadlinePassedCode, ex.Error.Code);
        Assert.Contains("24 hours", ex.Message);
        Assert.DoesNotContain("12 hours", ex.Message);
    }

    [Fact]
    public async Task CreateShiftSwap_DifferentFacilities_Or_NonScheduledAssignment_ThrowsError()
    {
        await using var db = CreateDbContext();
        var (staffA, staffB, staffC, mgr1, _, shiftX, shiftY, shiftFac2, _) = await SeedScenarioAsync(db);
        var staffService = CreateStaffService(db);
        var managerService = CreateManagerService(db);

        // Cross-facility swap rejected
        var diffFacEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            staffService.CreateShiftSwapRequestAsync(staffA.Id, new CreateShiftSwapRequest(shiftX.Id, shiftFac2.Id, staffC.Id)));
        Assert.Equal(ShiftSwapErrors.DifferentFacilityNotAllowed.Code, diffFacEx.Error.Code);

        // Non-scheduled assignment rejected on create
        var assignX = await db.ShiftAssignments.FirstAsync(a => a.ShiftId == shiftX.Id && a.EmployeeId == staffA.Id);
        assignX.Status = ShiftAssignmentStatusConstants.CheckedIn;
        await db.SaveChangesAsync();

        var notSchedCreateEx = await Assert.ThrowsAsync<AppConflictException>(() =>
            staffService.CreateShiftSwapRequestAsync(staffA.Id, new CreateShiftSwapRequest(shiftX.Id, shiftY.Id, staffB.Id)));
        Assert.Equal(ShiftSwapErrors.AssignmentNotScheduled.Code, notSchedCreateEx.Error.Code);

        // Restore scheduled -> create -> peer accept -> target assignment becomes absent -> Manager approve rejected
        assignX.Status = ShiftAssignmentStatusConstants.Scheduled;
        await db.SaveChangesAsync();

        var swap = await staffService.CreateShiftSwapRequestAsync(staffA.Id, new CreateShiftSwapRequest(shiftX.Id, shiftY.Id, staffB.Id));
        await staffService.RespondShiftSwapRequestAsync(staffB.Id, swap.Id, new RespondShiftSwapRequest(Accept: true));

        var assignY = await db.ShiftAssignments.FirstAsync(a => a.ShiftId == shiftY.Id && a.EmployeeId == staffB.Id);
        assignY.Status = ShiftAssignmentStatusConstants.Absent;
        await db.SaveChangesAsync();

        var notSchedApproveEx = await Assert.ThrowsAsync<AppConflictException>(() =>
            managerService.DecideShiftSwapRequestAsync(swap.Id, new ManagerDecideShiftSwapRequest(ApprovalDecisionConstants.Approved), mgr1.Id, false));
        Assert.Equal(ShiftSwapErrors.AssignmentNotScheduled.Code, notSchedApproveEx.Error.Code);
    }

    [Fact]
    public async Task TwoWayOverlapCheck_BlocksBothDirections_OnCreateAndOnManagerApprove()
    {
        await using var db = CreateDbContext();
        var (staffA, staffB, _, mgr1, _, shiftX, shiftY, _, now) = await SeedScenarioAsync(db);
        var staffService = CreateStaffService(db);
        var managerService = CreateManagerService(db);

        // Direction 1 on Create: Staff A already has another shift overlapping Shift Y (60..68h)
        var overlapForA = new StaffShift
        {
            Id = 300,
            FacilityId = 1,
            ShiftName = "Ca Trùng Của A",
            StartsAt = now.AddHours(62),
            EndsAt = now.AddHours(70),
            Status = StaffShiftStatusConstants.Planned,
            CreatedBy = 30,
            CreatedAt = now
        };
        db.StaffShifts.Add(overlapForA);
        var assignOverlapA = new ShiftAssignment
        {
            ShiftId = 300,
            EmployeeId = staffA.Id,
            DutyRole = DutyRoleConstants.Staff,
            Status = ShiftAssignmentStatusConstants.Scheduled
        };
        db.ShiftAssignments.Add(assignOverlapA);
        await db.SaveChangesAsync();

        var exDir1 = await Assert.ThrowsAsync<AppConflictException>(() =>
            staffService.CreateShiftSwapRequestAsync(staffA.Id, new CreateShiftSwapRequest(shiftX.Id, shiftY.Id, staffB.Id)));
        Assert.Equal(ManagerErrors.OverlappingShiftAssignment.Code, exDir1.Error.Code);

        // Remove A's conflict -> create & peer accept succeed
        db.ShiftAssignments.Remove(assignOverlapA);
        await db.SaveChangesAsync();

        var swap = await staffService.CreateShiftSwapRequestAsync(staffA.Id, new CreateShiftSwapRequest(shiftX.Id, shiftY.Id, staffB.Id));
        await staffService.RespondShiftSwapRequestAsync(staffB.Id, swap.Id, new RespondShiftSwapRequest(Accept: true));

        // Direction 2 added BEFORE Manager approves: Staff B gets assigned another shift overlapping Shift X (36..44h)
        var overlapForB = new StaffShift
        {
            Id = 301,
            FacilityId = 1,
            ShiftName = "Ca Trùng Của B",
            StartsAt = now.AddHours(40),
            EndsAt = now.AddHours(48),
            Status = StaffShiftStatusConstants.Planned,
            CreatedBy = 30,
            CreatedAt = now
        };
        db.StaffShifts.Add(overlapForB);
        db.ShiftAssignments.Add(new ShiftAssignment
        {
            ShiftId = 301,
            EmployeeId = staffB.Id,
            DutyRole = DutyRoleConstants.Staff,
            Status = ShiftAssignmentStatusConstants.Scheduled
        });
        await db.SaveChangesAsync();

        var exDir2 = await Assert.ThrowsAsync<AppConflictException>(() =>
            managerService.DecideShiftSwapRequestAsync(swap.Id, new ManagerDecideShiftSwapRequest(ApprovalDecisionConstants.Approved), mgr1.Id, false));
        Assert.Equal(ManagerErrors.OverlappingShiftAssignment.Code, exDir2.Error.Code);

        // Assignments remain untouched
        Assert.True(await db.ShiftAssignments.AnyAsync(a => a.ShiftId == shiftX.Id && a.EmployeeId == staffA.Id));
        Assert.True(await db.ShiftAssignments.AnyAsync(a => a.ShiftId == shiftY.Id && a.EmployeeId == staffB.Id));
    }

    [Fact]
    public async Task AuthorizationAndScope_EnforcesPeerRequesterManagerFacilityAndControllerRoles()
    {
        await using var db = CreateDbContext();
        var (staffA, staffB, staffC, _, mgr2, shiftX, shiftY, _, _) = await SeedScenarioAsync(db);
        var staffService = CreateStaffService(db);
        var managerService = CreateManagerService(db);

        var swap = await staffService.CreateShiftSwapRequestAsync(
            staffA.Id, new CreateShiftSwapRequest(shiftX.Id, shiftY.Id, staffB.Id));

        // Requester A cannot self-accept as peer
        var selfRespondEx = await Assert.ThrowsAsync<AppForbiddenException>(() =>
            staffService.RespondShiftSwapRequestAsync(staffA.Id, swap.Id, new RespondShiftSwapRequest(Accept: true)));
        Assert.Equal(ShiftSwapErrors.NotTargetEmployee.Code, selfRespondEx.Error.Code);

        // Unrelated staff C cannot respond or cancel
        await Assert.ThrowsAsync<AppForbiddenException>(() =>
            staffService.RespondShiftSwapRequestAsync(staffC.Id, swap.Id, new RespondShiftSwapRequest(Accept: true)));
        await Assert.ThrowsAsync<AppForbiddenException>(() =>
            staffService.CancelShiftSwapRequestAsync(staffB.Id, swap.Id));

        await staffService.RespondShiftSwapRequestAsync(staffB.Id, swap.Id, new RespondShiftSwapRequest(Accept: true));

        // Manager of Facility 2 cannot view or decide Facility 1's swap
        var wrongMgrGetEx = await Assert.ThrowsAsync<AppForbiddenException>(() =>
            managerService.GetShiftSwapRequestsAsync(1, null, mgr2.Id, isSystemAdmin: false));
        Assert.Equal(ManagerErrors.NotAssignedToFacility.Code, wrongMgrGetEx.Error.Code);

        var wrongMgrDecideEx = await Assert.ThrowsAsync<AppForbiddenException>(() =>
            managerService.DecideShiftSwapRequestAsync(swap.Id, new ManagerDecideShiftSwapRequest(ApprovalDecisionConstants.Approved), mgr2.Id, isSystemAdmin: false));
        Assert.Equal(ManagerErrors.NotAssignedToFacility.Code, wrongMgrDecideEx.Error.Code);

        // Verify controller role attributes
        var staffAuth = typeof(StaffController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(staffAuth);
        Assert.Equal(RoleConstants.StaffOrManager, staffAuth!.Roles);

        var mgrAuth = typeof(ManagerController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(mgrAuth);
        Assert.Equal(RoleConstants.FacilityManagerOnly, mgrAuth!.Roles);
    }

    [Fact]
    public async Task ManagerApprove_WhenDatabaseSaveFails_RollsBackAtomicallyWithNoHalfSwap()
    {
        await using var db = CreateFailingDbContext();
        var (staffA, staffB, _, mgr1, _, shiftX, shiftY, _, _) = await SeedScenarioAsync(db);
        var staffService = CreateStaffService(db);
        var managerService = CreateManagerService(db);

        var swap = await staffService.CreateShiftSwapRequestAsync(
            staffA.Id, new CreateShiftSwapRequest(shiftX.Id, shiftY.Id, staffB.Id, "Rollback test"));
        await staffService.RespondShiftSwapRequestAsync(
            staffB.Id, swap.Id, new RespondShiftSwapRequest(Accept: true));

        // Inject DB failure on the atomic swap SaveChangesAsync
        db.FailNextSave = true;

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            managerService.DecideShiftSwapRequestAsync(
                swap.Id,
                new ManagerDecideShiftSwapRequest(ApprovalDecisionConstants.Approved),
                mgr1.Id,
                isSystemAdmin: false));

        // Verify zero partial/one-sided mutation occurred
        var assignments = await db.ShiftAssignments.AsNoTracking()
            .Where(a => a.ShiftId == shiftX.Id || a.ShiftId == shiftY.Id)
            .ToListAsync();
        Assert.Equal(2, assignments.Count);
        Assert.Contains(assignments, a => a.ShiftId == shiftX.Id && a.EmployeeId == staffA.Id);
        Assert.Contains(assignments, a => a.ShiftId == shiftY.Id && a.EmployeeId == staffB.Id);
        Assert.DoesNotContain(assignments, a => a.ShiftId == shiftX.Id && a.EmployeeId == staffB.Id);
        Assert.DoesNotContain(assignments, a => a.ShiftId == shiftY.Id && a.EmployeeId == staffA.Id);

        var persistedSwap = await db.ShiftSwapRequests.AsNoTracking().FirstAsync(s => s.Id == swap.Id);
        Assert.Equal(ShiftSwapStatusConstants.PeerAccepted, persistedSwap.Status);
        Assert.Null(persistedSwap.ManagerReviewedBy);
    }

    [Fact]
    public async Task GetShiftSwapCandidates_FiltersSameFacilitySameDayAndEligibility()
    {
        await using var db = CreateDbContext();
        var (staffA, staffB, _, mgr1, _, shiftX, shiftY, _, now) = await SeedScenarioAsync(db);

        // Add Staff D in same facility 1 with a shift on the SAME UTC day as shiftX (non-overlapping)
        var staffD = new User { Id = 23, Email = "staffD@g5.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        db.Users.Add(staffD);
        db.EmployeeProfiles.Add(new EmployeeProfile { UserId = 23, EmployeeCode = "STF-D", FullName = "Staff Delta", EmploymentStatus = EmploymentStatusConstants.Active, CreatedAt = now, UpdatedAt = now });
        db.StaffFacilityAssignments.Add(new StaffFacilityAssignment { Id = 6, EmployeeId = 23, FacilityId = 1, AssignmentRole = StaffAssignmentRoles.FacilityStaff, StartsAt = now.AddDays(-10) });

        // Place shiftX on UTC day +2 (06:00-14:00), sameDayShift on same UTC day +2 (14:00-22:00), and shiftY on UTC day +4 (different day)
        var targetDay = new DateTimeOffset(now.UtcDateTime.Date.AddDays(2), TimeSpan.Zero);
        var shiftXTracked = await db.StaffShifts.FirstAsync(s => s.Id == shiftX.Id);
        shiftXTracked.StartsAt = targetDay.AddHours(6);
        shiftXTracked.EndsAt = targetDay.AddHours(14);

        var shiftYTracked = await db.StaffShifts.FirstAsync(s => s.Id == shiftY.Id);
        shiftYTracked.StartsAt = targetDay.AddDays(2).AddHours(14);
        shiftYTracked.EndsAt = targetDay.AddDays(2).AddHours(22);

        var sameDayShift = new StaffShift
        {
            Id = 200,
            FacilityId = 1,
            ShiftName = "Ca Chiều Cùng Ngày",
            StartsAt = shiftXTracked.StartsAt.AddHours(8),
            EndsAt = shiftXTracked.StartsAt.AddHours(16),
            Status = StaffShiftStatusConstants.Planned,
            CreatedBy = mgr1.Id,
            CreatedAt = now
        };
        db.StaffShifts.Add(sameDayShift);
        db.ShiftAssignments.Add(new ShiftAssignment
        {
            ShiftId = sameDayShift.Id,
            EmployeeId = staffD.Id,
            DutyRole = DutyRoleConstants.Staff,
            Status = ShiftAssignmentStatusConstants.Scheduled
        });
        await db.SaveChangesAsync();

        var staffService = CreateStaffService(db);

        // sameDayOnly = true -> returns ONLY Staff D's same-day shift (excludes Staff B on another day & Staff C in Facility 2)
        var sameDayCandidates = await staffService.GetShiftSwapCandidatesAsync(staffA.Id, shiftX.Id, sameDayOnly: true);
        var only = Assert.Single(sameDayCandidates);
        Assert.Equal(staffD.Id, only.EmployeeId);
        Assert.Equal("STF-D", only.EmployeeCode);
        Assert.Equal("Staff Delta", only.EmployeeName);
        Assert.Equal(sameDayShift.Id, only.ShiftId);

        // sameDayOnly = false -> returns both Staff D (same day) and Staff B (other day), still excluding Facility 2
        var expandedCandidates = await staffService.GetShiftSwapCandidatesAsync(staffA.Id, shiftX.Id, sameDayOnly: false);
        Assert.Equal(2, expandedCandidates.Count);
        Assert.Contains(expandedCandidates, c => c.EmployeeId == staffD.Id && c.ShiftId == sameDayShift.Id);
        Assert.Contains(expandedCandidates, c => c.EmployeeId == staffB.Id && c.ShiftId == shiftY.Id);
        Assert.DoesNotContain(expandedCandidates, c => c.EmployeeId == staffA.Id || c.ShiftId == 102);
    }
}
