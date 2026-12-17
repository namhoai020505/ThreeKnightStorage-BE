using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using Moq;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Operations;
using ThreeKnightStorage.Controllers;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Enums;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;
using Xunit;

namespace ThreeKnightStorage.Tests;

public sealed class FacilityRateChangeApprovalTests
{
    private static ThreeKnightStorageDbContext CreateInMemoryDb() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase($"RateChangeApproval_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static async Task<(ThreeKnightStorageDbContext Db, BusinessOperationsService Service, NotificationService NotifService)>
        CreateSeededContextAsync(RateChangePolicySettings? policySettings = null)
    {
        var db = CreateInMemoryDb();
        var now = DateTimeOffset.UtcNow;

        db.Roles.AddRange(
            new Role { Id = 1, Code = RoleConstants.Customer, DisplayName = "Customer" },
            new Role { Id = 2, Code = RoleConstants.FacilityStaff, DisplayName = "Staff" },
            new Role { Id = 3, Code = RoleConstants.FacilityManager, DisplayName = "Manager" },
            new Role { Id = 4, Code = RoleConstants.SystemAdministrator, DisplayName = "Admin" },
            new Role { Id = 5, Code = RoleConstants.BusinessOperationsManager, DisplayName = "Operations" });

        db.Users.AddRange(
            new User { Id = 1, Email = "ops@test.local", PasswordHash = "x", Status = UserStatus.Active.ToDbValue(), CreatedAt = now, UpdatedAt = now },
            new User { Id = 2, Email = "ops2@test.local", PasswordHash = "x", Status = UserStatus.Active.ToDbValue(), CreatedAt = now, UpdatedAt = now },
            new User { Id = 10, Email = "mgr.hcm@test.local", PasswordHash = "x", Status = UserStatus.Active.ToDbValue(), CreatedAt = now, UpdatedAt = now },
            new User { Id = 11, Email = "mgr.hn@test.local", PasswordHash = "x", Status = UserStatus.Active.ToDbValue(), CreatedAt = now, UpdatedAt = now });

        db.EmployeeProfiles.AddRange(
            new EmployeeProfile { UserId = 1, EmployeeCode = "OPS-01", FullName = "Nguyễn Văn Vận Hành", HireDate = new DateOnly(2025, 1, 1), EmploymentStatus = "active", CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 10, EmployeeCode = "MGR-HCM", FullName = "Trần Quản Lý HCM", HireDate = new DateOnly(2025, 1, 1), EmploymentStatus = "active", CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 11, EmployeeCode = "MGR-HN", FullName = "Lê Quản Lý HN", HireDate = new DateOnly(2025, 1, 1), EmploymentStatus = "active", CreatedAt = now, UpdatedAt = now });

        db.UserRoles.AddRange(
            new UserRole { UserId = 1, RoleId = 5, GrantedAt = now },
            new UserRole { UserId = 2, RoleId = 5, GrantedAt = now },
            new UserRole { UserId = 10, RoleId = 3, GrantedAt = now },
            new UserRole { UserId = 11, RoleId = 3, GrantedAt = now });

        db.Facilities.AddRange(
            new Facility { Id = 1, Code = "HCM-TD", Name = "Kho Thủ Đức", AddressLine = "123 Võ Văn Ngân", City = "HCM", Status = FacilityStatusConstants.Active, Timezone = TimezoneConstants.DefaultVietnam, CreatedAt = now, UpdatedAt = now },
            new Facility { Id = 2, Code = "HN-CG", Name = "Kho Cầu Giấy", AddressLine = "88 Cầu Giấy", City = "HN", Status = FacilityStatusConstants.Active, Timezone = TimezoneConstants.DefaultVietnam, CreatedAt = now, UpdatedAt = now });

        db.StaffFacilityAssignments.AddRange(
            new StaffFacilityAssignment { Id = 1, EmployeeId = 10, FacilityId = 1, AssignmentRole = StaffAssignmentRoles.FacilityManager, StartsAt = now.AddDays(-30) },
            new StaffFacilityAssignment { Id = 2, EmployeeId = 11, FacilityId = 2, AssignmentRole = StaffAssignmentRoles.FacilityManager, StartsAt = now.AddDays(-30) });

        db.UnitTypes.AddRange(
            new UnitType { Id = 1, Code = "S-DRY", Name = "Small Dry 3m2", WidthM = 1.5m, LengthM = 2m, HeightM = 2.5m, AreaM2 = 3m, VolumeM3 = 7.5m, IsActive = true, CreatedAt = now, UpdatedAt = now },
            new UnitType { Id = 2, Code = "M-COLD", Name = "Medium Cold 6m2", WidthM = 2m, LengthM = 3m, HeightM = 2.5m, AreaM2 = 6m, VolumeM3 = 15m, IsActive = true, CreatedAt = now, UpdatedAt = now });

        db.FacilityRates.Add(new FacilityRate
        {
            Id = 100,
            FacilityId = 1,
            UnitTypeId = 1,
            MonthlyRate = 900_000m,
            DepositAmount = 900_000m,
            BookingFee = 50_000m,
            ValidFrom = new DateOnly(2026, 1, 1),
            ValidTo = null,
            CreatedBy = 1,
            CreatedAt = now
        });

        await db.SaveChangesAsync();

        var notifSettings = Options.Create(new NotificationSettings());
        var notifService = new NotificationService(db, notifSettings, Mock.Of<IRealtimeNotifier>());
        var opsService = new BusinessOperationsService(
            db,
            notifService,
            notifSettings,
            Options.Create(new RentalSettings()),
            Options.Create(policySettings ?? new RateChangePolicySettings()));

        return (db, opsService, notifService);
    }

    [Fact]
    public void OperationsController_HasNoPriceRangesRoutes_AndDirectRateWritesAreOperationsOnly()
    {
        var methods = typeof(OperationsController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        var priceRangeAttributes = methods
            .SelectMany(m => m.GetCustomAttributes<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>())
            .Where(attr => attr.Template?.Contains("price-ranges", StringComparison.OrdinalIgnoreCase) == true)
            .ToList();
        Assert.Empty(priceRangeAttributes);

        var upsertRateAuth = typeof(OperationsController).GetMethod(nameof(OperationsController.UpsertRate))!
            .GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>();
        Assert.NotNull(upsertRateAuth);
        Assert.Equal(RoleConstants.OperationsOnly, upsertRateAuth!.Roles);

        var bulkSyncAuth = typeof(OperationsController).GetMethod(nameof(OperationsController.BulkUpsertRates))!
            .GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>();
        Assert.NotNull(bulkSyncAuth);
        Assert.Equal(RoleConstants.OperationsOnly, bulkSyncAuth!.Roles);
    }

    [Fact]
    public async Task PriceRangeServiceMethods_ThrowPriceRangeDecommissionedForbidden()
    {
        var (db, service, _) = await CreateSeededContextAsync();
        await using var _ = db;

        var getEx = await Assert.ThrowsAsync<AppForbiddenException>(() =>
            service.GetPriceRangesAsync(new OperationsPriceRangeQueryParameters()));
        Assert.Equal(OperationsErrors.PriceRangeDecommissioned.Code, getEx.Error.Code);

        var upsertEx = await Assert.ThrowsAsync<AppForbiddenException>(() =>
            service.UpsertPriceRangeAsync(new OperationsUpsertPriceRangeRequest
            {
                UnitTypeId = 1,
                MinMonthlyRate = 500_000m,
                MaxMonthlyRate = 1_500_000m,
                ValidFrom = new DateOnly(2026, 6, 1)
            }, actorUserId: 1));
        Assert.Equal(OperationsErrors.PriceRangeDecommissioned.Code, upsertEx.Error.Code);
    }

    [Fact]
    public async Task CreateRateChangeRequest_ValidatesReasonDuplicatePendingAndNoOpChanges()
    {
        var (db, service, _) = await CreateSeededContextAsync();
        await using var _ = db;

        // 1. Too short reason -> 422 Validation
        var shortReasonEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.CreateRateChangeRequestAsync(new CreateRateChangeRequestDto
            {
                FacilityId = 1,
                UnitTypeId = 1,
                ProposedMonthlyRate = 1_050_000m,
                ProposedDepositAmount = 1_050_000m,
                ProposedBookingFee = 50_000m,
                ValidFrom = new DateOnly(2026, 7, 1),
                Reason = "tăng giá"
            }, actorUserId: 10));
        Assert.Equal("Operations.RateChangeReasonRequired", shortReasonEx.Error.Code);

        // 2. Identical to current active rate (no modification) -> 422 Validation
        var noOpEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.CreateRateChangeRequestAsync(new CreateRateChangeRequestDto
            {
                FacilityId = 1,
                UnitTypeId = 1,
                TargetRateId = 100,
                ProposedMonthlyRate = 900_000m,
                ProposedDepositAmount = 900_000m,
                ProposedBookingFee = 50_000m,
                ValidFrom = new DateOnly(2026, 1, 1),
                ValidTo = null,
                Reason = "Lý do đủ dài nhưng không hề thay đổi mức giá hay ngày hiệu lực."
            }, actorUserId: 10));
        Assert.Equal(OperationsErrors.RateChangeNoModification.Code, noOpEx.Error.Code);

        // 3. Valid proposal -> created as pending, snapshots current rate, notifies Operations Managers
        var created = await service.CreateRateChangeRequestAsync(new CreateRateChangeRequestDto
        {
            FacilityId = 1,
            UnitTypeId = 1,
            ProposedMonthlyRate = 1_080_000m,
            ProposedDepositAmount = 1_080_000m,
            ProposedBookingFee = 60_000m,
            ValidFrom = new DateOnly(2026, 7, 1),
            Reason = "Tỷ lệ lấp đầy kho Thủ Đức đạt 94% trong 2 tháng liên tiếp, giá điện và chi phí mặt bằng tăng 12%."
        }, actorUserId: 10);

        Assert.Equal(RateChangeRequestConstants.Pending, created.Status);
        Assert.Equal(100L, created.TargetRateId);
        Assert.Equal(900_000m, created.CurrentMonthlyRate);
        Assert.Equal(180_000m, created.MonthlyRateDelta);
        Assert.Equal(20m, created.MonthlyRateDeltaPercent);
        Assert.Equal("Trần Quản Lý HCM", created.RequestedByName);

        var opsNotifs = await db.Notifications
            .Where(n => n.TemplateCode == NotificationTemplateCodes.RateChangeRequestSubmitted)
            .ToListAsync();
        Assert.Equal([1L, 2L], opsNotifs.Select(n => n.UserId).OrderBy(x => x).ToArray());

        // 4. Duplicate pending request for same (FacilityId, UnitTypeId) -> 409 Conflict
        var dupEx = await Assert.ThrowsAsync<AppConflictException>(() =>
            service.CreateRateChangeRequestAsync(new CreateRateChangeRequestDto
            {
                FacilityId = 1,
                UnitTypeId = 1,
                ProposedMonthlyRate = 1_100_000m,
                ProposedBookingFee = 60_000m,
                ValidFrom = new DateOnly(2026, 8, 1),
                Reason = "Gửi đề xuất thứ hai trong khi đề xuất đầu tiên vẫn đang chờ duyệt."
            }, actorUserId: 10));
        Assert.Equal(OperationsErrors.PendingRateChangeRequestExists.Code, dupEx.Error.Code);
    }

