using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Auth;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Operations;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Enums;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;
using Xunit;

namespace ThreeKnightStorage.Tests;

public sealed class BusinessOperationsRoleSeparationTests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private static ThreeKnightStorageDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase($"OpsSplit_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    [Fact]
    public async Task PricingPolicyAndPromotionChanges_NotifyAllActiveManagersAndStaff_AndSuppressDefaultCustomerPricingBroadcasts()
    {
        await using var db = CreateDbContext();
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        db.Roles.AddRange(
            new Role { Id = 1, Code = RoleConstants.Customer, DisplayName = "Customer" },
            new Role { Id = 2, Code = RoleConstants.FacilityStaff, DisplayName = "Staff" },
            new Role { Id = 3, Code = RoleConstants.FacilityManager, DisplayName = "Manager" },
            new Role { Id = 4, Code = RoleConstants.SystemAdministrator, DisplayName = "Admin" },
            new Role { Id = 5, Code = RoleConstants.BusinessOperationsManager, DisplayName = "Operations" });

        db.Users.AddRange(
            new User { Id = 1, Email = "ops@test.local", PasswordHash = "x", Status = UserStatus.Active.ToDbValue(), CreatedAt = now, UpdatedAt = now },
            new User { Id = 10, Email = "cust@test.local", PasswordHash = "x", Status = UserStatus.Active.ToDbValue(), CreatedAt = now, UpdatedAt = now },
            new User { Id = 20, Email = "mgr.hcm@test.local", PasswordHash = "x", Status = UserStatus.Active.ToDbValue(), CreatedAt = now, UpdatedAt = now },
            new User { Id = 21, Email = "stf.hcm@test.local", PasswordHash = "x", Status = UserStatus.Active.ToDbValue(), CreatedAt = now, UpdatedAt = now },
            new User { Id = 30, Email = "mgr.hn@test.local", PasswordHash = "x", Status = UserStatus.Active.ToDbValue(), CreatedAt = now, UpdatedAt = now },
            new User { Id = 31, Email = "stf.hn@test.local", PasswordHash = "x", Status = UserStatus.Active.ToDbValue(), CreatedAt = now, UpdatedAt = now },
            new User { Id = 32, Email = "stf.locked@test.local", PasswordHash = "x", Status = UserStatus.Locked.ToDbValue(), CreatedAt = now, UpdatedAt = now });

        db.UserRoles.AddRange(
            new UserRole { UserId = 1, RoleId = 5, GrantedAt = now },
            new UserRole { UserId = 10, RoleId = 1, GrantedAt = now },
            new UserRole { UserId = 20, RoleId = 3, GrantedAt = now },
            new UserRole { UserId = 21, RoleId = 2, GrantedAt = now },
            new UserRole { UserId = 30, RoleId = 3, GrantedAt = now },
            new UserRole { UserId = 31, RoleId = 2, GrantedAt = now },
            new UserRole { UserId = 32, RoleId = 2, GrantedAt = now });

        db.Facilities.AddRange(
            new Facility { Id = 1, Code = "HCM-01", Name = "Kho HCM", AddressLine = "123 Le Loi", City = "HCM", Status = FacilityStatusConstants.Active, Timezone = TimezoneConstants.DefaultVietnam, CreatedAt = now, UpdatedAt = now },
            new Facility { Id = 2, Code = "HN-01", Name = "Kho Ha Noi", AddressLine = "456 Trang Tien", City = "HN", Status = FacilityStatusConstants.Active, Timezone = TimezoneConstants.DefaultVietnam, CreatedAt = now, UpdatedAt = now });

        db.UnitTypes.Add(new UnitType { Id = 1, Code = "S-DRY", Name = "Small Dry 3m2", WidthM = 1.5m, LengthM = 2m, HeightM = 2.5m, AreaM2 = 3m, VolumeM3 = 7.5m, IsActive = true, CreatedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync();

        var realtimeMock = new Mock<IRealtimeNotifier>();
        var settings = new NotificationSettings();
        var notifSvc = new NotificationService(db, Options.Create(settings), realtimeMock.Object);
        var ops = new BusinessOperationsService(db, notifSvc, Options.Create(settings));

        // 1. PriceRange is decommissioned -> throws Forbidden even for Business Operations Manager
        var effective = today.AddDays(10);
        await Assert.ThrowsAsync<ThreeKnightStorage.Domain.Exceptions.AppForbiddenException>(() =>
            ops.UpsertPriceRangeAsync(new OperationsUpsertPriceRangeRequest
            {
                UnitTypeId = 1,
                MinMonthlyRate = 600_000m,
                MaxMonthlyRate = 1_800_000m,
                ValidFrom = effective
            }, actorUserId: 1));

        // 2. FacilityRate created directly (with ZERO PriceRange rows!) -> notifies ALL active Managers & Staff (20, 21, 30, 31) internally; does NOT auto-notify Customer (10) by default
        await ops.UpsertRateAsync(new OperationsUpsertRateRequest
        {
            FacilityId = 1,
            UnitTypeId = 1,
            MonthlyRate = 1_100_000m,
            DepositAmount = 1_100_000m,
            BookingFee = 50_000m,
            ValidFrom = effective
        }, actorUserId: 1);

        Assert.Empty(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.PriceRateUpdated && n.UserId == 10).ToListAsync());
        var rateInternalNotifs = await db.Notifications
            .Where(n => n.TemplateCode == NotificationTemplateCodes.PriceRateUpdatedInternal)
            .ToListAsync();
        Assert.Equal([20L, 21L, 30L, 31L], rateInternalNotifs.Select(n => n.UserId).OrderBy(x => x).ToArray());

        // 3. FeeRule updated -> notifies ALL active Managers & Staff (20, 21, 30, 31) internally; does NOT auto-notify Customer (10) by default
        await ops.UpsertTransferProcessingFeeAsync(new AdminUpsertTransferProcessingFeeRequest
        {
            Amount = 180_000m,
            ValidFrom = effective,
            Reason = "Điều chỉnh phí xử lý Q1",
            IsActive = true
        }, actorUserId: 1);

        Assert.Empty(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.FeeRuleUpdated && n.UserId == 10).ToListAsync());
        var feeInternalNotifs = await db.Notifications
            .Where(n => n.TemplateCode == NotificationTemplateCodes.FeeRuleUpdatedInternal)
            .ToListAsync();
        Assert.Equal([20L, 21L, 30L, 31L], feeInternalNotifs.Select(n => n.UserId).OrderBy(x => x).ToArray());

        // 4a. PolicyVersion published with default NotifyCustomers (false) -> notifies Managers & Staff internally only
        var defaultPolicyRequest = new OperationsCreatePolicyRequest
        {
            PolicyType = OperationsConstants.PolicyTypeDeposit,
            Version = "2026.2",
            Content = """{"deposit_months":1}""",
            ValidFrom = effective
        };
        Assert.False(defaultPolicyRequest.NotifyCustomers);
        await ops.CreatePolicyAsync(defaultPolicyRequest, actorUserId: 1);
        Assert.Empty(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.PolicyVersionPublishedCustomer && n.UserId == 10).ToListAsync());

        // 4b. PolicyVersion published with explicit NotifyCustomers = true -> notifies Customer (10) AND ALL active Managers & Staff (20, 21, 30, 31)
        await ops.CreatePolicyAsync(new OperationsCreatePolicyRequest
        {
            PolicyType = OperationsConstants.PolicyTypeOverdue,
            Version = "2026.3",
            Content = """{"grace_days":3,"late_fee_percent":150}""",
            ValidFrom = effective,
            NotifyCustomers = true
        }, actorUserId: 1);

        Assert.Single(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.PolicyVersionPublishedCustomer && n.UserId == 10).ToListAsync());
        var policyInternalNotifs = await db.Notifications
            .Where(n => n.TemplateCode == NotificationTemplateCodes.PolicyVersionPublishedInternal)
            .ToListAsync();
        Assert.Equal([20L, 21L, 30L, 31L], policyInternalNotifs.Select(n => n.UserId).Distinct().OrderBy(x => x).ToArray());

        // 5. Promotion launched -> notifies ALL active Managers & Staff (20, 21, 30, 31) internally; does NOT auto-notify Customer (10) by default
        await ops.CreatePromotionAsync(new OperationsCreatePromotionRequest
        {
            Code = "WAIVE2026",
            Name = "Miễn giảm phí mùa cao điểm",
            DiscountType = PromotionDiscountTypeConstants.Fixed,
            DiscountValue = 150_000m,
            ValidFrom = now,
            ValidTo = now.AddDays(30),
            IsActive = true
        }, actorUserId: 1);

        Assert.Empty(await db.Notifications.Where(n => n.TemplateCode == NotificationTemplateCodes.PromotionLaunched && n.UserId == 10).ToListAsync());
        var promoInternalNotifs = await db.Notifications
            .Where(n => n.TemplateCode == NotificationTemplateCodes.PromotionLaunchedInternal)
            .ToListAsync();
        Assert.Equal([20L, 21L, 30L, 31L], promoInternalNotifs.Select(n => n.UserId).OrderBy(x => x).ToArray());
    }

    [Fact]
    public async Task StrictFiveRoleSeparation_AdminVsBusinessOperationsVsFacilityManager_HttpPipeline()
    {
        await using var factory = new Phase3Group1WebFactory();
        await factory.SeedBaselineAsync();

        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ThreeKnightStorageDbContext>();
            var pwHash = BCrypt.Net.BCrypt.HashPassword("Pass@123");
            var adminRole = new Role { Id = 4, Code = RoleConstants.SystemAdministrator, DisplayName = "System Administrator" };
            var opsRole = new Role { Id = 5, Code = RoleConstants.BusinessOperationsManager, DisplayName = "Business Operations Manager" };
            var adminUser = new User { Id = 99, Email = "admin.split@test.local", PhoneNumber = "0909000099", PasswordHash = pwHash, Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
            var opsUser = new User { Id = 98, Email = "ops.split@test.local", PhoneNumber = "0909000098", PasswordHash = pwHash, Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now };
            db.Roles.AddRange(adminRole, opsRole);
            db.Users.AddRange(adminUser, opsUser);
            db.UserRoles.AddRange(
                new UserRole { UserId = 99, RoleId = 4, GrantedAt = now },
                new UserRole { UserId = 98, RoleId = 5, GrantedAt = now });
            var existingFac1Rates = await db.FacilityRates.Where(r => r.FacilityId == 1 && r.UnitTypeId == 1 && r.ValidTo == null).ToListAsync();
            foreach (var r in existingFac1Rates) r.ValidTo = today.AddDays(15);
            await db.SaveChangesAsync();
        }

        var client = factory.CreateClient();

        async Task<string> LoginAsync(string email)
        {
            var resp = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = email, Password = "Pass@123" });
            resp.EnsureSuccessStatusCode();
            return (await resp.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(JsonOpts))!.Data!.AccessToken;
        }

        var adminToken = await LoginAsync("admin.split@test.local");
        var opsToken = await LoginAsync("ops.split@test.local");
        var mgrToken = await LoginAsync("mgr1@test.local");

        // 1. System Administrator: CAN read users, read facilities (for assignment), assign business_operations_manager role;
        //    FORBIDDEN on operations policies, price-ranges, creating facilities, system reports, and manager transfer approvals!
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/admin/facilities")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/operations/policies")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/operations/reports/system")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/admin/facilities", new
        {
            code = "ADM-FORBID",
            name = "Blocked Facility",
            addressLine = "1 Test",
            city = "HCM",
            timezone = TimezoneConstants.DefaultVietnam,
            status = FacilityStatusConstants.Active
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/manager/facilities/1/transfer-requests")).StatusCode);

        // 2. Business Operations Manager: CAN set facility rates directly (no price ranges), approve rate changes,
        //    manage policies, facilities, system reports & CSV export;
        //    FORBIDDEN on Admin users/audit AND Facility Manager branch transfer approval!
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opsToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/audit-logs")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/manager/facilities/1/transfer-requests")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/operations/price-ranges")).StatusCode);

        var directRateResp = await client.PutAsJsonAsync("/api/operations/pricing/rates", new OperationsUpsertRateRequest
        {
            FacilityId = 1,
            UnitTypeId = 1,
            MonthlyRate = 3_000_000m,
            DepositAmount = 3_000_000m,
            BookingFee = 50_000m,
            ValidFrom = today.AddDays(15)
        });
        directRateResp.EnsureSuccessStatusCode();

        var policyResp = await client.PostAsJsonAsync("/api/operations/policies", new OperationsCreatePolicyRequest
        {
            PolicyType = OperationsConstants.PolicyTypeDeposit,
            Version = "2026.9",
            Content = """{"deposit_months":1,"refundable":true}""",
            ValidFrom = today.AddDays(10),
            NotifyCustomers = true
        });
        policyResp.EnsureSuccessStatusCode();

        var reportResp = await client.GetFromJsonAsync<ApiResponse<OperationsSystemReportDto>>("/api/operations/reports/system", JsonOpts);
        Assert.NotNull(reportResp?.Data);
        Assert.NotEmpty(reportResp!.Data!.FacilityPerformance);

        var csvResp = await client.GetAsync("/api/operations/reports/system/export");
        csvResp.EnsureSuccessStatusCode();
        Assert.Equal("text/csv", csvResp.Content.Headers.ContentType?.MediaType);
        var csvText = await csvResp.Content.ReadAsStringAsync();
        Assert.Contains("Section,Code,Name,Status", csvText);

        // 3. Facility Manager: CAN view own facility rates/policies & submit rate change proposals for Operations approval;
        //    FORBIDDEN on direct rate mutation, creating PolicyVersion, approving rate changes, and unassigned Facility 2 proposals!
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", mgrToken);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/operations/price-ranges")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/operations/policies")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/manager/facilities/1/pricing/rates")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/operations/policies", new OperationsCreatePolicyRequest
        {
            PolicyType = OperationsConstants.PolicyTypeRenewal,
            Version = "2026.x",
            Content = """{"grace_days":5}""",
            ValidFrom = today.AddDays(10)
        })).StatusCode);

        // Facility Manager attempting direct rate mutation on own Facility 1 -> 403 Forbidden
        var mgrDirectRate = await client.PutAsJsonAsync("/api/manager/facilities/1/pricing/rates", new OperationsUpsertRateRequest
        {
            FacilityId = 1,
            UnitTypeId = 1,
            MonthlyRate = 1_200_000m,
            DepositAmount = 1_200_000m,
            BookingFee = 50_000m,
            ValidFrom = today.AddDays(20)
        });
        Assert.Equal(HttpStatusCode.Forbidden, mgrDirectRate.StatusCode);

        // Facility Manager submits a rate change proposal with full reason for Facility 1 -> 200 OK (pending)
        var mgrProposal = await client.PostAsJsonAsync("/api/manager/facilities/1/pricing/rate-change-requests", new CreateRateChangeRequestDto
        {
            FacilityId = 1,
            UnitTypeId = 1,
            ProposedMonthlyRate = 1_250_000m,
            ProposedDepositAmount = 1_250_000m,
            ProposedBookingFee = 60_000m,
            ValidFrom = today.AddDays(20),
            Reason = "Chi phí vận hành điều hòa và giá thuê khu vực tăng 15% trong quý tới."
        });
        mgrProposal.EnsureSuccessStatusCode();
        var createdProposal = (await mgrProposal.Content.ReadFromJsonAsync<ApiResponse<OperationsRateChangeRequestDto>>(JsonOpts))!.Data!;
        Assert.Equal(RateChangeRequestConstants.Pending, createdProposal.Status);

        // Facility Manager cannot self-approve -> 403 Forbidden
        var mgrSelfApprove = await client.PostAsJsonAsync($"/api/operations/pricing/rate-change-requests/{createdProposal.Id}/approve", new ApproveRateChangeRequestDto());
        Assert.Equal(HttpStatusCode.Forbidden, mgrSelfApprove.StatusCode);

        // Facility Manager proposing rate change on unassigned Facility 2 -> 403 Forbidden
        var mgrProposalOtherFacility = await client.PostAsJsonAsync("/api/manager/facilities/2/pricing/rate-change-requests", new CreateRateChangeRequestDto
        {
            FacilityId = 2,
            UnitTypeId = 1,
            ProposedMonthlyRate = 1_200_000m,
            ProposedDepositAmount = 1_200_000m,
            ProposedBookingFee = 50_000m,
            ValidFrom = today.AddDays(20),
            Reason = "Đề xuất thử truy cập trái phép sang cơ sở chưa được phân công."
        });
        Assert.Equal(HttpStatusCode.Forbidden, mgrProposalOtherFacility.StatusCode);

        // Business Operations Manager approves the proposal -> rate applied atomically
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opsToken);
        var opsApprove = await client.PostAsJsonAsync($"/api/operations/pricing/rate-change-requests/{createdProposal.Id}/approve", new ApproveRateChangeRequestDto
        {
            ReviewNote = "Đã kiểm tra mặt bằng chi phí, đồng ý áp dụng."
        });
        opsApprove.EnsureSuccessStatusCode();
        var approvedDto = (await opsApprove.Content.ReadFromJsonAsync<ApiResponse<OperationsRateChangeRequestDto>>(JsonOpts))!.Data!;
        Assert.Equal(RateChangeRequestConstants.Approved, approvedDto.Status);
        Assert.NotNull(approvedDto.AppliedRateId);
    }
}
