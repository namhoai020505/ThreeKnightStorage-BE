using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Auth;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Customer.Payments;
using ThreeKnightStorage.Contracts.Customer.Rentals;
using ThreeKnightStorage.Contracts.Customer.SupportTickets;
using ThreeKnightStorage.Contracts.Manager;
using ThreeKnightStorage.Contracts.Notifications;
using ThreeKnightStorage.Contracts.Operations;
using ThreeKnightStorage.Contracts.Staff;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Enums;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.BackgroundJobs;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;
using Xunit;

namespace ThreeKnightStorage.Tests;

public class NotificationServiceTests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private static ThreeKnightStorageDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase($"NotifTests_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static NotificationService CreateNotificationService(
        ThreeKnightStorageDbContext db,
        IRealtimeNotifier? realtime = null,
        NotificationSettings? settings = null) =>
        new(
            db,
            Options.Create(settings ?? new NotificationSettings()),
            realtime,
            NullLogger<NotificationService>.Instance);

    private static async Task<(
        User Admin,
        User Customer1,
        User Customer2,
        User SourceManager,
        User DestManager,
        User DestStaff,
        User OtherFacStaff,
        RentalAgreement Agreement)> SeedMultiFacilityNotificationScenarioAsync(
        ThreeKnightStorageDbContext db,
        bool includeActiveCustomer2AtFacility1 = false)
    {
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        var roleCust = new Role { Id = 1, Code = RoleConstants.Customer, DisplayName = "Customer" };
        var roleStaff = new Role { Id = 2, Code = RoleConstants.FacilityStaff, DisplayName = "Staff" };
        var roleMgr = new Role { Id = 3, Code = RoleConstants.FacilityManager, DisplayName = "Manager" };
        var roleAdmin = new Role { Id = 4, Code = RoleConstants.SystemAdministrator, DisplayName = "Admin" };
        db.Roles.AddRange(roleCust, roleStaff, roleMgr, roleAdmin);

        var admin = new User { Id = 1, Email = "admin@notif.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var cust1 = new User { Id = 10, Email = "cust1@notif.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var cust2 = new User { Id = 11, Email = "cust2@notif.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var inactiveCust = new User { Id = 12, Email = "inactive@notif.local", PasswordHash = "x", Status = UserStatus.Disabled.ToDbValue(), CreatedAt = now, UpdatedAt = now };
        var srcMgr = new User { Id = 20, Email = "srcmgr@notif.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var dstMgr = new User { Id = 30, Email = "dstmgr@notif.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var dstStaff = new User { Id = 31, Email = "dststaff@notif.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var dstExpiredStaff = new User { Id = 32, Email = "dstexpired@notif.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
        var otherStaff = new User { Id = 40, Email = "otherstaff@notif.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };

        db.Users.AddRange(admin, cust1, cust2, inactiveCust, srcMgr, dstMgr, dstStaff, dstExpiredStaff, otherStaff);
        db.UserRoles.AddRange(
            new UserRole { UserId = 1, RoleId = 4, GrantedAt = now },
            new UserRole { UserId = 10, RoleId = 1, GrantedAt = now },
            new UserRole { UserId = 11, RoleId = 1, GrantedAt = now },
            new UserRole { UserId = 12, RoleId = 1, GrantedAt = now },
            new UserRole { UserId = 20, RoleId = 3, GrantedAt = now },
            new UserRole { UserId = 30, RoleId = 3, GrantedAt = now },
            new UserRole { UserId = 31, RoleId = 2, GrantedAt = now },
            new UserRole { UserId = 32, RoleId = 2, GrantedAt = now },
            new UserRole { UserId = 40, RoleId = 2, GrantedAt = now });

        db.CustomerProfiles.AddRange(
            new CustomerProfile { UserId = 10, FullName = "Nguyen Van A", IdentityNumber = "079200001110", CreatedAt = now, UpdatedAt = now },
            new CustomerProfile { UserId = 11, FullName = "Tran Thi B", IdentityNumber = "079200001111", CreatedAt = now, UpdatedAt = now },
            new CustomerProfile { UserId = 12, FullName = "Inactive C", IdentityNumber = "079200001112", CreatedAt = now, UpdatedAt = now });

        db.EmployeeProfiles.AddRange(
            new EmployeeProfile { UserId = 1, EmployeeCode = "ADM-1", FullName = "Admin", HireDate = today, EmploymentStatus = EmploymentStatus.Active.ToDbValue(), CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 20, EmployeeCode = "MGR-HCM", FullName = "Manager HCM", HireDate = today, EmploymentStatus = EmploymentStatus.Active.ToDbValue(), CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 30, EmployeeCode = "MGR-HN", FullName = "Manager HN", HireDate = today, EmploymentStatus = EmploymentStatus.Active.ToDbValue(), CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 31, EmployeeCode = "STF-HN", FullName = "Staff HN", HireDate = today, EmploymentStatus = EmploymentStatus.Active.ToDbValue(), CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 32, EmployeeCode = "STF-HN-EXP", FullName = "Expired Staff HN", HireDate = today, EmploymentStatus = EmploymentStatus.Active.ToDbValue(), CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 40, EmployeeCode = "STF-DN", FullName = "Staff DN", HireDate = today, EmploymentStatus = EmploymentStatus.Active.ToDbValue(), CreatedAt = now, UpdatedAt = now });

        db.Facilities.AddRange(
            new Facility { Id = 1, Code = "HCM-01", Name = "Chi nhanh HCM", AddressLine = "123 Nguyen Hue", City = "Ho Chi Minh", Status = FacilityStatusConstants.Active, Timezone = TimezoneConstants.DefaultVietnam, CreatedAt = now, UpdatedAt = now },
            new Facility { Id = 2, Code = "HN-01", Name = "Chi nhanh Ha Noi", AddressLine = "456 Trang Tien", City = "Ha Noi", Status = FacilityStatusConstants.Active, Timezone = TimezoneConstants.DefaultVietnam, CreatedAt = now, UpdatedAt = now },
            new Facility { Id = 3, Code = "DN-01", Name = "Chi nhanh Da Nang", AddressLine = "789 Bach Dang", City = "Da Nang", Status = FacilityStatusConstants.Active, Timezone = TimezoneConstants.DefaultVietnam, CreatedAt = now, UpdatedAt = now });

        db.StaffFacilityAssignments.AddRange(
            new StaffFacilityAssignment { Id = 1, EmployeeId = 20, FacilityId = 1, AssignmentRole = RoleConstants.FacilityManager, StartsAt = now.AddDays(-10), AssignedBy = 1, CreatedAt = now },
            new StaffFacilityAssignment { Id = 2, EmployeeId = 30, FacilityId = 2, AssignmentRole = RoleConstants.FacilityManager, StartsAt = now.AddDays(-10), AssignedBy = 1, CreatedAt = now },
            new StaffFacilityAssignment { Id = 3, EmployeeId = 31, FacilityId = 2, AssignmentRole = RoleConstants.FacilityStaff, StartsAt = now.AddDays(-10), AssignedBy = 1, CreatedAt = now },
            new StaffFacilityAssignment { Id = 4, EmployeeId = 32, FacilityId = 2, AssignmentRole = RoleConstants.FacilityStaff, StartsAt = now.AddDays(-30), EndsAt = now.AddDays(-1), AssignedBy = 1, CreatedAt = now },
            new StaffFacilityAssignment { Id = 5, EmployeeId = 40, FacilityId = 3, AssignmentRole = RoleConstants.FacilityStaff, StartsAt = now.AddDays(-10), AssignedBy = 1, CreatedAt = now });

        db.UnitTypes.AddRange(
            new UnitType { Id = 1, Code = "S-DRY", Name = "Small Dry 3m2", WidthM = 1.5m, LengthM = 2m, HeightM = 2.5m, AreaM2 = 3m, VolumeM3 = 7.5m, IsActive = true, CreatedAt = now, UpdatedAt = now },
            new UnitType { Id = 2, Code = "M-SEAFOOD", Name = "Medium Seafood 6m2", WidthM = 2m, LengthM = 3m, HeightM = 2.5m, AreaM2 = 6m, VolumeM3 = 15m, IsActive = true, CreatedAt = now, UpdatedAt = now });

        db.PriceRanges.AddRange(
            new PriceRange { Id = 1, UnitTypeId = 1, MinMonthlyRate = 500_000m, MaxMonthlyRate = 2_000_000m, ValidFrom = today.AddDays(-30), CreatedBy = 1, CreatedAt = now },
            new PriceRange { Id = 2, UnitTypeId = 2, MinMonthlyRate = 1_000_000m, MaxMonthlyRate = 4_000_000m, ValidFrom = today.AddDays(-30), CreatedBy = 1, CreatedAt = now });

        db.FacilityRates.AddRange(
            new FacilityRate { Id = 1, FacilityId = 1, UnitTypeId = 1, MonthlyRate = 900_000m, DepositAmount = 900_000m, BookingFee = 50_000m, ValidFrom = today.AddDays(-30), CreatedBy = 1, CreatedAt = now },
            new FacilityRate { Id = 2, FacilityId = 2, UnitTypeId = 1, MonthlyRate = 950_000m, DepositAmount = 950_000m, BookingFee = 50_000m, ValidFrom = today.AddDays(-30), CreatedBy = 1, CreatedAt = now },
            new FacilityRate { Id = 3, FacilityId = 2, UnitTypeId = 2, MonthlyRate = 1_800_000m, DepositAmount = 1_800_000m, BookingFee = 100_000m, ValidFrom = today.AddDays(-30), CreatedBy = 1, CreatedAt = now });

        db.StorageUnits.AddRange(
            new StorageUnit { Id = 101, FacilityId = 1, UnitTypeId = 1, UnitCode = "HCM-A101", PhysicalStatus = StorageUnitStatusConstants.Occupied, IsListed = true, CreatedAt = now, UpdatedAt = now },
            new StorageUnit { Id = 201, FacilityId = 2, UnitTypeId = 1, UnitCode = "HN-B101", PhysicalStatus = StorageUnitStatusConstants.Available, IsListed = true, CreatedAt = now, UpdatedAt = now },
            new StorageUnit { Id = 202, FacilityId = 2, UnitTypeId = 2, UnitCode = "HN-B202", PhysicalStatus = StorageUnitStatusConstants.Available, IsListed = true, CreatedAt = now, UpdatedAt = now });

        db.PolicyVersions.Add(new PolicyVersion
        {
            Id = 1,
            PolicyType = "rental_terms",
            Version = "2026.2",
            Content = """{"minimum_months":1,"billing_cycle":"monthly","basic_cleaning_included":false}""",
            ValidFrom = today.AddDays(-30),
            CreatedBy = 1,
            CreatedAt = now
        });

        db.FeeRules.AddRange(
            new FeeRule
            {
                Id = 1,
                FacilityId = null,
                Code = OperationsConstants.CrossFacilityProcessingFeeCode,
                FeeType = FeeRuleTypeConstants.TransferProcessingFee,
                CalculationMethod = OperationsConstants.FlatCalculationMethod,
                Amount = 150_000m,
                Conditions = """{"scope":"cross_facility","reason":"Initial"}""",
                ValidFrom = today.AddDays(-30),
                IsActive = true,
                CreatedBy = 1,
                CreatedAt = now
            },
            new FeeRule
            {
                Id = 2,
                FacilityId = null,
                Code = $"{OperationsConstants.OldUnitCleaningFeeCodePrefix}1",
                FeeType = FeeRuleTypeConstants.CleaningFee,
                CalculationMethod = OperationsConstants.FlatCalculationMethod,
                Amount = 0m,
                Conditions = """{"scope":"old_unit_cleaning","unit_type_id":1,"reason":"Dry free"}""",
                ValidFrom = today.AddDays(-30),
                IsActive = true,
                CreatedBy = 1,
                CreatedAt = now
            });

        var agreement = new RentalAgreement
        {
            Id = 500,
            AgreementNo = "AGR-NOTIF-500",
            ReservationId = 400,
            CustomerId = 10,
            FacilityId = 1,
            PolicyVersionId = 1,
            StartDate = today.AddDays(-10),
            EndDate = today.AddDays(50),
            MonthlyRateSnapshot = 900_000m,
            DepositSnapshot = 900_000m,
            DepositBalance = 900_000m,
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
            Status = AllocationStatusConstants.Active,
            CreatedAt = now.AddDays(-10)
        });

        if (includeActiveCustomer2AtFacility1)
        {
            db.RentalAgreements.Add(new RentalAgreement
            {
                Id = 501,
                AgreementNo = "AGR-NOTIF-501",
                ReservationId = 401,
                CustomerId = 11,
                FacilityId = 2, // Customer 2 is at Facility 2 (Ha Noi)
                PolicyVersionId = 1,
                StartDate = today.AddDays(-10),
                EndDate = today.AddDays(50),
                MonthlyRateSnapshot = 950_000m,
                DepositSnapshot = 950_000m,
                DepositBalance = 950_000m,
                Status = RentalAgreementStatusConstants.Active,
                CheckedInAt = now.AddDays(-10),
                CreatedAt = now.AddDays(-10),
                UpdatedAt = now
            });
        }

        await db.SaveChangesAsync();
        return (admin, cust1, cust2, srcMgr, dstMgr, dstStaff, otherStaff, agreement);
    }

    [Fact]
    public async Task AdminPriceAndFeeUpdates_SuppressCustomerBroadcastsByDefault_AndStillNotifyInternalStaff()
    {
        await using var db = CreateDbContext();
        var data = await SeedMultiFacilityNotificationScenarioAsync(db, includeActiveCustomer2AtFacility1: true);
        var realtimeMock = new Mock<IRealtimeNotifier>();
        var defaultSettings = new NotificationSettings();
        var notifService = CreateNotificationService(db, realtimeMock.Object, defaultSettings);
        var ops = new BusinessOperationsService(db, notifService, Options.Create(defaultSettings));
        var effectiveDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(14);

        Assert.False(defaultSettings.NotifyCustomersOnRateChange);
        Assert.False(defaultSettings.NotifyCustomersOnFeeRuleChange);
        Assert.True(defaultSettings.NotifyCustomersOnPromotionLaunched);
        Assert.False(defaultSettings.ScopePromotionNotificationsToFacilityCustomersOnly);
        Assert.True(defaultSettings.ScopeRateNotificationsToFacilityCustomersOnly);
        Assert.True(defaultSettings.ScopeFeeNotificationsToFacilityCustomersOnly);

        // Close existing open-ended rate & processing fee up to effectiveDate before publishing new effective period
        await ops.UpsertRateAsync(new OperationsUpsertRateRequest
        {
            FacilityId = 1,
            UnitTypeId = 1,
            MonthlyRate = 900_000m,
            DepositAmount = 900_000m,
            BookingFee = 50_000m,
            ValidFrom = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-30),
            ValidTo = effectiveDate
        }, data.Admin.Id);

        await ops.UpsertRateAsync(new OperationsUpsertRateRequest
        {
            FacilityId = 1,
            UnitTypeId = 1,
            MonthlyRate = 1_050_000m,
            DepositAmount = 1_050_000m,
            BookingFee = 50_000m,
            ValidFrom = effectiveDate
        }, data.Admin.Id);

        await ops.UpsertTransferProcessingFeeAsync(new AdminUpsertTransferProcessingFeeRequest
        {
            Id = 1,
            Amount = 150_000m,
            ValidFrom = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-30),
            ValidTo = effectiveDate,
            Reason = "Chốt kỳ cũ trước khi điều chỉnh",
            IsActive = true
        }, data.Admin.Id);

        await ops.UpsertTransferProcessingFeeAsync(new AdminUpsertTransferProcessingFeeRequest
        {
            Amount = 220_000m,
            ValidFrom = effectiveDate,
            Reason = "Điều chỉnh chi phí vận hành",
            IsActive = true
        }, data.Admin.Id);

        Assert.Empty(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.PriceRateUpdated).ToListAsync());
        Assert.Empty(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.FeeRuleUpdated).ToListAsync());
        Assert.NotEmpty(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.PriceRateUpdatedInternal).ToListAsync());
        Assert.NotEmpty(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.FeeRuleUpdatedInternal).ToListAsync());
    }

    [Fact]
    public async Task AdminPriceAndFeeUpdates_WhenExplicitlyEnabledInConfig_RespectsScopingAndDeduplication()
    {
        await using var db = CreateDbContext();
        var data = await SeedMultiFacilityNotificationScenarioAsync(db, includeActiveCustomer2AtFacility1: true);
        var realtimeMock = new Mock<IRealtimeNotifier>();
        var settings = new NotificationSettings
        {
            NotifyCustomersOnRateChange = true,
            ScopeRateNotificationsToFacilityCustomersOnly = false,
            NotifyCustomersOnFeeRuleChange = true,
            ScopeFeeNotificationsToFacilityCustomersOnly = false
        };
        var notifService = CreateNotificationService(db, realtimeMock.Object, settings);
        var ops = new BusinessOperationsService(db, notifService, Options.Create(settings));
        var effectiveDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(14);
        var nextEffective = effectiveDate.AddDays(30);

        // Close existing open-ended rate on Facility 1 / UnitType 1 up to effectiveDate (no price change -> no alert)
        await ops.UpsertRateAsync(new OperationsUpsertRateRequest
        {
            FacilityId = 1,
            UnitTypeId = 1,
            MonthlyRate = 900_000m,
            DepositAmount = 900_000m,
            BookingFee = 50_000m,
            ValidFrom = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-30),
            ValidTo = effectiveDate
        }, data.Admin.Id);
        Assert.Empty(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.PriceRateUpdated).ToListAsync());

        // 1. Admin creates future FacilityRate for Facility 1 -> both active customers (10 & 11) receive notification with ValidFrom, inactive customer (12) does NOT
        await ops.UpsertRateAsync(new OperationsUpsertRateRequest
        {
            FacilityId = 1,
            UnitTypeId = 1,
            MonthlyRate = 1_050_000m,
            DepositAmount = 1_050_000m,
            BookingFee = 50_000m,
            ValidFrom = effectiveDate,
            ValidTo = nextEffective
        }, data.Admin.Id);

        var rateNotifications = await db.Notifications
            .Where(n => n.TemplateCode == NotificationTemplateCodes.PriceRateUpdated)
            .ToListAsync();
        Assert.Equal(2, rateNotifications.Count);
        Assert.DoesNotContain(rateNotifications, n => n.UserId == 12);
        var expectedDateStr = effectiveDate.ToString(settings.DateFormat);
        Assert.All(rateNotifications, n =>
        {
            Assert.Contains(expectedDateStr, n.Subject);
            Assert.Contains(expectedDateStr, n.Payload);
            Assert.Contains("Chi nhanh HCM", n.Payload);
        });
        realtimeMock.Verify(r => r.SendNotificationToUserAsync(10, It.Is<string>(s => s.Contains(expectedDateStr)), It.IsAny<string>(), It.IsAny<object?>()), Times.Once);
        realtimeMock.Verify(r => r.SendNotificationToUserAsync(11, It.Is<string>(s => s.Contains(expectedDateStr)), It.IsAny<string>(), It.IsAny<object?>()), Times.Once);

        // Repeating exact unchanged UpsertRate must NOT send duplicate notifications
        await ops.UpsertRateAsync(new OperationsUpsertRateRequest
        {
            FacilityId = 1,
            UnitTypeId = 1,
            MonthlyRate = 1_050_000m,
            DepositAmount = 1_050_000m,
            BookingFee = 50_000m,
            ValidFrom = effectiveDate,
            ValidTo = nextEffective
        }, data.Admin.Id);
        Assert.Equal(2, await db.Notifications.CountAsync(n => n.TemplateCode == NotificationTemplateCodes.PriceRateUpdated));

        // 2. Admin closes old processing fee ValidTo (no price change) -> no notification; then adds new processing fee effective futureDate -> notifies customers
        await ops.UpsertTransferProcessingFeeAsync(new AdminUpsertTransferProcessingFeeRequest
        {
            Id = 1,
            Amount = 150_000m,
            ValidFrom = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-30),
            ValidTo = effectiveDate,
            Reason = "Chốt kỳ cũ trước khi điều chỉnh",
            IsActive = true
        }, data.Admin.Id);
        Assert.Empty(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.FeeRuleUpdated).ToListAsync());

        await ops.UpsertTransferProcessingFeeAsync(new AdminUpsertTransferProcessingFeeRequest
        {
            Amount = 220_000m,
            ValidFrom = effectiveDate,
            Reason = "Điều chỉnh chi phí vận hành",
            IsActive = true
        }, data.Admin.Id);

        var feeNotifications = await db.Notifications
            .Where(n => n.TemplateCode == NotificationTemplateCodes.FeeRuleUpdated)
            .ToListAsync();
        Assert.Equal(2, feeNotifications.Count);
        Assert.All(feeNotifications, n =>
        {
            Assert.Contains(expectedDateStr, n.Subject);
            Assert.Contains("220", n.Payload);
            Assert.Contains("Điều chỉnh chi phí vận hành", n.Payload);
        });

        // 3. Configurable scoping (Zero hardcoding): setting ScopeRateNotificationsToFacilityCustomersOnly = true limits facility rate notice to facility 1's customer (User 10)
        var scopedSettings = new NotificationSettings
        {
            NotifyCustomersOnRateChange = true,
            ScopeRateNotificationsToFacilityCustomersOnly = true
        };
        var scopedNotifService = CreateNotificationService(db, realtimeMock.Object, scopedSettings);
        var scopedOps = new BusinessOperationsService(db, scopedNotifService, Options.Create(scopedSettings));

        await scopedOps.UpsertRateAsync(new OperationsUpsertRateRequest
        {
            FacilityId = 1,
            UnitTypeId = 1,
            MonthlyRate = 1_100_000m,
            ValidFrom = nextEffective
        }, data.Admin.Id);

        var scopedRows = await db.Notifications
            .Where(n => n.TemplateCode == NotificationTemplateCodes.PriceRateUpdated && n.Subject!.Contains(nextEffective.ToString(scopedSettings.DateFormat)))
            .ToListAsync();
        Assert.Single(scopedRows);
        Assert.Equal(10, scopedRows[0].UserId);
    }

    private static CustomerRentalService CreateTestRentalService(ThreeKnightStorageDbContext db, INotificationService notifService, IRealtimeNotifier realtimeNotifier, NotificationSettings settings) =>
        new(
            db,
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new JwtSettings { Secret = "NotifTestSecretKey_AtLeast32Chars!!", Issuer = "ThreeKnightStorage", Audience = "ThreeKnightStorage.Api" }),
            NullLogger<CustomerRentalService>.Instance,
            Options.Create(new RentalSettings { MaxTransfersPerAgreement = 2 }),
            Options.Create(new PaymentSettings { VietQr = new VietQrConfig { BankCode = "MB", AccountNo = "123", AccountName = "TEST", BaseUrl = "https://img" }, SePay = new SePayConfig { InvoicePrefix = "DH" } }),
            null, null, realtimeNotifier, notifService, Options.Create(settings));

    private static FacilityManagerService CreateTestManagerService(ThreeKnightStorageDbContext db, INotificationService notifService, IRealtimeNotifier realtimeNotifier, NotificationSettings settings) =>
        new(db, NullLogger<FacilityManagerService>.Instance, realtimeNotifier, notifService, Options.Create(settings));

    [Fact]
    public async Task CrossFacilityTransferLifecycle_NotifiesDestinationManagerAndStaff_PlusSourceManagerAndCustomer()
    {
        await using var db = CreateDbContext();
        var data = await SeedMultiFacilityNotificationScenarioAsync(db);
        var realtimeMock = new Mock<IRealtimeNotifier>();
        var settings = new NotificationSettings();
        var notifService = CreateNotificationService(db, realtimeMock.Object, settings);

        var rentals = CreateTestRentalService(db, notifService, realtimeMock.Object, settings);
        var manager = CreateTestManagerService(db, notifService, realtimeMock.Object, settings);

        var payments = new CustomerPaymentService(
            db,
            Mock.Of<IEmailService>(),
            Options.Create(new PaymentSettings { SePay = new SePayConfig { InvoicePrefix = "DH", ApiKey = "Key123456" }, VietQr = new VietQrConfig { BankCode = "MB", AccountNo = "123", AccountName = "TEST", BaseUrl = "https://img" } }),
            NullLogger<CustomerPaymentService>.Instance,
            Options.Create(new RentalSettings { MaxTransfersPerAgreement = 2 }),
            null,
            realtimeMock.Object,
            null,
            notifService,
            Options.Create(settings));

        var moveOut = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3);
        var moveIn = moveOut.AddDays(1);

        // 1. Customer requests cross-facility transfer from Facility 1 -> Facility 2 (Ha Noi)
        var transfer = await rentals.RequestUnitTransferAsync(
            data.Customer1.Id,
            data.Agreement.Id,
            new CreateTransferRequest(2, 2, moveOut, moveIn, "Chuyển công tác ra Hà Nội", AcceptFeeQuote: true));

        // Destination Facility 2 active Manager (30) AND Staff (31) MUST be notified; expired staff (32) and Facility 3 staff (40) MUST NOT!
        var destRequestNotifs = await db.Notifications
            .Where(n => n.TemplateCode == NotificationTemplateCodes.IncomingCrossFacilityTransferRequested)
            .ToListAsync();
        Assert.Equal([30L, 31L], destRequestNotifs.Select(n => n.UserId).OrderBy(id => id).ToArray());
        Assert.DoesNotContain(destRequestNotifs, n => n.UserId == 32 || n.UserId == 40);
        Assert.All(destRequestNotifs, n =>
        {
            Assert.Contains("Chi nhanh HCM", n.Payload);
            Assert.Contains("Chi nhanh Ha Noi", n.Payload);
            Assert.Contains("Nguyen Van A", n.Payload);
        });

        // Source Facility 1 Manager (20) receives approval needed alert
        Assert.Single(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.OutgoingTransferApprovalNeeded && n.UserId == 20).ToListAsync());
        realtimeMock.Verify(r => r.SendTransferRequestUpdateAsync(2, It.IsAny<object>()), Times.AtLeastOnce);
        realtimeMock.Verify(r => r.SendTransferRequestUpdateAsync(1, It.IsAny<object>()), Times.AtLeastOnce);

        // 2. Source Manager (20) approves transfer assigning HN-B202 (UnitId = 202)
        await manager.DecideTransferRequestAsync(transfer.Id, new ManagerDecideTransferRequest
        {
            Decision = ApprovalDecisionConstants.Approved,
            TargetUnitId = 202,
            ReviewNotes = "Duyệt chuyển ra Hà Nội"
        }, data.SourceManager.Id, isSystemAdmin: false);

        Assert.Single(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.TransferApprovedCustomer && n.UserId == data.Customer1.Id).ToListAsync());
        var destApprovedNotifs = await db.Notifications
            .Where(n => n.TemplateCode == NotificationTemplateCodes.IncomingCrossFacilityTransferApproved)
            .ToListAsync();
        Assert.Equal([30L, 31L], destApprovedNotifs.Select(n => n.UserId).OrderBy(id => id).ToArray());
        Assert.All(destApprovedNotifs, n => Assert.Contains("HN-B202", n.Payload));

        // 3. Payment succeeds via SePay webhook -> Transfer completes -> Destination Manager (30) & Staff (31) alerted unit is ready for handover
        var inv = await db.Invoices.SingleAsync(i => i.BillingPeriod == $"{TransferConstants.BillingPeriodPrefix}{transfer.Id}");
        await payments.ProcessSePayWebhookWithResultAsync(new SePayWebhookPayload
        {
            Id = 99001,
            TransferAmount = inv.TotalAmount,
            TransferType = "in",
            Content = $"DH{inv.Id}",
            ReferenceCode = "FT-NOTIF-001"
        });

        var destCompletedNotifs = await db.Notifications
            .Where(n => n.TemplateCode == NotificationTemplateCodes.IncomingCrossFacilityTransferCompleted)
            .ToListAsync();
        Assert.Equal([30L, 31L], destCompletedNotifs.Select(n => n.UserId).OrderBy(id => id).ToArray());
        Assert.All(destCompletedNotifs, n => Assert.Contains("HN-B202", n.Payload));
    }

    [Fact]
    public async Task InboxEndpoints_ListFilterMarkReadMarkAllRead_EnforcesOwnershipAndReadsLegacyPayloads()
    {
        await using var factory = new Phase3Group1WebFactory();
        await factory.SeedBaselineAsync();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ThreeKnightStorageDbContext>();
            var custUser = await db.Users.AsNoTracking().SingleAsync(u => u.Email == "cust1@test.local");
            var otherUser = await db.Users.AsNoTracking().SingleAsync(u => u.Email == "mgr1@test.local");
            var now = DateTimeOffset.UtcNow;
            db.Notifications.AddRange(
                new Notification
                {
                    Id = 101,
                    UserId = custUser.Id,
                    Channel = NotificationChannel.InApp.ToDbValue(),
                    TemplateCode = NotificationTemplateCodes.PriceRateUpdated,
                    Subject = "Giá mới áp dụng 15/12/2026",
                    Payload = """{"type":"price_rate_updated","message":"Áp dụng từ 15/12/2026","data":{"facilityId":1}}""",
                    Status = NotificationStatus.Sent.ToDbValue(),
                    ScheduledAt = now.AddMinutes(-5),
                    SentAt = now.AddMinutes(-5),
                    Attempts = 1,
                    CreatedAt = now.AddMinutes(-5)
                },
                new Notification
                {
                    Id = 102,
                    UserId = custUser.Id,
                    Channel = NotificationChannel.InApp.ToDbValue(),
                    TemplateCode = "rental_expiry_t7",
                    Subject = "Legacy body notification",
                    Payload = """{"body":"Hợp đồng sắp hết hạn trong 7 ngày","agreementId":1}""",
                    Status = NotificationStatus.Sent.ToDbValue(),
                    ScheduledAt = now.AddMinutes(-1),
                    SentAt = now.AddMinutes(-1),
                    Attempts = 1,
                    CreatedAt = now.AddMinutes(-1)
                },
                new Notification
                {
                    Id = 103,
                    UserId = otherUser.Id,
                    Channel = NotificationChannel.InApp.ToDbValue(),
                    TemplateCode = NotificationTemplateCodes.IncomingCrossFacilityTransferRequested,
                    Subject = "Other user alert",
                    Payload = """{"message":"Private"}""",
                    Status = NotificationStatus.Sent.ToDbValue(),
                    ScheduledAt = now,
                    SentAt = now,
                    Attempts = 1,
                    CreatedAt = now
                });
            await db.SaveChangesAsync();
        }

        var client = factory.CreateClient();

        // Anonymous rejected -> 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/notifications")).StatusCode);

        var custLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = "cust1@test.local", Password = "Pass@123" });
        custLogin.EnsureSuccessStatusCode();
        var custToken = (await custLogin.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(JsonOpts))!.Data!.AccessToken;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", custToken);

        // Unread count = 2
        var countResp = await client.GetFromJsonAsync<ApiResponse<UnreadCountDto>>("/api/notifications/unread-count", JsonOpts);
        Assert.Equal(2, countResp!.Data!.UnreadCount);

        // List inbox & verify legacy body extraction works
        var inboxResp = await client.GetFromJsonAsync<ApiResponse<NotificationInboxPageDto>>("/api/v1/notifications?pageNumber=1&pageSize=10", JsonOpts);
        Assert.Equal(2, inboxResp!.Data!.TotalCount);
        Assert.Equal(2, inboxResp.Data.UnreadCount);
        Assert.Contains(inboxResp.Data.Items, i => i.Id == 102 && i.Message == "Hợp đồng sắp hết hạn trong 7 ngày" && !i.IsRead);

        // Cannot mark another user's notification read -> 404
        var forbiddenMark = await client.PatchAsync("/api/notifications/103/read", null);
        Assert.Equal(HttpStatusCode.NotFound, forbiddenMark.StatusCode);

        // Mark 101 as read -> unread count becomes 1
        var markOne = await client.PatchAsync("/api/notifications/101/read", null);
        markOne.EnsureSuccessStatusCode();
        var countAfterOne = await client.GetFromJsonAsync<ApiResponse<UnreadCountDto>>("/api/notifications/unread-count", JsonOpts);
        Assert.Equal(1, countAfterOne!.Data!.UnreadCount);

        // UnreadOnly filter returns only 102
        var unreadOnlyResp = await client.GetFromJsonAsync<ApiResponse<NotificationInboxPageDto>>("/api/notifications?unreadOnly=true", JsonOpts);
        Assert.Single(unreadOnlyResp!.Data!.Items);
        Assert.Equal(102, unreadOnlyResp.Data.Items[0].Id);

        // Mark all as read -> MarkedCount = 1, UnreadCount = 0
        var markAll = await client.PatchAsync("/api/v1/notifications/read-all", null);
        markAll.EnsureSuccessStatusCode();
        var markAllData = await markAll.Content.ReadFromJsonAsync<ApiResponse<MarkAllNotificationsReadResultDto>>(JsonOpts);
        Assert.Equal(1, markAllData!.Data!.MarkedCount);

        var countAfterAll = await client.GetFromJsonAsync<ApiResponse<UnreadCountDto>>("/api/notifications/unread-count", JsonOpts);
        Assert.Equal(0, countAfterAll!.Data!.UnreadCount);
    }

    [Fact]
    public async Task CrossFacilityTransferRejectionAndCancellation_NotifiesCustomerAndDestinationStaff()
    {
        // A. Customer cancels a pending cross-facility transfer -> destination facility roles (30, 31) receive cancellation notice
        await using (var dbCancel = CreateDbContext())
        {
            var data = await SeedMultiFacilityNotificationScenarioAsync(dbCancel, includeActiveCustomer2AtFacility1: false);
            var settings = new NotificationSettings();
            var realtimeMock = new Mock<IRealtimeNotifier>();
            var notifService = CreateNotificationService(dbCancel, realtimeMock.Object, settings);
            var rentals = CreateTestRentalService(dbCancel, notifService, realtimeMock.Object, settings);
            var moveOut = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3);

            var transfer = await rentals.RequestUnitTransferAsync(
                data.Customer1.Id,
                data.Agreement.Id,
                new CreateTransferRequest(2, 2, moveOut, moveOut.AddDays(1), "Tạm hoãn chuyển", AcceptFeeQuote: true));

            await rentals.CancelTransferRequestAsync(data.Customer1.Id, transfer.Id);

            var destCancelNotifs = await dbCancel.Notifications
                .Where(n => n.TemplateCode == NotificationTemplateCodes.IncomingCrossFacilityTransferCancelled)
                .ToListAsync();
            Assert.Equal([30L, 31L], destCancelNotifs.Select(n => n.UserId).OrderBy(id => id).ToArray());
        }

        // B. Source Manager rejects a cross-facility transfer -> customer (10) AND destination facility roles (30, 31) notified
        await using (var dbReject = CreateDbContext())
        {
            var data = await SeedMultiFacilityNotificationScenarioAsync(dbReject, includeActiveCustomer2AtFacility1: false);
            var settings = new NotificationSettings();
            var realtimeMock = new Mock<IRealtimeNotifier>();
            var notifService = CreateNotificationService(dbReject, realtimeMock.Object, settings);
            var rentals = CreateTestRentalService(dbReject, notifService, realtimeMock.Object, settings);
            var manager = CreateTestManagerService(dbReject, notifService, realtimeMock.Object, settings);
            var moveOut = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3);

            var transfer = await rentals.RequestUnitTransferAsync(
                data.Customer1.Id,
                data.Agreement.Id,
                new CreateTransferRequest(2, 2, moveOut, moveOut.AddDays(1), "Xin chuyển ra Hà Nội", AcceptFeeQuote: true));

            await manager.DecideTransferRequestAsync(transfer.Id, new ManagerDecideTransferRequest
            {
                Decision = ApprovalDecisionConstants.Rejected,
                ReviewNotes = "Kho đang bảo trì hệ thống lạnh"
            }, data.SourceManager.Id, isSystemAdmin: false);

            var custReject = await dbReject.Notifications
                .Where(n => n.TemplateCode == NotificationTemplateCodes.TransferRejectedCustomer && n.UserId == data.Customer1.Id)
                .ToListAsync();
            Assert.Single(custReject);
            Assert.Contains("Kho đang bảo trì hệ thống lạnh", custReject[0].Payload);

            var destRejectNotifs = await dbReject.Notifications
                .Where(n => n.TemplateCode == NotificationTemplateCodes.IncomingCrossFacilityTransferRejected)
                .ToListAsync();
            Assert.Equal([30L, 31L], destRejectNotifs.Select(n => n.UserId).OrderBy(id => id).ToArray());
        }
    }

    [Fact]
    public async Task PayOsTransferWebhook_AndTransferExpiryWorker_NotifyExpectedRecipients()
    {
        // A. PayOS webhook settles transfer invoice -> Destination Facility Manager (30) & Staff (31) receive IncomingCrossFacilityTransferCompleted
        await using (var dbPayOs = CreateDbContext())
        {
            var data = await SeedMultiFacilityNotificationScenarioAsync(dbPayOs, includeActiveCustomer2AtFacility1: false);
            var realtimeMock = new Mock<IRealtimeNotifier>();
            var settings = new NotificationSettings();
            var notifService = CreateNotificationService(dbPayOs, realtimeMock.Object, settings);

            var payOsConfig = new PayOsConfig
            {
                ClientId = "test-client",
                ApiKey = "test-api-key",
                ChecksumKey = "test-checksum-key",
                ReturnUrl = "https://app.test/return",
                CancelUrl = "https://app.test/cancel"
            };
            var paymentOptions = Options.Create(new PaymentSettings
            {
                DefaultProvider = PaymentConstants.ProviderPayOs,
                PayOs = payOsConfig,
                VietQr = new VietQrConfig { BankCode = "MB", AccountNo = "123", AccountName = "TEST", BaseUrl = "https://img" },
                SePay = new SePayConfig { InvoicePrefix = "DH", ApiKey = "Key123456" }
            });

            var payOsMock = new Mock<IPayOsGateway>();
            payOsMock.Setup(g => g.VerifyWebhookSignature(It.IsAny<JsonElement>(), It.IsAny<string>())).Returns(true);
            payOsMock.Setup(g => g.CreatePaymentLinkAsync(It.IsAny<PayOsCreatePaymentRequest>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((PayOsCreatePaymentRequest req, CancellationToken _) => new PayOsCreatePaymentResult(
                    OrderCode: req.OrderCode,
                    PaymentLinkId: $"link-{req.OrderCode}",
                    CheckoutUrl: $"https://pay.payos.vn/web/{req.OrderCode}",
                    QrCode: "000201010212",
                    Bin: "970422",
                    AccountNumber: "123",
                    AccountName: "TEST",
                    Amount: req.Amount,
                    Description: req.Description,
                    Status: "PENDING"));

            var rentals = CreateTestRentalService(dbPayOs, notifService, realtimeMock.Object, settings);
            var manager = CreateTestManagerService(dbPayOs, notifService, realtimeMock.Object, settings);
            var payments = new CustomerPaymentService(
                dbPayOs,
                Mock.Of<IEmailService>(),
                paymentOptions,
                NullLogger<CustomerPaymentService>.Instance,
                Options.Create(new RentalSettings { MaxTransfersPerAgreement = 2 }),
                null,
                realtimeMock.Object,
                payOsMock.Object,
                notifService,
                Options.Create(settings));

            var moveOut = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3);
            var transfer = await rentals.RequestUnitTransferAsync(
                data.Customer1.Id,
                data.Agreement.Id,
                new CreateTransferRequest(2, 2, moveOut, moveOut.AddDays(1), "PayOS cross transfer", AcceptFeeQuote: true));

            await manager.DecideTransferRequestAsync(transfer.Id, new ManagerDecideTransferRequest
            {
                Decision = ApprovalDecisionConstants.Approved,
                TargetUnitId = 202
            }, data.SourceManager.Id, isSystemAdmin: false);

            var inv = await dbPayOs.Invoices.SingleAsync(i => i.BillingPeriod == $"{TransferConstants.BillingPeriodPrefix}{transfer.Id}");
            var checkout = await payments.CreateCheckoutAsync(data.Customer1.Id, new CreateCheckoutRequest
            {
                InvoiceId = inv.Id,
                PaymentMethod = PaymentConstants.MethodPayOs
            });
            var orderCode = JsonDocument.Parse(
                (await dbPayOs.Payments.AsNoTracking().SingleAsync(p => p.Id == checkout.PaymentId)).Metadata!)
                .RootElement.GetProperty("OrderCode").GetInt64();

            var payOsWebhookJson = JsonSerializer.SerializeToElement(new
            {
                code = PayOsConstants.SuccessCode,
                desc = "success",
                success = true,
                data = new
                {
                    orderCode,
                    amount = (long)inv.TotalAmount,
                    description = $"DH{inv.Id}",
                    reference = $"PAYOS-REF-{inv.Id}",
                    paymentLinkId = $"link-{orderCode}",
                    code = PayOsConstants.SuccessCode
                },
                signature = "mock-valid-sig"
            });

            var result = await payments.ProcessPayOsWebhookAsync(payOsWebhookJson);
            Assert.True(result.Processed);

            var destCompletedNotifs = await dbPayOs.Notifications
                .Where(n => n.TemplateCode == NotificationTemplateCodes.IncomingCrossFacilityTransferCompleted)
                .ToListAsync();
            Assert.Equal([30L, 31L], destCompletedNotifs.Select(n => n.UserId).OrderBy(id => id).ToArray());
            Assert.All(destCompletedNotifs, n => Assert.Contains("HN-B202", n.Payload));
        }

        // B. TransferExpiryWorker expires unpaid hold -> Customer receives TransferExpiredCustomer + Destination roles receive Cancelled
        await using (var dbExp = CreateDbContext())
        {
            var data = await SeedMultiFacilityNotificationScenarioAsync(dbExp, includeActiveCustomer2AtFacility1: false);
            var settings = new NotificationSettings();
            var realtimeMock = new Mock<IRealtimeNotifier>();
            var notifService = CreateNotificationService(dbExp, realtimeMock.Object, settings);

            var services = new ServiceCollection();
            services.AddSingleton(dbExp);
            services.AddSingleton<INotificationService>(notifService);
            services.AddSingleton(Options.Create(settings));
            services.AddSingleton(realtimeMock.Object);
            using var provider = services.BuildServiceProvider();

            var expiredTransfer = new UnitTransferRequest
            {
                AgreementId = data.Agreement.Id,
                FromUnitId = 101,
                RequestedFacilityId = 2,
                RequestedUnitTypeId = 2,
                ToUnitId = 202,
                RequestedEffectiveDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2),
                MoveOutDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2),
                MoveInDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3),
                Reason = "Expired transfer hold test",
                Status = TransferRequestStatusConstants.PendingPayment,
                RequestedBy = data.Customer1.Id,
                ReviewedBy = data.SourceManager.Id,
                ReviewedAt = DateTimeOffset.UtcNow.AddHours(-2),
                CreatedAt = DateTimeOffset.UtcNow.AddHours(-3)
            };
            dbExp.UnitTransferRequests.Add(expiredTransfer);
            await dbExp.SaveChangesAsync();

            var worker = new TransferExpiryWorker(
                provider.GetRequiredService<IServiceScopeFactory>(),
                Options.Create(new RentalSettings { TransferUnpaidHoldMinutes = 30 }),
                NullLogger<TransferExpiryWorker>.Instance);

            await worker.RunSweepAsync();

            Assert.Single(await dbExp.Notifications
                .Where(n => n.TemplateCode == NotificationTemplateCodes.TransferExpiredCustomer && n.UserId == data.Customer1.Id)
                .ToListAsync());
            var destCancel = await dbExp.Notifications
                .Where(n => n.TemplateCode == NotificationTemplateCodes.IncomingCrossFacilityTransferCancelled)
                .ToListAsync();
            Assert.Equal([30L, 31L], destCancel.Select(n => n.UserId).OrderBy(id => id).ToArray());
        }
    }

    [Fact]
    public async Task AllOtherFlows_PaymentPromotionMoveOutInspectionRefundAndTickets_PersistAndPushNotifications()
    {
        await using var db = CreateDbContext();
        var data = await SeedMultiFacilityNotificationScenarioAsync(db, includeActiveCustomer2AtFacility1: true);
        var realtimeMock = new Mock<IRealtimeNotifier>();
        var settings = new NotificationSettings();
        var notifService = CreateNotificationService(db, realtimeMock.Object, settings);

        // Seed additional Facility 1 Staff (21) and available Unit (102) for Check-in / Reassign / MoveOut / Ticket tests
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var staffRoleId = (await db.Roles.SingleAsync(r => r.Code == RoleConstants.FacilityStaff)).Id;
        db.Users.Add(new User { Id = 21, Email = "stf-hcm@test.local", PasswordHash = "x", Status = UserStatus.Active.ToDbValue(), CreatedAt = now, UpdatedAt = now });
        db.UserRoles.Add(new UserRole { UserId = 21, RoleId = staffRoleId, GrantedAt = now });
        db.EmployeeProfiles.Add(new EmployeeProfile { UserId = 21, EmployeeCode = "STF-HCM", FullName = "Staff HCM", HireDate = today, EmploymentStatus = EmploymentStatus.Active.ToDbValue(), CreatedAt = now, UpdatedAt = now });
        db.StaffFacilityAssignments.Add(new StaffFacilityAssignment { Id = 6, EmployeeId = 21, FacilityId = 1, AssignmentRole = RoleConstants.FacilityStaff, StartsAt = now.AddDays(-5), AssignedBy = 1, CreatedAt = now });
        db.StorageUnits.Add(new StorageUnit { Id = 102, FacilityId = 1, UnitTypeId = 1, UnitCode = "HCM-A102", PhysicalStatus = StorageUnitStatusConstants.Available, IsListed = true, CreatedAt = now, UpdatedAt = now });

        var reservation = new Reservation
        {
            Id = 500,
            ReservationCode = "RSV-NOTIF-500",
            CustomerId = data.Customer1.Id,
            FacilityId = 1,
            UnitTypeId = 1,
            FacilityRateId = 1,
            StartDate = today.AddDays(1),
            EndDate = today.AddMonths(1),
            MonthlyRateSnapshot = 900_000m,
            DepositSnapshot = 900_000m,
            BookingFeeSnapshot = 50_000m,
            QuotedTotal = 1_850_000m,
            HoldUntil = now.AddHours(1),
            Status = ReservationStatusConstants.AwaitingDeposit,
            CreatedAt = now,
            UpdatedAt = now
        };
        var rsvInvoice = new Invoice
        {
            Id = 500,
            InvoiceNo = "INV-RSV-500",
            CustomerId = data.Customer1.Id,
            ReservationId = 500,
            Currency = PaymentConstants.CurrencyVnd,
            SubtotalAmount = 1_850_000m,
            TotalAmount = 1_850_000m,
            PaidAmount = 0m,
            Status = InvoiceStatusConstants.Open,
            BillingPeriod = "DEPOSIT",
            IssueDate = today,
            DueDate = today,
            CreatedAt = now,
            UpdatedAt = now
        };
        var rsvPayment = new Payment
        {
            Id = 500,
            CustomerId = data.Customer1.Id,
            TargetInvoiceId = 500,
            Amount = 1_850_000m,
            Currency = PaymentConstants.CurrencyVnd,
            Method = PaymentConstants.MethodPayOs,
            Provider = PaymentConstants.ProviderPayOs,
            IdempotencyKey = "PAYOS-RSV-500",
            Status = PaymentConstants.StatusPending,
            Metadata = JsonSerializer.Serialize(new { OrderCode = 500123L, PaymentLinkId = "link-500" }),
            CreatedAt = now,
            UpdatedAt = now
        };
        var pendingRefund = new Refund
        {
            Id = 600,
            PaymentId = 500,
            AgreementId = data.Agreement.Id,
            Amount = 900_000m,
            Currency = PaymentConstants.CurrencyVnd,
            Provider = PaymentConstants.ProviderPayOs,
            IdempotencyKey = "REF-600",
            Reason = "Hoàn cọc trả kho",
            Status = RefundStatusConstants.Pending,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Reservations.Add(reservation);
        db.Invoices.Add(rsvInvoice);
        db.Payments.Add(rsvPayment);
        db.Refunds.Add(pendingRefund);
        await db.SaveChangesAsync();

        // 1. Flow 1: PayOS Reservation payment settles -> Customer receives PaymentConfirmed & Facility 1 (20, 21) receives FacilityReservationPaid
        var payOsMock = new Mock<IPayOsGateway>();
        payOsMock.Setup(g => g.VerifyWebhookSignature(It.IsAny<JsonElement>(), It.IsAny<string>())).Returns(true);
        var paymentOptions = Options.Create(new PaymentSettings
        {
            DefaultProvider = PaymentConstants.ProviderPayOs,
            PayOs = new PayOsConfig { ClientId = "c", ApiKey = "k", ChecksumKey = "s", ReturnUrl = "https://a", CancelUrl = "https://b" },
            VietQr = new VietQrConfig { BankCode = "MB", AccountNo = "123", AccountName = "TEST", BaseUrl = "https://img" },
            SePay = new SePayConfig { InvoicePrefix = "DH", ApiKey = "Key123456" }
        });
        var payments = new CustomerPaymentService(
            db, Mock.Of<IEmailService>(), paymentOptions, NullLogger<CustomerPaymentService>.Instance,
            Options.Create(new RentalSettings()), null, realtimeMock.Object, payOsMock.Object, notifService, Options.Create(settings));

        var rsvWebhook = JsonSerializer.SerializeToElement(new
        {
            code = PayOsConstants.SuccessCode,
            desc = "success",
            success = true,
            data = new { orderCode = 500123L, amount = 1850000L, description = "DH500", reference = "PAYOS-RSV-REF", code = PayOsConstants.SuccessCode },
            signature = "sig"
        });
        var payRes = await payments.ProcessPayOsWebhookAsync(rsvWebhook);
        Assert.True(payRes.Processed);
        Assert.Single(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.PaymentConfirmed && n.UserId == data.Customer1.Id).ToListAsync());
        var facRsvNotifs = await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.FacilityReservationPaid).ToListAsync();
        Assert.Equal([20L, 21L], facRsvNotifs.Select(n => n.UserId).OrderBy(x => x).ToArray());

        // 2. Flow 4: Business Operations launches Promotion -> Notifies ALL active Customers (PromotionLaunched) AND ALL active Managers & Staff (PromotionLaunchedInternal)
        var ops = new BusinessOperationsService(db, notifService, Options.Create(settings));
        await ops.CreatePromotionAsync(new OperationsCreatePromotionRequest
        {
            Code = "TET2027",
            Name = "Ưu đãi đầu xuân",
            DiscountType = PromotionDiscountTypeConstants.Percentage,
            DiscountValue = 15m,
            ValidFrom = now,
            ValidTo = now.AddDays(30),
            IsActive = true
        }, data.Admin.Id);
        var promoCustNotifs = await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.PromotionLaunched).ToListAsync();
        Assert.Equal([10L, 11L], promoCustNotifs.Select(n => n.UserId).OrderBy(x => x).ToArray());
        var promoStaffNotifs = await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.PromotionLaunchedInternal).ToListAsync();
        Assert.Equal([20L, 21L, 30L, 31L, 32L, 40L], promoStaffNotifs.Select(n => n.UserId).OrderBy(x => x).ToArray());

        // 3. Flow 7: Support Ticket lifecycle (Created -> Assigned to Staff -> Closed)
        var custTickets = new CustomerSupportTicketService(db, notifService, Options.Create(settings));
        var manager = CreateTestManagerService(db, notifService, realtimeMock.Object, settings);
        var ticketSummary = await custTickets.CreateTicketAsync(data.Customer1.Id, new CreateSupportTicketRequest(
            FacilityId: 1,
            AgreementId: data.Agreement.Id,
            StorageUnitId: 101,
            Category: TicketCategoryConstants.Access,
            Priority: TicketPriorityConstants.High,
            Subject: "Kẹt ổ khóa kho A101",
            Description: "Không mở được chốt khóa"));
        var ticketCreatedNotifs = await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.SupportTicketCreatedFacility).ToListAsync();
        Assert.Equal([20L, 21L], ticketCreatedNotifs.Select(n => n.UserId).OrderBy(x => x).ToArray());

        await manager.AssignTicketStaffAsync(ticketSummary.Id, new ManagerAssignTicketStaffRequest { EmployeeId = 21 }, data.SourceManager.Id, false);
        Assert.Single(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.SupportTicketAssignedStaff && n.UserId == 21).ToListAsync());

        await manager.CloseTicketAsync(ticketSummary.Id, data.SourceManager.Id, false);
        Assert.Single(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.SupportTicketResolvedCustomer && n.UserId == data.Customer1.Id).ToListAsync());

        // 4. Flow 3, 5 & 6: Unit Reassign (while Active) -> Move-out Request -> Assign Inspection -> Lock Access -> Refund Approved
        await manager.ReassignAgreementUnitAsync(data.Agreement.Id, new ManagerReassignUnitRequest { NewStorageUnitId = 102, Reason = "Bảo trì kho cũ" }, data.SourceManager.Id, false);
        Assert.Single(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.UnitReassignedCustomer && n.UserId == data.Customer1.Id).ToListAsync());

        var rentals = CreateTestRentalService(db, notifService, realtimeMock.Object, settings);
        await rentals.RequestMoveOutAsync(data.Customer1.Id, data.Agreement.Id, new RequestMoveOutRequest(today.AddDays(5), "Chuyển kho"));
        var moveOutNotifs = await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.MoveOutRequestedFacility).ToListAsync();
        Assert.Equal([20L, 21L], moveOutNotifs.Select(n => n.UserId).OrderBy(x => x).ToArray());

        await manager.AssignMoveOutInspectionAsync(new ManagerAssignInspectionRequest { AgreementId = data.Agreement.Id, EmployeeId = 21 }, data.SourceManager.Id, false);
        Assert.Single(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.MoveOutInspectionAssignedStaff && n.UserId == 21).ToListAsync());

        var staffSvc = new FacilityStaffService(db, paymentOptions, realtimeMock.Object, null, null, notifService, Options.Create(settings));
        await staffSvc.LockAgreementAccessV1Async(21, data.Agreement.Id, new LockAccessRequest("Quá hạn thanh toán 5 ngày"));
        Assert.Single(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.AccessLockedOverdue && n.UserId == data.Customer1.Id).ToListAsync());

        await manager.DecideRefundApprovalAsync(pendingRefund.Id, new ManagerDecideRefundApprovalRequest { Decision = ApprovalDecisionConstants.Approved, OverrideAmount = 900_000m }, data.SourceManager.Id, false);
        Assert.Single(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.RefundDecidedCustomer && n.UserId == data.Customer1.Id).ToListAsync());
    }

    [Fact]
    public async Task CreateAndActivatePromotion_NotifiesAllManagersStaffAndCustomers_IncludingFacilityScoped()
    {
        await using var db = CreateDbContext();
        var data = await SeedMultiFacilityNotificationScenarioAsync(db, includeActiveCustomer2AtFacility1: false);
        var realtimeMock = new Mock<IRealtimeNotifier>();
        var settings = new NotificationSettings();
        var notifService = CreateNotificationService(db, realtimeMock.Object, settings);
        var ops = new BusinessOperationsService(db, notifService, Options.Create(settings));
        var now = DateTimeOffset.UtcNow;

        // 1. Active facility-scoped promotion (Facility 1: "Chi nhanh HCM")
        // -> broadcasts to ALL active customers (10, 11; NOT disabled 12) and ALL active managers & staff (20, 30, 31, 32, 40)
        await ops.CreatePromotionAsync(new OperationsCreatePromotionRequest
        {
            Code = "HCM15OFF",
            Name = "Ưu đãi khai trương HCM",
            DiscountType = PromotionDiscountTypeConstants.Percentage,
            DiscountValue = 15m,
            ValidFrom = now,
            ValidTo = now.AddDays(30),
            IsActive = true,
            Rules =
            [
                new OperationsCreatePromotionRuleRequest
                {
                    RuleType = PromotionRuleTypeConstants.Facility,
                    Operator = OperationsConstants.EqualOperator,
                    RuleValue = "1"
                }
            ]
        }, data.Admin.Id);

        var custNotifs = await db.Notifications
            .Where(n => n.TemplateCode == NotificationTemplateCodes.PromotionLaunched)
            .ToListAsync();
        Assert.Equal([10L, 11L], custNotifs.Select(n => n.UserId).OrderBy(x => x).ToArray());
        Assert.All(custNotifs, n =>
        {
            Assert.Contains("HCM15OFF", n.Subject);
            Assert.Contains("15%", n.Payload);
            Assert.Contains("Chi nhanh HCM", n.Payload);
        });

        var internalNotifs = await db.Notifications
            .Where(n => n.TemplateCode == NotificationTemplateCodes.PromotionLaunchedInternal)
            .ToListAsync();
        Assert.Equal([20L, 30L, 31L, 32L, 40L], internalNotifs.Select(n => n.UserId).OrderBy(x => x).ToArray());
        Assert.All(internalNotifs, n => Assert.Contains("Chi nhanh HCM", n.Payload));

        // Real-time SignalR push was sent to all 7 active recipients (2 customers + 5 managers/staff)
        realtimeMock.Verify(
            r => r.SendNotificationToUserAsync(It.IsAny<long>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<object?>()),
            Times.Exactly(7));

        // 2. Inactive draft promotion does NOT notify until activated
        var draft = await ops.CreatePromotionAsync(new OperationsCreatePromotionRequest
        {
            Code = "DRAFT20",
            Name = "Ưu đãi nháp",
            DiscountType = PromotionDiscountTypeConstants.Fixed,
            DiscountValue = 200_000m,
            ValidFrom = now,
            ValidTo = now.AddDays(30),
            IsActive = false
        }, data.Admin.Id);

        Assert.Equal(2, await db.Notifications.CountAsync(n => n.TemplateCode == NotificationTemplateCodes.PromotionLaunched));
        Assert.Equal(5, await db.Notifications.CountAsync(n => n.TemplateCode == NotificationTemplateCodes.PromotionLaunchedInternal));

        await ops.UpdatePromotionStatusAsync(draft.Id, new OperationsUpdatePromotionStatusRequest { IsActive = true }, data.Admin.Id);

        Assert.Equal(4, await db.Notifications.CountAsync(n => n.TemplateCode == NotificationTemplateCodes.PromotionLaunched));
        Assert.Equal(10, await db.Notifications.CountAsync(n => n.TemplateCode == NotificationTemplateCodes.PromotionLaunchedInternal));
    }
}