    [Fact]
    public async Task ApproveRateChangeRequest_AutoClosesPriorInUseOpenEndedRate_AndBlocksDoubleDecision()
    {
        var (db, service, _) = await CreateSeededContextAsync();
        await using var _ = db;

        // Seed an existing historical reservation referencing Rate #100 (ValidFrom = 2026-01-01, ValidTo = null)
        db.Reservations.Add(new Reservation
        {
            Id = 500,
            ReservationCode = "RSV-HIST-01",
            CustomerId = 999,
            FacilityId = 1,
            UnitTypeId = 1,
            FacilityRateId = 100,
            StartDate = new DateOnly(2026, 3, 15),
            EndDate = new DateOnly(2026, 6, 15),
            MonthlyRateSnapshot = 900_000m,
            DepositSnapshot = 900_000m,
            BookingFeeSnapshot = 50_000m,
            Status = "confirmed"
        });
        await db.SaveChangesAsync();

        // Facility Manager proposes new rate effective 2026-07-01
        var proposal = await service.CreateRateChangeRequestAsync(new CreateRateChangeRequestDto
        {
            FacilityId = 1,
            UnitTypeId = 1,
            ProposedMonthlyRate = 1_150_000m,
            ProposedDepositAmount = 1_150_000m,
            ProposedBookingFee = 75_000m,
            ValidFrom = new DateOnly(2026, 7, 1),
            Reason = "Áp dụng bảng giá quý 3 do nâng cấp hệ thống kiểm soát ẩm và bảo vệ 24/7 tại Thủ Đức."
        }, actorUserId: 10);

        // Operations Manager approves
        var approved = await service.ApproveRateChangeRequestAsync(
            proposal.Id,
            new ApproveRateChangeRequestDto { ReviewNote = "Đồng ý áp dụng từ 01/07/2026." },
            actorUserId: 1);

        Assert.Equal(RateChangeRequestConstants.Approved, approved.Status);
        Assert.Equal(1L, approved.ReviewedBy);
        Assert.Equal("Nguyễn Văn Vận Hành", approved.ReviewedByName);
        Assert.NotNull(approved.AppliedRateId);
        Assert.NotEqual(100L, approved.AppliedRateId);

        // Prior open-ended rate #100 must be auto-closed cleanly at 2026-07-01 without mutating its historical price!
        var oldRate = await db.FacilityRates.FindAsync(100L);
        Assert.NotNull(oldRate);
        Assert.Equal(900_000m, oldRate!.MonthlyRate);
        Assert.Equal(new DateOnly(2026, 7, 1), oldRate.ValidTo);

        // New rate applied with proposed amounts
        var newRate = await db.FacilityRates.FindAsync(approved.AppliedRateId!.Value);
        Assert.NotNull(newRate);
        Assert.Equal(1_150_000m, newRate!.MonthlyRate);
        Assert.Equal(1_150_000m, newRate.DepositAmount);
        Assert.Equal(75_000m, newRate.BookingFee);
        Assert.Equal(new DateOnly(2026, 7, 1), newRate.ValidFrom);

        // Requester Manager receives approval notification
        Assert.Single(await db.Notifications.Where(n =>
            n.UserId == 10 && n.TemplateCode == NotificationTemplateCodes.RateChangeRequestApproved).ToListAsync());

        // Terminal state guards: second approve / reject / cancel all throw 409 Conflict
        await Assert.ThrowsAsync<AppConflictException>(() =>
            service.ApproveRateChangeRequestAsync(proposal.Id, null, actorUserId: 1));
        await Assert.ThrowsAsync<AppConflictException>(() =>
            service.RejectRateChangeRequestAsync(proposal.Id, new RejectRateChangeRequestDto { ReviewNote = "Thử từ chối sau khi đã duyệt" }, actorUserId: 1));
        await Assert.ThrowsAsync<AppConflictException>(() =>
            service.CancelRateChangeRequestAsync(proposal.Id, null, actorUserId: 10, isBusinessOperationsManager: false));
    }

