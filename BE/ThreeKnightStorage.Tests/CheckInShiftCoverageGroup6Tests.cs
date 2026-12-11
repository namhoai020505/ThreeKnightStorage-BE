using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Customer.Facilities;
using ThreeKnightStorage.Contracts.Customer.SupportTickets;
using ThreeKnightStorage.Controllers;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Common;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;

namespace ThreeKnightStorage.Tests;

public class CheckInShiftCoverageGroup6Tests
{
    private static ThreeKnightStorageDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase($"CheckInG6_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static CustomerRentalService CreateRentalService(ThreeKnightStorageDbContext db) =>
        new(
            db,
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new JwtSettings
            {
                Secret = "CheckInGroup6SecretKey_AtLeast32Chars!!!!",
                Issuer = "ThreeKnightStorage",
                Audience = "ThreeKnightStorage.Api"
            }),
            NullLogger<CustomerRentalService>.Instance,
            Options.Create(new RentalSettings()),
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

    private static async Task<(
        User CustomerA,
        User CustomerB,
        User StaffFac1,
        User StaffFac2,
        Facility Fac1,
        Facility Fac2,
        UnitType SmallType,
        StorageUnit UnitFac1,
        Reservation ConfirmedReservationA,
        RentalAgreement UncheckedInAgreementA,
        DateOnly FacilityToday,
        DateTimeOffset Now)> SeedScenarioAsync(ThreeKnightStorageDbContext db)
    {
        var now = DateTimeOffset.UtcNow;
        var tz = TimeZoneHelper.ResolveTimeZone(RentalDefaults.DefaultTimezone);
        var facilityToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, tz).DateTime);

