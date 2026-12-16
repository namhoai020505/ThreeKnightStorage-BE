using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Staff;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;
using Xunit;

namespace ThreeKnightStorage.Tests;

public class HandoverAndMoveOutEvidenceTests
{
    private static ThreeKnightStorageDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase($"HandoverEvidence_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static FacilityStaffService CreateStaffService(
        ThreeKnightStorageDbContext db,
        InspectionPolicySettings? inspectionPolicy = null) =>
        new(
            db,
            paymentOptions: Options.Create(new PaymentSettings { SePay = new SePayConfig { InvoicePrefix = "DH" } }),
            inspectionPolicyOptions: Options.Create(inspectionPolicy ?? new InspectionPolicySettings()));

    private static CustomerRentalService CreateCustomerRentalService(ThreeKnightStorageDbContext db) =>
        new(
            db,
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new JwtSettings
            {
                Issuer = "ThreeKnightStorage",
                Audience = "ThreeKnightStorage.Api",
                Secret = "UnitTestSecretKey_MustBeAtLeast32CharsLong!",
                AccessTokenMinutes = 60
            }),
            NullLogger<CustomerRentalService>.Instance);

    private static FacilityManagerService CreateManagerService(ThreeKnightStorageDbContext db) =>
        new(db, NullLogger<FacilityManagerService>.Instance);

    private static async Task<(long CustomerId, long StaffFac1Id, long StaffFac2Id, long ManagerId, long ReservationId, long UnitId)> SeedConfirmedReservationAsync(
        ThreeKnightStorageDbContext db)
    {
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        db.Users.AddRange(
            new User { Id = 10, Email = "cust@ev.local", PhoneNumber = "0901000010", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new User { Id = 20, Email = "staff1@ev.local", PhoneNumber = "0902000020", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new User { Id = 21, Email = "staff2@ev.local", PhoneNumber = "0902000021", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new User { Id = 30, Email = "mgr1@ev.local", PhoneNumber = "0903000030", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now });

        db.CustomerProfiles.Add(new CustomerProfile
        {
            UserId = 10,
            FullName = "Nguyen Van Khach",
            IdentityNumber = "079200001234",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.EmployeeProfiles.AddRange(
            new EmployeeProfile { UserId = 20, EmployeeCode = "STF-01", FullName = "Tran Nhan Vien 1", EmploymentStatus = "active", CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 21, EmployeeCode = "STF-02", FullName = "Pham Nhan Vien 2", EmploymentStatus = "active", CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 30, EmployeeCode = "MGR-01", FullName = "Le Quan Ly 1", EmploymentStatus = "active", CreatedAt = now, UpdatedAt = now });

        db.Facilities.AddRange(
            new Facility { Id = 1, Code = "HCM-TD", Name = "Kho Thu Duc", AddressLine = "1 Vo Van Ngan", City = "HCMC", Timezone = "Asia/Ho_Chi_Minh", Status = FacilityStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new Facility { Id = 2, Code = "HN-CG", Name = "Kho Cau Giay", AddressLine = "88 Cau Giay", City = "Ha Noi", Timezone = "Asia/Ho_Chi_Minh", Status = FacilityStatusConstants.Active, CreatedAt = now, UpdatedAt = now });

        db.StaffFacilityAssignments.AddRange(
            new StaffFacilityAssignment { Id = 1, EmployeeId = 20, FacilityId = 1, AssignmentRole = StaffAssignmentRoles.FacilityStaff, StartsAt = now.AddDays(-5) },
            new StaffFacilityAssignment { Id = 2, EmployeeId = 21, FacilityId = 2, AssignmentRole = StaffAssignmentRoles.FacilityStaff, StartsAt = now.AddDays(-5) },
            new StaffFacilityAssignment { Id = 3, EmployeeId = 30, FacilityId = 1, AssignmentRole = StaffAssignmentRoles.FacilityManager, StartsAt = now.AddDays(-5) });

        db.PolicyVersions.Add(new PolicyVersion
        {
            Id = 1,
            PolicyType = "rental_terms",
            Version = "v2.0",
            Content = "Self-custody after handover",
            ValidFrom = today.AddDays(-30),
            CreatedAt = now
        });

        db.UnitTypes.Add(new UnitType
        {
            Id = 1,
            Code = "S-DRY",
            Name = "Small Dry 3m2",
            WidthM = 1.5m,
            LengthM = 2m,
            HeightM = 2.5m,
            AreaM2 = 3m,
            VolumeM3 = 7.5m,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        });

        db.StorageUnits.Add(new StorageUnit
        {
            Id = 101,
            FacilityId = 1,
            UnitTypeId = 1,
            UnitCode = "A-101",
            PhysicalStatus = StorageUnitStatusConstants.Reserved,
            IsListed = true,
            CreatedAt = now,
            UpdatedAt = now
        });

        db.Reservations.Add(new Reservation
        {
            Id = 501,
            ReservationCode = "RSV-EV-501",
            CustomerId = 10,
            FacilityId = 1,
            UnitTypeId = 1,
            FacilityRateId = 1,
            StartDate = today,
            EndDate = today.AddMonths(1),
            MonthlyRateSnapshot = 1_000_000m,
            DepositSnapshot = 1_000_000m,
            BookingFeeSnapshot = 0m,
            DiscountSnapshot = 0m,
            QuotedTotal = 2_000_000m,
            Status = ReservationStatusConstants.Confirmed,
            HoldUntil = now.AddHours(2),
            CreatedAt = now,
            UpdatedAt = now
        });

        db.UnitAllocations.Add(new UnitAllocation
        {
            Id = 601,
            ReservationId = 501,
            StorageUnitId = 101,
            AllocationKind = AllocationKindConstants.Reservation,
            AllocationStartDate = today,
            AllocationEndDate = today.AddMonths(1),
            Status = AllocationStatusConstants.Active,
            CreatedAt = now
        });

        await db.SaveChangesAsync();
        return (10, 20, 21, 30, 501, 101);
    }

    private static ConfirmCheckInRequest BuildCheckInRequest(long reservationId, List<string>? conditionPhotos) =>
        new()
        {
            ReservationId = reservationId,
            IdentityVerification = new IdentityVerificationInput
            {
                Method = "government_id",
                DocumentNumber = "079200001234",
                FullNameMatched = true,
                Notes = "CCCD verified"
            },
            Inspection = new CheckInInspectionInput
            {
                OverallCondition = OverallConditionConstants.Good,
                Summary = "Ô kho sạch, khóa và sàn đạt chuẩn trước khi bàn giao.",
                ConditionPhotoUrls = conditionPhotos,
                Items =
                [
                    new CheckInInspectionItemInput { ItemName = "Cửa cuốn & ổ khóa", Condition = "good" },
                    new CheckInInspectionItemInput { ItemName = "Sàn & tường ô kho", Condition = "good" }
                ]
            },
            Notes = "Handover baseline captured"
        };

    [Fact]
    public async Task ConfirmCheckIn_WithoutConditionPhotos_ThrowsHandoverConditionPhotosRequired()
    {
        await using var db = CreateDbContext();
        var (_, staffFac1Id, _, _, reservationId, _) = await SeedConfirmedReservationAsync(db);
        var staffService = CreateStaffService(db);

        var ex = await Assert.ThrowsAsync<AppValidationException>(() =>
            staffService.ConfirmCheckInAsync(staffFac1Id, BuildCheckInRequest(reservationId, conditionPhotos: null)));

        Assert.Equal(StaffErrors.HandoverConditionPhotosRequired(1).Code, ex.Error.Code);
    }

    [Fact]
    public async Task ConfirmCheckIn_WithInvalidPhotoUrlOrTooManyPhotos_IsRejected()
    {
        await using var db = CreateDbContext();
        var (_, staffFac1Id, _, _, reservationId, _) = await SeedConfirmedReservationAsync(db);
        var staffService = CreateStaffService(db);

        // Base64 data URI must be rejected
        var base64Ex = await Assert.ThrowsAsync<AppValidationException>(() =>
            staffService.ConfirmCheckInAsync(staffFac1Id, BuildCheckInRequest(reservationId, ["data:image/png;base64,AAAA"])));
        Assert.Equal(StaffErrors.InvalidInspectionPhotoUrl(255).Code, base64Ex.Error.Code);

        // Over 255 chars must be rejected
        var tooLongUrl = "/uploads/media/" + new string('a', 260) + ".jpg";
        var longEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            staffService.ConfirmCheckInAsync(staffFac1Id, BuildCheckInRequest(reservationId, [tooLongUrl])));
        Assert.Equal(StaffErrors.InvalidInspectionPhotoUrl(255).Code, longEx.Error.Code);

        // Over MaxPhotosPerInspection (default 12) must be rejected
        var tooMany = Enumerable.Range(1, 13).Select(i => $"/uploads/media/checkin-{i}.jpg").ToList();
        var tooManyEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            staffService.ConfirmCheckInAsync(staffFac1Id, BuildCheckInRequest(reservationId, tooMany)));
        Assert.Equal(StaffErrors.TooManyInspectionPhotos(12).Code, tooManyEx.Error.Code);
    }

    [Fact]
    public async Task ConfirmCheckIn_PersistsAllConditionPhotos_AndExposesBaselineAcrossStaffCustomerAndManagerViews()
    {
        await using var db = CreateDbContext();
        var (customerId, staffFac1Id, staffFac2Id, managerId, reservationId, _) = await SeedConfirmedReservationAsync(db);
        var staffService = CreateStaffService(db);
        var customerService = CreateCustomerRentalService(db);
        var managerService = CreateManagerService(db);

        var baselinePhotos = new List<string>
        {
            "/uploads/media/20261216/door.jpg",
            "/uploads/media/20261216/floor.jpg",
            "/uploads/media/20261216/walls.jpg"
        };

        var checkIn = await staffService.ConfirmCheckInAsync(staffFac1Id, BuildCheckInRequest(reservationId, baselinePhotos));
        Assert.NotNull(checkIn.ConditionPhotoUrls);
        Assert.Equal(3, checkIn.ConditionPhotoUrls!.Count);
        Assert.Equal(baselinePhotos, checkIn.ConditionPhotoUrls);

        // Verify all 3 photos persisted with zero ChargeAmount in inspection_items
        var checkInItems = await db.InspectionItems
            .Where(ii => ii.InspectionId == checkIn.InspectionId)
            .ToListAsync();
        Assert.Equal(3, checkInItems.Count(ii => !string.IsNullOrWhiteSpace(ii.PhotoUrl)));
        Assert.All(checkInItems, ii => Assert.Equal(0m, ii.ChargeAmount));

        // 1. Staff handover comparison endpoint returns baseline photos & enforces facility isolation
        var comparison = await staffService.GetAgreementHandoverComparisonAsync(staffFac1Id, checkIn.AgreementId);
        Assert.NotNull(comparison.CheckInInspection);
        Assert.Equal(3, comparison.CheckInInspection!.PhotoUrls.Count);
        Assert.Equal(baselinePhotos, comparison.CheckInInspection.PhotoUrls);
        Assert.Null(comparison.CheckOutInspection);

        await Assert.ThrowsAsync<AppForbiddenException>(() =>
            staffService.GetAgreementHandoverComparisonAsync(staffFac2Id, checkIn.AgreementId));

        // 2. Customer handover record exposes ConditionPhotoUrls
        var handoverRecord = await customerService.GetHandoverRecordAsync(customerId, checkIn.AgreementId);
        Assert.NotNull(handoverRecord.Inspection);
        Assert.Equal(3, handoverRecord.Inspection!.ConditionPhotoUrls.Count);

        // 3. Manager agreement detail exposes CheckInInspection photos & leaves StoredItems empty
        var managerDetail = await managerService.GetAgreementDetailAsync(agreementId: checkIn.AgreementId, currentUserId: managerId, isSystemAdmin: false);
        Assert.Empty(managerDetail.StoredItems);
        Assert.NotNull(managerDetail.CheckInInspection);
        Assert.Equal(3, managerDetail.CheckInInspection!.PhotoUrls.Count);
        Assert.Null(managerDetail.CheckOutInspection);
    }

    [Fact]
    public async Task MoveOutInspection_WhenDamageReported_RequiresEvidencePhotos_AndPersistsAllWithoutDoubleCharging()
    {
        await using var db = CreateDbContext();
        var (_, staffFac1Id, _, managerId, reservationId, _) = await SeedConfirmedReservationAsync(db);
        var staffService = CreateStaffService(db);
        var managerService = CreateManagerService(db);

        var baselinePhotos = new List<string>
        {
            "/uploads/media/20261216/before-1.jpg",
            "/uploads/media/20261216/before-2.jpg"
        };
        var checkIn = await staffService.ConfirmCheckInAsync(staffFac1Id, BuildCheckInRequest(reservationId, baselinePhotos));

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var moveOut = new MoveOutRequest
        {
            Id = 801,
            AgreementId = checkIn.AgreementId,
            RequestedMoveOutDate = today,
            Status = MoveOutStatusConstants.Scheduled,
            Reason = "Trả kho đúng hạn",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.MoveOutRequests.Add(moveOut);
        await db.SaveChangesAsync();

        // GetMoveOutsAsync embeds HandoverBaseline for visual comparison
        var moveOutQueue = await staffService.GetMoveOutsAsync(staffFac1Id, facilityId: 1);
        var queued = Assert.Single(moveOutQueue);
        Assert.NotNull(queued.HandoverBaseline);
        Assert.Equal(2, queued.HandoverBaseline!.PhotoUrls.Count);

        // Attempting to inspect with damage but ZERO evidence photo -> rejected
        var missingPhotoEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            staffService.InspectMoveOutAsync(staffFac1Id, moveOut.Id, new InspectMoveOutRequest
            {
                OverallCondition = OverallConditionConstants.Damaged,
                HasDamage = true,
                DamageCost = 350_000m,
                Summary = "Trầy xước cửa cuốn và sàn có vết dầu",
                DamageItems = [new StaffInspectionDamageItemDto { ItemName = "Cửa cuốn móp", Condition = "damaged", ChargeAmount = 350_000m }]
            }));
        Assert.Equal(StaffErrors.DamageEvidencePhotosRequired(1).Code, missingPhotoEx.Error.Code);

        // Submitting with 3 evidence photos -> succeeds, stores all 3 photos, and charges exactly 350_000m (no double counting!)
        var damagePhotos = new List<string>
        {
            "/uploads/media/20261216/after-dent-1.jpg",
            "/uploads/media/20261216/after-dent-2.jpg",
            "/uploads/media/20261216/after-oil-floor.jpg"
        };
        var inspected = await staffService.InspectMoveOutAsync(staffFac1Id, moveOut.Id, new InspectMoveOutRequest
        {
            OverallCondition = OverallConditionConstants.Damaged,
            HasDamage = true,
            DamageCost = 350_000m,
            Summary = "Trầy xước cửa cuốn và sàn có vết dầu",
            PhotoUrls = damagePhotos,
            DamageItems = [new StaffInspectionDamageItemDto { ItemName = "Cửa cuốn móp", Condition = "damaged", ChargeAmount = 350_000m }]
        });

        Assert.Equal(350_000m, inspected.TotalDamageCharges);
        Assert.Equal(650_000m, inspected.RefundAmount);

        var checkOutItems = await db.InspectionItems
            .Where(ii => ii.InspectionId == inspected.InspectionId)
            .ToListAsync();
        Assert.Equal(3, checkOutItems.Count(ii => !string.IsNullOrWhiteSpace(ii.PhotoUrl)));
        Assert.Equal(350_000m, checkOutItems.Sum(ii => ii.ChargeAmount));

        // Comparison DTO now returns both Before (Check-In) and After (Check-Out) galleries
        var comparison = await staffService.GetAgreementHandoverComparisonAsync(staffFac1Id, checkIn.AgreementId);
        Assert.Equal(2, comparison.CheckInInspection!.PhotoUrls.Count);
        Assert.NotNull(comparison.CheckOutInspection);
        Assert.Equal(3, comparison.CheckOutInspection!.PhotoUrls.Count);
        Assert.Equal(350_000m, comparison.CheckOutInspection.Items.Sum(i => i.ChargeAmount));

        // Manager detail also sees both CheckInInspection and CheckOutInspection galleries
        var managerDetail = await managerService.GetAgreementDetailAsync(agreementId: checkIn.AgreementId, currentUserId: managerId, isSystemAdmin: false);
        Assert.Equal(2, managerDetail.CheckInInspection!.PhotoUrls.Count);
        Assert.Equal(3, managerDetail.CheckOutInspection!.PhotoUrls.Count);

        // Assigned inspections view returns HandoverBaseline + all CheckOutPhotoUrls without double-counting RefundAmount
        var assigned = await staffService.GetAssignedInspectionsAsync(staffFac1Id, facilityId: 1);
        var checkOutCard = Assert.Single(assigned, a => a.Id == inspected.InspectionId);
        Assert.NotNull(checkOutCard.HandoverBaseline);
        Assert.Equal(2, checkOutCard.HandoverBaseline!.PhotoUrls.Count);
        Assert.Equal(3, checkOutCard.CheckOutPhotoUrls.Count);
        Assert.Equal(650_000m, checkOutCard.RefundAmount);
        Assert.True(checkOutCard.HasDamage);
    }

    [Fact]
    public async Task MoveOutInspection_WhenCleanAndNoDamage_AllowsZeroPhotos_AndRespectsCustomPolicySettings()
    {
        await using var db = CreateDbContext();
        var (_, staffFac1Id, _, _, reservationId, _) = await SeedConfirmedReservationAsync(db);

        // Verify InspectionPolicySettings drives minimum photo count (zero hardcode!)
        var strictStaffService = CreateStaffService(db, new InspectionPolicySettings
        {
            RequirePreHandoverConditionPhotos = true,
            MinPreHandoverConditionPhotos = 2,
            RequireDamageEvidencePhotosOnMoveOut = true,
            MinDamageEvidencePhotosOnMoveOut = 2,
            MaxPhotosPerInspection = 5,
            MaxPhotoUrlLength = 255
        });

        var onlyOnePhotoEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            strictStaffService.ConfirmCheckInAsync(staffFac1Id, BuildCheckInRequest(reservationId, ["/uploads/media/only-one.jpg"])));
        Assert.Equal(StaffErrors.HandoverConditionPhotosRequired(2).Code, onlyOnePhotoEx.Error.Code);

        var checkIn = await strictStaffService.ConfirmCheckInAsync(staffFac1Id, BuildCheckInRequest(reservationId,
        [
            "/uploads/media/before-a.jpg",
            "/uploads/media/before-b.jpg"
        ]));

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var moveOut = new MoveOutRequest
        {
            Id = 802,
            AgreementId = checkIn.AgreementId,
            RequestedMoveOutDate = today,
            Status = MoveOutStatusConstants.Scheduled,
            Reason = "Trả kho sạch",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.MoveOutRequests.Add(moveOut);
        await db.SaveChangesAsync();

        // Clean return (no damage) succeeds with zero photos even under strict policy
        var cleanResult = await strictStaffService.InspectMoveOutAsync(staffFac1Id, moveOut.Id, new InspectMoveOutRequest
        {
            OverallCondition = OverallConditionConstants.Good,
            HasDamage = false,
            DamageCost = 0m,
            Summary = "Ô kho nguyên vẹn, sạch sẽ như ảnh bàn giao."
        });

        Assert.Equal(0m, cleanResult.TotalDamageCharges);
        Assert.Equal(1_000_000m, cleanResult.RefundAmount);
    }
}