    [Fact]
    public async Task RejectAndCancelWorkflow_EnforcesReviewNoteFacilityScopeAndAllowsResubmission()
    {
        var (db, service, _) = await CreateSeededContextAsync();
        await using var _ = db;

        var proposal = await service.CreateRateChangeRequestAsync(new CreateRateChangeRequestDto
        {
            FacilityId = 1,
            UnitTypeId = 1,
            ProposedMonthlyRate = 1_500_000m,
            ProposedBookingFee = 50_000m,
            ValidFrom = new DateOnly(2026, 7, 1),
            Reason = "Đề xuất tăng mạnh giá thuê do nhu cầu tăng đột biến vào mùa hè."
        }, actorUserId: 10);

        // Reject without valid reason -> 422 Validation
        await Assert.ThrowsAsync<AppValidationException>(() =>
            service.RejectRateChangeRequestAsync(proposal.Id, new RejectRateChangeRequestDto { ReviewNote = "No" }, actorUserId: 1));

        // Another facility's manager (11, assigned to Facility 2) cannot cancel Facility 1's proposal -> 403 Forbidden
        await Assert.ThrowsAsync<AppForbiddenException>(() =>
            service.CancelRateChangeRequestAsync(proposal.Id, null, actorUserId: 11, isBusinessOperationsManager: false));

        // Operations rejects with full explanation -> Rate remains unchanged, requester notified
        var rejected = await service.RejectRateChangeRequestAsync(
            proposal.Id,
            new RejectRateChangeRequestDto { ReviewNote = "Mức tăng 66% quá cao so với mặt bằng chung, vui lòng đề xuất mức tăng dưới 15%." },
            actorUserId: 1);

        Assert.Equal(RateChangeRequestConstants.Rejected, rejected.Status);
        Assert.Null(rejected.AppliedRateId);
        Assert.Equal(900_000m, (await db.FacilityRates.FindAsync(100L))!.MonthlyRate);
        Assert.Single(await db.Notifications.Where(n =>
            n.UserId == 10 && n.TemplateCode == NotificationTemplateCodes.RateChangeRequestRejected).ToListAsync());

        // Manager can now submit a revised proposal and then cancel it before review
        var revised = await service.CreateRateChangeRequestAsync(new CreateRateChangeRequestDto
        {
            FacilityId = 1,
            UnitTypeId = 1,
            ProposedMonthlyRate = 1_000_000m,
            ProposedBookingFee = 50_000m,
            ValidFrom = new DateOnly(2026, 7, 1),
            Reason = "Điều chỉnh lại mức tăng 11% theo góp ý của Quản lý vận hành."
        }, actorUserId: 10);

        var cancelled = await service.CancelRateChangeRequestAsync(
            revised.Id,
            new CancelRateChangeRequestDto { Note = "Tạm hoãn điều chỉnh đến quý 4." },
            actorUserId: 10,
            isBusinessOperationsManager: false);
        Assert.Equal(RateChangeRequestConstants.Cancelled, cancelled.Status);

        // Scoped listing for Manager 11 (Facility 2) must return 0 items (never leaks Facility 1 requests)
        var mgr2Page = await service.GetRateChangeRequestsAsync(
            new OperationsRateChangeRequestQueryParameters(),
            scopedManagerUserId: 11);
        Assert.Empty(mgr2Page.Items);

        // Scoped listing for Manager 10 (Facility 1) returns both historical requests
        var mgr1Page = await service.GetRateChangeRequestsAsync(
            new OperationsRateChangeRequestQueryParameters(),
            scopedManagerUserId: 10);
        Assert.Equal(2, mgr1Page.TotalCount);
    }