        var custA = new User { Id = 10, Email = "custA@g6.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var custB = new User { Id = 11, Email = "custB@g6.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var staff1 = new User { Id = 20, Email = "staff1@g6.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var staff2 = new User { Id = 21, Email = "staff2@g6.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        db.Users.AddRange(custA, custB, staff1, staff2);

        db.CustomerProfiles.AddRange(
            new CustomerProfile { UserId = 10, FullName = "Customer A", CreatedAt = now, UpdatedAt = now },
            new CustomerProfile { UserId = 11, FullName = "Customer B", CreatedAt = now, UpdatedAt = now });
        db.EmployeeProfiles.AddRange(
            new EmployeeProfile { UserId = 20, EmployeeCode = "STF-1", FullName = "Staff Fac 1", EmploymentStatus = EmploymentStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 21, EmployeeCode = "STF-2", FullName = "Staff Fac 2", EmploymentStatus = EmploymentStatusConstants.Active, CreatedAt = now, UpdatedAt = now });

        var fac1 = new Facility { Id = 1, Code = "FAC-1", Name = "Thu Duc Hub", AddressLine = "1 St", City = "HCMC", Timezone = "Asia/Ho_Chi_Minh", Status = FacilityStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var fac2 = new Facility { Id = 2, Code = "FAC-2", Name = "District 7 Hub", AddressLine = "2 St", City = "HCMC", Timezone = "Asia/Ho_Chi_Minh", Status = FacilityStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        db.Facilities.AddRange(fac1, fac2);

        var smallType = new UnitType
        {
            Id = 1,
            Code = "S",
            Name = "Small",
            WidthM = 1.5m,
            LengthM = 2m,
            HeightM = 2.5m,
            AreaM2 = 3m,
            VolumeM3 = 7.5m,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.UnitTypes.Add(smallType);

        db.FacilityRates.Add(new FacilityRate
        {
            Id = 1,
            FacilityId = 1,
            UnitTypeId = 1,
            MonthlyRate = 1_000_000m,
            DepositAmount = 1_000_000m,
            BookingFee = 0m,
            ValidFrom = facilityToday.AddDays(-10),
            CreatedAt = now
        });

        var unit1 = new StorageUnit
        {
            Id = 101,
            FacilityId = 1,
            UnitTypeId = 1,
            UnitCode = "F1-S01",
            PhysicalStatus = StorageUnitStatusConstants.Reserved,
            IsListed = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.StorageUnits.Add(unit1);

        var resA = new Reservation
        {
            Id = 400,
            ReservationCode = "RSV-G6-400",
            CustomerId = custA.Id,
            FacilityId = fac1.Id,
            UnitTypeId = smallType.Id,
            StartDate = facilityToday,
            EndDate = facilityToday.AddMonths(1),
            MonthlyRateSnapshot = 1_000_000m,
            DepositSnapshot = 1_000_000m,
            QuotedTotal = 2_000_000m,
            HoldUntil = now.AddHours(1),
            Status = ReservationStatusConstants.Confirmed,
            ConfirmedAt = now.AddMinutes(-30),
            CreatedAt = now.AddMinutes(-40),
            UpdatedAt = now.AddMinutes(-30)
        };
        db.Reservations.Add(resA);

        var agrA = new RentalAgreement
        {
            Id = 500,
            AgreementNo = "AGR-G6-500",
            ReservationId = resA.Id,
            CustomerId = custA.Id,
            FacilityId = fac1.Id,
            PolicyVersionId = 1,
            StartDate = facilityToday,
            EndDate = facilityToday.AddMonths(1),
            MonthlyRateSnapshot = 1_000_000m,
            DepositSnapshot = 1_000_000m,
            DepositBalance = 1_000_000m,
            Status = RentalAgreementStatusConstants.Scheduled,
            CheckedInAt = null,
            CreatedAt = now.AddMinutes(-30),
            UpdatedAt = now.AddMinutes(-30)
        };
        db.RentalAgreements.Add(agrA);

        db.UnitAllocations.Add(new UnitAllocation
        {
            Id = 600,
            AgreementId = agrA.Id,
            StorageUnitId = unit1.Id,
            AllocationKind = AllocationKindConstants.Rental,
            AllocationStartDate = facilityToday,
            AllocationEndDate = facilityToday.AddMonths(1),
            Status = AllocationStatusConstants.Active
        });

        await db.SaveChangesAsync();
        return (custA, custB, staff1, staff2, fac1, fac2, smallType, unit1, resA, agrA, facilityToday, now);
    }

    [Fact]
    public async Task ShiftCoverage_NoAssignedStaffOrOnlyAbsentOrCancelled_ReportsNoAssignedShiftWarning()
    {
        await using var db = CreateDbContext();
        var (_, _, staff1, _, fac1, _, _, _, _, _, today, now) = await SeedScenarioAsync(db);

        // Shift with 0 assignments + shift with only absent assignment + cancelled shift
        db.StaffShifts.AddRange(
            new StaffShift { Id = 1, FacilityId = fac1.Id, ShiftName = "Ca Trống", StartsAt = now.AddHours(-1), EndsAt = now.AddHours(4), Status = StaffShiftStatusConstants.Planned, CreatedBy = 20, CreatedAt = now },
            new StaffShift { Id = 2, FacilityId = fac1.Id, ShiftName = "Ca Vắng", StartsAt = now.AddHours(-1), EndsAt = now.AddHours(4), Status = StaffShiftStatusConstants.Open, CreatedBy = 20, CreatedAt = now },
            new StaffShift { Id = 3, FacilityId = fac1.Id, ShiftName = "Ca Hủy", StartsAt = now.AddHours(-1), EndsAt = now.AddHours(4), Status = StaffShiftStatusConstants.Cancelled, CreatedBy = 20, CreatedAt = now });
        db.ShiftAssignments.AddRange(
            new ShiftAssignment { ShiftId = 2, EmployeeId = staff1.Id, DutyRole = DutyRoleConstants.Staff, Status = ShiftAssignmentStatusConstants.Absent },
            new ShiftAssignment { ShiftId = 3, EmployeeId = staff1.Id, DutyRole = DutyRoleConstants.Staff, Status = ShiftAssignmentStatusConstants.Scheduled });
        await db.SaveChangesAsync();

        var catalog = new CustomerCatalogService(db);
        var coverage = await catalog.GetFacilityShiftCoverageAsync(fac1.Id, today);

        Assert.False(coverage.HasAssignedShiftOnDate);
        Assert.Equal(0, coverage.AssignedShiftCountOnDate);
        Assert.Equal(0, coverage.AssignedStaffCountOnDate);
        Assert.False(coverage.HasActiveStaffOnShiftNow);
        Assert.Equal(0, coverage.ActiveStaffOnShiftNowCount);
        Assert.Equal(CheckInCoverageWarningConstants.NoAssignedShiftOnDateCode, coverage.WarningCode);
        Assert.NotNull(coverage.WarningMessage);
    }

    [Fact]
    public async Task ShiftCoverage_AssignedButNotCheckedIn_Vs_CheckedIn_Vs_CheckedOut_AndQuoteExposure()
    {
        await using var db = CreateDbContext();
        var (_, _, staff1, _, fac1, _, smallType, _, _, _, today, now) = await SeedScenarioAsync(db);

        // Ongoing shift with Staff 1 assigned as 'scheduled' (NOT checked in yet!)
        var shift = new StaffShift
        {
            Id = 10,
            FacilityId = fac1.Id,
            ShiftName = "Ca Hiện Tại",
            StartsAt = now.AddHours(-1),
            EndsAt = now.AddHours(5),
            Status = StaffShiftStatusConstants.Open,
            CreatedBy = 20,
            CreatedAt = now
        };
        var assignment = new ShiftAssignment
        {
            ShiftId = 10,
            EmployeeId = staff1.Id,
            DutyRole = DutyRoleConstants.Staff,
            Status = ShiftAssignmentStatusConstants.Scheduled,
            CheckInAt = null,
            CheckOutAt = null
        };
        db.StaffShifts.Add(shift);
        db.ShiftAssignments.Add(assignment);
        await db.SaveChangesAsync();

        var catalog = new CustomerCatalogService(db);
        var pricingEngine = new PricingEngine(db);

        // 1. Assigned, NOT checked in yet -> HasAssignedShiftOnDate = true, HasActiveStaffOnShiftNow = false
        var beforeCheckIn = await catalog.GetFacilityShiftCoverageAsync(fac1.Id, today);
        Assert.True(beforeCheckIn.HasAssignedShiftOnDate);
        Assert.Equal(1, beforeCheckIn.AssignedShiftCountOnDate);
        Assert.Equal(1, beforeCheckIn.AssignedStaffCountOnDate);
        Assert.False(beforeCheckIn.HasActiveStaffOnShiftNow);
        Assert.Equal(0, beforeCheckIn.ActiveStaffOnShiftNowCount);
        Assert.Equal(CheckInCoverageWarningConstants.NoActiveStaffOnShiftNowCode, beforeCheckIn.WarningCode);

        // Booking quote exposes identical shift coverage
        var quote = await pricingEngine.CalculateQuoteAsync(new PricingQuoteRequest
        {
            FacilityId = fac1.Id,
            UnitTypeId = smallType.Id,
            StartDate = today,
            DurationMonths = 1
        });
        Assert.NotNull(quote.StartDateShiftCoverage);
        Assert.True(quote.StartDateShiftCoverage!.HasAssignedShiftOnDate);
        Assert.False(quote.StartDateShiftCoverage.HasActiveStaffOnShiftNow);
        Assert.Equal(CheckInCoverageWarningConstants.NoActiveStaffOnShiftNowCode, quote.StartDateShiftCoverage.WarningCode);

        // 2. Staff actually checks in -> HasActiveStaffOnShiftNow = true, no warning
        assignment.Status = ShiftAssignmentStatusConstants.CheckedIn;
        assignment.CheckInAt = now.AddMinutes(-15);
        await db.SaveChangesAsync();

        var duringCheckIn = await catalog.GetFacilityShiftCoverageAsync(fac1.Id, today);
        Assert.True(duringCheckIn.HasAssignedShiftOnDate);
        Assert.True(duringCheckIn.HasActiveStaffOnShiftNow);
        Assert.Equal(1, duringCheckIn.ActiveStaffOnShiftNowCount);
        Assert.Null(duringCheckIn.WarningCode);

        // 3. Staff checks out -> HasActiveStaffOnShiftNow drops back to false
        assignment.Status = ShiftAssignmentStatusConstants.CheckedOut;
        assignment.CheckOutAt = now.AddMinutes(-1);
        await db.SaveChangesAsync();

        var afterCheckOut = await catalog.GetFacilityShiftCoverageAsync(fac1.Id, today);
        Assert.True(afterCheckOut.HasAssignedShiftOnDate);
        Assert.False(afterCheckOut.HasActiveStaffOnShiftNow);
        Assert.Equal(0, afterCheckOut.ActiveStaffOnShiftNowCount);
    }

    [Fact]
    public async Task UrgentCheckInAssistance_WhenNoStaffCheckedIn_CreatesUrgentTicketAndNotifiesFacility_AndBlocksWhenStaffActive()
    {
        await using var db = CreateDbContext();
        var (custA, _, staff1, staff2, fac1, fac2, _, _, _, agrA, _, now) = await SeedScenarioAsync(db);

        // Facility 2 has an active checked-in staff (must NOT affect Facility 1!)
        db.StaffShifts.AddRange(
            new StaffShift { Id = 20, FacilityId = fac1.Id, ShiftName = "Ca Fac1 Chưa Check-in", StartsAt = now.AddHours(-1), EndsAt = now.AddHours(4), Status = StaffShiftStatusConstants.Open, CreatedBy = 20, CreatedAt = now },
            new StaffShift { Id = 21, FacilityId = fac2.Id, ShiftName = "Ca Fac2 Đang Trực", StartsAt = now.AddHours(-1), EndsAt = now.AddHours(4), Status = StaffShiftStatusConstants.Open, CreatedBy = 21, CreatedAt = now });
        var assignFac1 = new ShiftAssignment { ShiftId = 20, EmployeeId = staff1.Id, DutyRole = DutyRoleConstants.Staff, Status = ShiftAssignmentStatusConstants.Scheduled };
        var assignFac2 = new ShiftAssignment { ShiftId = 21, EmployeeId = staff2.Id, DutyRole = DutyRoleConstants.Staff, Status = ShiftAssignmentStatusConstants.CheckedIn, CheckInAt = now.AddMinutes(-30) };
        db.ShiftAssignments.AddRange(assignFac1, assignFac2);
        await db.SaveChangesAsync();

        var notifMock = new Mock<INotificationService>();
        var ticketService = new CustomerSupportTicketService(
            db,
            notifMock.Object,
            Options.Create(new NotificationSettings()),
            Options.Create(new RentalSettings { CheckInEscalationCooldownMinutes = 15, CheckInEscalationMaxPerDay = 5 }));

        // Customer A submits urgent check-in assistance for Facility 1 -> succeeds
        var result = await ticketService.RequestUrgentCheckInAssistanceAsync(
            custA.Id,
            new CreateUrgentCheckInAssistanceRequest(AgreementId: agrA.Id, Note: "Tôi đang chờ ở cổng kho", ContactPhone: "0909123456"));

        Assert.Equal(fac1.Id, result.FacilityId);
        Assert.Equal(agrA.Id, result.AgreementId);
        Assert.False(result.HasActiveStaffOnShiftNow);
        Assert.True(result.HasAssignedShiftToday);
        Assert.Equal(TicketPriorityConstants.Urgent, result.Ticket.Priority);
        Assert.Equal(TicketCategoryConstants.Access, result.Ticket.Category);
        Assert.Equal(TicketStatusConstants.PendingManagerReview, result.Ticket.Status);
        Assert.StartsWith(TicketConstants.UrgentCheckInSubjectPrefix, result.Ticket.Subject);

        notifMock.Verify(n => n.DispatchToFacilityRolesAsync(
            It.Is<NotificationDispatchRequest>(r => r.TemplateCode == NotificationTemplateCodes.UrgentCheckInAssistanceFacility),
            fac1.Id,
            It.Is<IEnumerable<string>>(roles => roles.Contains(RoleConstants.FacilityManager) && roles.Contains(RoleConstants.FacilityStaff)),
            It.IsAny<CancellationToken>()), Times.Once);

        // Once Staff 1 checks in at Facility 1 -> further escalation is rejected with StaffCurrentlyOnShift
        assignFac1.Status = ShiftAssignmentStatusConstants.CheckedIn;
        assignFac1.CheckInAt = now;
        await db.SaveChangesAsync();

        var activeStaffEx = await Assert.ThrowsAsync<AppConflictException>(() =>
            ticketService.RequestUrgentCheckInAssistanceAsync(
                custA.Id,
                new CreateUrgentCheckInAssistanceRequest(AgreementId: agrA.Id, Note: "Thử gửi khi có staff trực")));
        Assert.Equal(TicketErrors.StaffCurrentlyOnShift.Code, activeStaffEx.Error.Code);
    }

    [Fact]
    public async Task UrgentCheckInAssistance_EnforcesOwnershipAndBookingEligibility()
    {
        await using var db = CreateDbContext();
        var (custA, custB, _, _, _, _, _, _, resA, agrA, _, now) = await SeedScenarioAsync(db);
        var ticketService = new CustomerSupportTicketService(db);

        // Missing both AgreementId and ReservationId
        var missingEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            ticketService.RequestUrgentCheckInAssistanceAsync(custA.Id, new CreateUrgentCheckInAssistanceRequest()));
        Assert.Equal(TicketErrors.CheckInTargetRequired.Code, missingEx.Error.Code);

        // Customer B CANNOT escalate Customer A's agreement or reservation
        var otherAgrEx = await Assert.ThrowsAsync<AppNotFoundException>(() =>
            ticketService.RequestUrgentCheckInAssistanceAsync(custB.Id, new CreateUrgentCheckInAssistanceRequest(AgreementId: agrA.Id)));
        Assert.Equal(TicketErrors.AgreementNotFound.Code, otherAgrEx.Error.Code);

        var otherResEx = await Assert.ThrowsAsync<AppNotFoundException>(() =>
            ticketService.RequestUrgentCheckInAssistanceAsync(custB.Id, new CreateUrgentCheckInAssistanceRequest(ReservationId: resA.Id)));
        Assert.Equal(TicketErrors.ReservationNotFound.Code, otherResEx.Error.Code);

        // Already checked-in agreement cannot send urgent check-in escalation
        var trackedAgr = await db.RentalAgreements.FirstAsync(a => a.Id == agrA.Id);
        trackedAgr.CheckedInAt = now.AddMinutes(-5);
        trackedAgr.Status = RentalAgreementStatusConstants.Active;
        await db.SaveChangesAsync();

        var alreadyInEx = await Assert.ThrowsAsync<AppConflictException>(() =>
            ticketService.RequestUrgentCheckInAssistanceAsync(custA.Id, new CreateUrgentCheckInAssistanceRequest(AgreementId: agrA.Id)));
        Assert.Equal(TicketErrors.AlreadyCheckedIn.Code, alreadyInEx.Error.Code);
    }

    [Fact]
    public async Task UrgentCheckInAssistance_AntiSpam_BlocksOpenDuplicate_Cooldown_AndDailyCap()
    {
        await using var db = CreateDbContext();
        var (custA, _, _, _, _, _, _, _, _, agrA, _, now) = await SeedScenarioAsync(db);

        var settings = new RentalSettings
        {
            CheckInEscalationCooldownMinutes = 20,
            CheckInEscalationMaxPerDay = 2
        };
        var ticketService = new CustomerSupportTicketService(db, rentalOptions: Options.Create(settings));

        // 1st request succeeds
        var first = await ticketService.RequestUrgentCheckInAssistanceAsync(
            custA.Id, new CreateUrgentCheckInAssistanceRequest(AgreementId: agrA.Id, Note: "Lần 1"));

        // Duplicate while still open -> 429 UrgentCheckInAlreadyOpen
        var openEx = await Assert.ThrowsAsync<AppTooManyRequestsException>(() =>
            ticketService.RequestUrgentCheckInAssistanceAsync(
                custA.Id, new CreateUrgentCheckInAssistanceRequest(AgreementId: agrA.Id, Note: "Spam khi đang mở")));
        Assert.Equal(TicketErrors.UrgentCheckInAlreadyOpen.Code, openEx.Error.Code);

        // Resolve 1st ticket but keep CreatedAt within 20-minute cooldown -> 429 CooldownActive with dynamic "20 minutes"
        var firstEntity = await db.SupportTickets.FirstAsync(t => t.Id == first.Ticket.Id);
        firstEntity.Status = TicketStatusConstants.Resolved;
        firstEntity.ResolvedAt = now;
        firstEntity.Resolution = "Đã xử lý";
        await db.SaveChangesAsync();

        var cooldownEx = await Assert.ThrowsAsync<AppTooManyRequestsException>(() =>
            ticketService.RequestUrgentCheckInAssistanceAsync(
                custA.Id, new CreateUrgentCheckInAssistanceRequest(AgreementId: agrA.Id, Note: "Spam trong cooldown")));
        Assert.Equal(TicketErrors.UrgentCheckInCooldownCode, cooldownEx.Error.Code);
        Assert.Contains("20 minutes", cooldownEx.Message);

        // Backdate 1st ticket past cooldown (30 min ago) -> 2nd request succeeds
        firstEntity.CreatedAt = now.AddMinutes(-30);
        await db.SaveChangesAsync();

        var second = await ticketService.RequestUrgentCheckInAssistanceAsync(
            custA.Id, new CreateUrgentCheckInAssistanceRequest(AgreementId: agrA.Id, Note: "Lần 2"));

        // Resolve & backdate 2nd ticket past cooldown (still within 24h) -> 3rd request blocked by daily cap = 2
        var secondEntity = await db.SupportTickets.FirstAsync(t => t.Id == second.Ticket.Id);
        secondEntity.Status = TicketStatusConstants.Resolved;
        secondEntity.ResolvedAt = now;
        secondEntity.Resolution = "Đã xử lý";
        secondEntity.CreatedAt = now.AddMinutes(-25);
        await db.SaveChangesAsync();

        var dailyCapEx = await Assert.ThrowsAsync<AppTooManyRequestsException>(() =>
            ticketService.RequestUrgentCheckInAssistanceAsync(
                custA.Id, new CreateUrgentCheckInAssistanceRequest(AgreementId: agrA.Id, Note: "Lần 3 vượt quota ngày")));
        Assert.Equal(TicketErrors.UrgentCheckInDailyLimitCode, dailyCapEx.Error.Code);
        Assert.Contains("2", dailyCapEx.Message);
    }

    [Fact]
    public async Task PinRemainsBlockedBeforeStaffCheckIn_EvenAfterEscalation_AndNoSelfOrRemoteCheckInEndpointsExist()
    {
        await using var db = CreateDbContext();
        var (custA, _, _, _, _, _, _, _, _, agrA, _, _) = await SeedScenarioAsync(db);

        var ticketService = new CustomerSupportTicketService(db);
        await ticketService.RequestUrgentCheckInAssistanceAsync(
            custA.Id, new CreateUrgentCheckInAssistanceRequest(AgreementId: agrA.Id, Note: "Cần hỗ trợ check-in"));

        // PIN access credentials MUST still be rejected because Staff has not completed physical check-in (CheckedInAt == null)
        var rentalService = CreateRentalService(db);
        var ex = await Assert.ThrowsAsync<AppValidationException>(() =>
            rentalService.GetAccessCredentialsAsync(custA.Id, agrA.Id));
        Assert.Equal(RentalErrors.AgreementNotCheckedIn.Code, ex.Error.Code);

        // Verify no self-check-in or remote check-in endpoints exist on customer or manager controllers
        var forbiddenControllerTypes = new[]
        {
            typeof(CustomerRentalsController),
            typeof(RentalsV1Controller),
            typeof(CustomerReservationsController),
            typeof(ReservationsV1Controller),
            typeof(ManagerController)
        };

        foreach (var controllerType in forbiddenControllerTypes)
        {
            var actions = controllerType.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            Assert.DoesNotContain(actions, m =>
            {
                var name = m.Name.ToLowerInvariant();
                var routes = m.GetCustomAttributes<HttpPostAttribute>().Select(a => (a.Template ?? string.Empty).ToLowerInvariant());
                return name.Contains("selfcheckin")
                    || name.Contains("remotecheckin")
                    || name.Contains("confirmcheckin")
                    || routes.Any(r => r.Contains("self-check-in") || r.Contains("remote-check-in") || r.Contains("check-ins/confirm"));
            });
        }

        // Physical check-in endpoint remains strictly gated to Staff/Manager
        var staffV1Auth = typeof(StaffV1Controller).GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(staffV1Auth);
        Assert.Equal("Staff,Manager", staffV1Auth!.Roles);
    }
}