    [Fact]
    public async Task ApproveRateChangeRequest_WhenReservationSitsOnProposedValidFrom_SuggestsEarliestSafeDateAndAllowsOverride()
    {
        var (db, service, _) = await CreateSeededContextAsync();
        await using var _ = db;

        var conflictDate = new DateOnly(2026, 12, 17);
        db.Reservations.Add(new Reservation
        {
            Id = 700,
            ReservationCode = "RSV-TODAY-01",
            CustomerId = 999,
            FacilityId = 1,
            UnitTypeId = 1,
            FacilityRateId = 100,
            StartDate = conflictDate,
            EndDate = conflictDate.AddMonths(1),
            MonthlyRateSnapshot = 900_000m,
            DepositSnapshot = 900_000m,
            BookingFeeSnapshot = 50_000m,
            Status = "converted"
        });

        // Pre-existing pending proposal created for 2026-12-17 (before reservation or via legacy seed)
        db.FacilityRateChangeRequests.Add(new FacilityRateChangeRequest
        {
            Id = 900,
            FacilityId = 1,
            UnitTypeId = 1,
            TargetRateId = 100,
            CurrentMonthlyRate = 900_000m,
            CurrentDepositAmount = 900_000m,
            CurrentBookingFee = 50_000m,
            ProposedMonthlyRate = 1_000_000m,
            ProposedDepositAmount = 1_000_000m,
            ProposedBookingFee = 50_000m,
            ValidFrom = conflictDate,
            Reason = "Điều chỉnh giá theo chi phí vận hành thực tế cơ sở Thủ Đức.",
            Status = RateChangeRequestConstants.Pending,
            RequestedBy = 10
        });
        await db.SaveChangesAsync();

        // 1. Listing exposes EarliestSafeValidFrom = 2026-12-18
        var page = await service.GetRateChangeRequestsAsync(new OperationsRateChangeRequestQueryParameters { Status = "pending" });
        var pending = Assert.Single(page.Items);
        Assert.Equal(conflictDate.AddDays(1), pending.EarliestSafeValidFrom);

        // 2. Approving without overriding date fails cleanly with helpful Vietnamese date message
        var ex = await Assert.ThrowsAsync<AppConflictException>(() =>
            service.ApproveRateChangeRequestAsync(900, new ApproveRateChangeRequestDto(), actorUserId: 1));
        Assert.Contains("18/12/2026", ex.Message);

        // 3. Approving with EffectiveValidFrom = 2026-12-18 succeeds atomically!
        var approved = await service.ApproveRateChangeRequestAsync(
            900,
            new ApproveRateChangeRequestDto
            {
                EffectiveValidFrom = conflictDate.AddDays(1),
                ReviewNote = "Áp dụng từ 18/12/2026 để không ảnh hưởng đơn đặt ngày 17/12."
            },
            actorUserId: 1);

        Assert.Equal(RateChangeRequestConstants.Approved, approved.Status);
        Assert.Equal(conflictDate.AddDays(1), approved.ValidFrom);
        Assert.NotNull(approved.AppliedRateId);
        Assert.Equal(conflictDate.AddDays(1), (await db.FacilityRates.FindAsync(100L))!.ValidTo);
    }
}

public sealed class FacilityRateChangeSqlServerTests : IClassFixture<SqlServerCleanInstallFixture>
{
    private readonly SqlServerCleanInstallFixture _fixture;

    public FacilityRateChangeSqlServerTests(SqlServerCleanInstallFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task SqlServer_CleanInstall_DropsPriceRangeTrigger_AndExecutesFullRateChangeApprovalAtomically()
    {
        var options = new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseSqlServer(_fixture.ConnectionString)
            .Options;
        await using var db = new ThreeKnightStorageDbContext(options);

        // 1. Legacy trigger trg_facility_rates_validate_price_range must be absent on live SQL Server
        var triggerCount = await db.Database
            .SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM sys.triggers WHERE name = N'trg_facility_rates_validate_price_range'")
            .FirstAsync();
        Assert.Equal(0, triggerCount);

        // 2. Operations can set a FacilityRate OUTSIDE any legacy PriceRange without SQL error 51022
        var service = new BusinessOperationsService(db);
        var opsUserId = await db.Users.OrderBy(u => u.Id).Select(u => u.Id).FirstAsync();
        var facilityId = await db.Facilities.OrderBy(f => f.Id).Select(f => f.Id).FirstAsync();
        var unitTypeId = await db.UnitTypes.Where(t => t.IsActive).OrderBy(t => t.Id).Select(t => t.Id).FirstAsync();

        var futureDate = new DateOnly(2029, 1, 1);
        var proposal = await service.CreateRateChangeRequestAsync(new CreateRateChangeRequestDto
        {
            FacilityId = facilityId,
            UnitTypeId = unitTypeId,
            ProposedMonthlyRate = 9_999_000m,
            ProposedDepositAmount = 9_999_000m,
            ProposedBookingFee = 100_000m,
            ValidFrom = futureDate,
            Reason = "Kiểm thử tích hợp SQL Server: áp dụng giá vượt khung cũ hoàn toàn không còn trigger 51022."
        }, opsUserId);

        Assert.Equal(RateChangeRequestConstants.Pending, proposal.Status);

        var approved = await service.ApproveRateChangeRequestAsync(
            proposal.Id,
            new ApproveRateChangeRequestDto { ReviewNote = "SQL Server E2E approval ok." },
            opsUserId);

        Assert.Equal(RateChangeRequestConstants.Approved, approved.Status);
        Assert.NotNull(approved.AppliedRateId);

        var applied = await db.FacilityRates.AsNoTracking().FirstOrDefaultAsync(r => r.Id == approved.AppliedRateId!.Value);
        Assert.NotNull(applied);
        Assert.Equal(9_999_000m, applied!.MonthlyRate);
    }
}
