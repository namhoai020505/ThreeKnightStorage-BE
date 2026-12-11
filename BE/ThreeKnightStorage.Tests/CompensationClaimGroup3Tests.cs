using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using ThreeKnightStorage.Contracts.Auth;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Compensation;
using ThreeKnightStorage.Controllers;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;

namespace ThreeKnightStorage.Tests;

public class CompensationClaimGroup3Tests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private static ThreeKnightStorageDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase($"CompClaimG3_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static async Task SeedCoreDataAsync(ThreeKnightStorageDbContext db, DateTimeOffset now)
    {
        db.Users.AddRange(
            new User { Id = 100, Email = "cust1@g3.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new User { Id = 101, Email = "cust2@g3.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new User { Id = 200, Email = "staff1@g3.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new User { Id = 201, Email = "staff2@g3.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new User { Id = 300, Email = "mgr1@g3.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new User { Id = 301, Email = "mgr2@g3.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now });

        db.CustomerProfiles.AddRange(
            new CustomerProfile { UserId = 100, FullName = "Nguyễn Văn A", CreatedAt = now, UpdatedAt = now },
            new CustomerProfile { UserId = 101, FullName = "Trần Thị B", CreatedAt = now, UpdatedAt = now });

        db.EmployeeProfiles.AddRange(
            new EmployeeProfile { UserId = 200, EmployeeCode = "STF-1", FullName = "Nhân viên Kho 1", EmploymentStatus = EmploymentStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 201, EmployeeCode = "STF-2", FullName = "Nhân viên Kho 2", EmploymentStatus = EmploymentStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 300, EmployeeCode = "MGR-1", FullName = "Quản lý Kho 1", EmploymentStatus = EmploymentStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new EmployeeProfile { UserId = 301, EmployeeCode = "MGR-2", FullName = "Quản lý Kho 2", EmploymentStatus = EmploymentStatusConstants.Active, CreatedAt = now, UpdatedAt = now });

        db.Facilities.AddRange(
            new Facility { Id = 1, Code = "HCM-1", Name = "Thu Duc Hub", AddressLine = "1 Vo Van Ngan", City = "HCM", Timezone = TimezoneConstants.DefaultVietnam, Status = FacilityStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
            new Facility { Id = 2, Code = "HN-1", Name = "Cau Giay Hub", AddressLine = "2 Xuan Thuy", City = "HN", Timezone = TimezoneConstants.DefaultVietnam, Status = FacilityStatusConstants.Active, CreatedAt = now, UpdatedAt = now });

        db.StorageUnits.AddRange(
            new StorageUnit { Id = 10, FacilityId = 1, UnitTypeId = 1, UnitCode = "F1-A01", PhysicalStatus = StorageUnitStatusConstants.Occupied, CreatedAt = now, UpdatedAt = now },
            new StorageUnit { Id = 20, FacilityId = 2, UnitTypeId = 1, UnitCode = "F2-B01", PhysicalStatus = StorageUnitStatusConstants.Occupied, CreatedAt = now, UpdatedAt = now });

        db.StaffFacilityAssignments.AddRange(
            new StaffFacilityAssignment { Id = 1, EmployeeId = 200, FacilityId = 1, AssignmentRole = StaffAssignmentRoles.FacilityStaff, StartsAt = now.AddDays(-30) },
            new StaffFacilityAssignment { Id = 2, EmployeeId = 201, FacilityId = 2, AssignmentRole = StaffAssignmentRoles.FacilityStaff, StartsAt = now.AddDays(-30) },
            new StaffFacilityAssignment { Id = 3, EmployeeId = 300, FacilityId = 1, AssignmentRole = StaffAssignmentRoles.FacilityManager, StartsAt = now.AddDays(-30) },
            new StaffFacilityAssignment { Id = 4, EmployeeId = 301, FacilityId = 2, AssignmentRole = StaffAssignmentRoles.FacilityManager, StartsAt = now.AddDays(-30) });

        // Note: Intentionally 0 Payment rows — compensation claims are completely independent of refunds/payments!
        db.RentalAgreements.AddRange(
            new RentalAgreement
            {
                Id = 500, AgreementNo = "AGR-G3-500", ReservationId = 1, CustomerId = 100, FacilityId = 1, PolicyVersionId = 1,
                StartDate = DateOnly.FromDateTime(now.AddDays(-20).UtcDateTime),
                EndDate = DateOnly.FromDateTime(now.AddDays(40).UtcDateTime),
                MonthlyRateSnapshot = 1_000_000m, DepositSnapshot = 1_000_000m, DepositBalance = 1_000_000m,
                Status = RentalAgreementStatusConstants.Active, CheckedInAt = now.AddDays(-20), CreatedAt = now, UpdatedAt = now
            },
            new RentalAgreement
            {
                Id = 501, AgreementNo = "AGR-G3-501", ReservationId = 2, CustomerId = 101, FacilityId = 2, PolicyVersionId = 1,
                StartDate = DateOnly.FromDateTime(now.AddDays(-10).UtcDateTime),
                EndDate = DateOnly.FromDateTime(now.AddDays(50).UtcDateTime),
                MonthlyRateSnapshot = 1_200_000m, DepositSnapshot = 1_200_000m, DepositBalance = 1_200_000m,
                Status = RentalAgreementStatusConstants.Active, CheckedInAt = now.AddDays(-10), CreatedAt = now, UpdatedAt = now
            });

        db.UnitAllocations.AddRange(
            new UnitAllocation
            {
                Id = 1, AgreementId = 500, StorageUnitId = 10,
                AllocationKind = AllocationKindConstants.Rental,
                AllocationStartDate = DateOnly.FromDateTime(now.AddDays(-20).UtcDateTime),
                AllocationEndDate = DateOnly.FromDateTime(now.AddDays(40).UtcDateTime),
                Status = AllocationStatusConstants.Active, CreatedAt = now
            },
            new UnitAllocation
            {
                Id = 2, AgreementId = 501, StorageUnitId = 20,
                AllocationKind = AllocationKindConstants.Rental,
                AllocationStartDate = DateOnly.FromDateTime(now.AddDays(-10).UtcDateTime),
                AllocationEndDate = DateOnly.FromDateTime(now.AddDays(50).UtcDateTime),
                Status = AllocationStatusConstants.Active, CreatedAt = now
            });

        db.SupportTickets.AddRange(
            new SupportTicket
            {
                Id = 700, TicketNo = "TCK-G3-700", FacilityId = 1, CustomerId = 100, AgreementId = 500, StorageUnitId = 10,
                Category = "maintenance", Priority = "high", Subject = "Dột trần kho F1-A01", Description = "Nước thấm vào thùng hàng",
                Status = "open", CreatedAt = now, UpdatedAt = now
            },
            new SupportTicket
            {
                Id = 701, TicketNo = "TCK-G3-701", FacilityId = 2, CustomerId = 101, AgreementId = 501, StorageUnitId = 20,
                Category = "maintenance", Priority = "high", Subject = "Ticket khách khác", Description = "Khác cơ sở",
                Status = "open", CreatedAt = now, UpdatedAt = now
            });

        db.StoredItems.AddRange(
            new StoredItem
            {
                Id = 800, AgreementId = 500, ItemName = "Laptop Dell XPS (chưa xác minh)", Category = "electronics",
                Quantity = 2, EstimatedValue = 25_000_000m, RiskClassification = "high_value",
                DeclarationSource = StoredItemDeclarationSourceConstants.CustomerDeclared,
                VerificationStatus = StoredItemVerificationStatusConstants.Unverified,
                DeclaredAt = now.AddDays(-5), UpdatedAt = now.AddDays(-5)
            },
            new StoredItem
            {
                Id = 801, AgreementId = 500, ItemName = "Thùng tài liệu kế toán (đã xác minh)", Category = "documents",
                Quantity = 3, EstimatedValue = 500_000m, RiskClassification = "standard",
                DeclarationSource = StoredItemDeclarationSourceConstants.CustomerDeclared,
                VerificationStatus = StoredItemVerificationStatusConstants.Verified,
                VerifiedBy = 200, VerifiedAt = now.AddDays(-19),
                DeclaredAt = now.AddDays(-20), UpdatedAt = now.AddDays(-19)
            });

        db.Invoices.AddRange(
            new Invoice
            {
                Id = 900, InvoiceNo = "INV-G3-900", CustomerId = 100, AgreementId = 500,
                IssueDate = DateOnly.FromDateTime(now.UtcDateTime), DueDate = DateOnly.FromDateTime(now.AddDays(7).UtcDateTime),
                Currency = "VND", SubtotalAmount = 1_000_000m, TotalAmount = 1_000_000m, PaidAmount = 0m,
                Status = "open", CreatedAt = now, UpdatedAt = now
            },
            new Invoice
            {
                Id = 901, InvoiceNo = "INV-G3-901", CustomerId = 101, AgreementId = 501,
                IssueDate = DateOnly.FromDateTime(now.UtcDateTime), DueDate = DateOnly.FromDateTime(now.AddDays(7).UtcDateTime),
                Currency = "VND", SubtotalAmount = 1_200_000m, TotalAmount = 1_200_000m, PaidAmount = 0m,
                Status = "open", CreatedAt = now, UpdatedAt = now
            });

        db.Inspections.Add(new Inspection
        {
            Id = 600, FacilityId = 1, AgreementId = 500, StorageUnitId = 10, InspectedBy = 200,
            InspectionType = InspectionTypeConstants.Incident, Status = InspectionStatusConstants.Completed,
            OverallCondition = "damaged", Summary = "Kiểm tra thấm nước trần kho", InspectedAt = now, CreatedAt = now
        });

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task CreateClaim_AllowsUnverifiedAndClaimOnlyItems_CapturesSnapshot_AndStaysSeparateFromRefundsAndChargeProposals()
    {
        await using var db = CreateDbContext();
        var now = DateTimeOffset.UtcNow;
        await SeedCoreDataAsync(db, now);
        var service = new CompensationClaimService(db);

        // Request 50,000,000 VND even though deposit/rent is 1,000,000 VND and 0 Payments exist.
        // Includes an UNVERIFIED stored item, a VERIFIED stored item, AND an undeclared claim-only item.
        var created = await service.CreateClaimAsync(100, new CreateCompensationClaimRequest(
            AgreementId: 500,
            TicketId: 700,
            Title: "Hư hỏng hàng hóa do dột mái kho F1-A01",
            IncidentDescription: "Sau cơn mưa tối qua nước chảy từ trần làm ướt thùng laptop và hộp giày.",
            IncidentOccurredAt: now.AddHours(-6),
            RequestedAmount: 50_000_000m,
            Items:
            [
                new CreateCompensationClaimItemInput(StoredItemId: 800, ItemName: null, Category: null, QuantityClaimed: 1, DamageDescription: "Ướt mainboard", RequestedItemAmount: 20_000_000m),
                new CreateCompensationClaimItemInput(StoredItemId: 801, ItemName: null, Category: null, QuantityClaimed: 2, DamageDescription: "Ẩm bìa hồ sơ", RequestedItemAmount: 300_000m),
                new CreateCompensationClaimItemInput(StoredItemId: null, ItemName: "Hộp giày da chưa khai báo trước", Category: "personal", QuantityClaimed: 1, DamageDescription: "Mốc ẩm", RequestedItemAmount: 2_000_000m)
            ],
            Evidences:
            [
                new AddCompensationClaimEvidenceRequest(
                    DocumentType: CompensationEvidenceDocumentTypeConstants.Photo,
                    Title: "Ảnh trần kho bị dột",
                    FileName: "roof-leak.jpg",
                    MimeType: "image/jpeg",
                    ObjectUrl: "/uploads/claims/roof-leak.jpg",
                    FileSizeBytes: 245_000,
                    Description: "Chụp ngay khi mở cửa ô kho")
            ]));

        Assert.StartsWith("CLM-", created.ClaimNo);
        Assert.Equal(CompensationClaimStatusConstants.Submitted, created.Status);
        Assert.Equal(1, created.FacilityId);
        Assert.Equal(10, created.StorageUnitId); // auto-resolved from active UnitAllocation
        Assert.Equal(700, created.TicketId);
        Assert.Equal(50_000_000m, created.RequestedAmount); // exact manual amount, NOT sum of items (22.3M) and NOT capped by rent/deposit (1M)
        Assert.Null(created.AssessedAmount);
        Assert.Null(created.OffsetAmount);
        Assert.Null(created.CashPayoutAmount);
        Assert.Equal(CompensationOffsetConsentStatusConstants.None, created.OffsetConsentStatus);

        Assert.True(created.HasUnverifiedItems);
        Assert.Equal(2, created.UnverifiedItemsCount); // stored item 800 (unverified) + claim-only item
        Assert.Equal(3, created.Items.Count);
        Assert.Contains(created.Items, i => i.StoredItemId == 800 && i.VerificationStatusSnapshot == "unverified");
        Assert.Contains(created.Items, i => i.StoredItemId == 801 && i.VerificationStatusSnapshot == "verified");
        Assert.Contains(created.Items, i => i.StoredItemId == null && i.ItemSource == "claim_only" && i.VerificationStatusSnapshot == "unverified");
        Assert.Contains("Laptop Dell XPS (chưa xác minh)", created.StoredItemsSnapshotJson);
        Assert.Single(created.Evidences);

        // Strictly separate from core.refunds and core.ticket_charge_proposals
        Assert.Equal(0, await db.Refunds.CountAsync());
        Assert.Equal(0, await db.TicketChargeProposals.CountAsync());

        // Immutable audit entry with unescaped Vietnamese text
        Assert.Single(created.AuditTrail);
        Assert.Equal(AuditActionConstants.Create, created.AuditTrail[0].Action);
        Assert.Equal(RoleConstants.Customer, created.AuditTrail[0].ActorRole);
        Assert.Contains("50000000", created.AuditTrail[0].NewValuesJson);

        // Deleting the underlying StoredItem later must preserve the claim item's immutable snapshot
        var trackedItem = await db.StoredItems.FirstAsync(i => i.Id == 800);
        var linkedClaimItem = await db.CompensationClaimItems.FirstAsync(ci => ci.StoredItemId == 800);
        db.StoredItems.Remove(trackedItem);
        await db.SaveChangesAsync();

        var reloaded = await service.GetCustomerClaimDetailAsync(100, created.Id);
        var preserved = reloaded.Items.Single(i => i.Id == linkedClaimItem.Id);
        Assert.Null(preserved.StoredItemId);
        Assert.Equal("Laptop Dell XPS (chưa xác minh)", preserved.ItemNameSnapshot);
        Assert.Equal(25_000_000m, preserved.DeclaredEstimatedValueSnapshot);
    }

    [Fact]
    public async Task ManualAmounts_AreNeverAutoCalculated_OrCapped_AndCashPayoutRemainsNull()
    {
        await using var db = CreateDbContext();
        var now = DateTimeOffset.UtcNow;
        await SeedCoreDataAsync(db, now);
        var service = new CompensationClaimService(db);

        // Customer omits RequestedAmount -> MUST stay NULL (never auto-summed from StoredItem 25M or RequestedItemAmount 18M)
        var created = await service.CreateClaimAsync(100, new CreateCompensationClaimRequest(
            AgreementId: 500,
            Title: "Yêu cầu kiểm tra thiệt hại chưa định giá",
            IncidentDescription: "Chờ kỹ thuật kiểm tra bo mạch laptop rồi mới xác định số tiền.",
            RequestedAmount: null,
            Items:
            [
                new CreateCompensationClaimItemInput(StoredItemId: 800, ItemName: null, Category: null, QuantityClaimed: 1, RequestedItemAmount: 18_000_000m)
            ]));

        Assert.Null(created.RequestedAmount);
        Assert.Null(created.AssessedAmount);
        Assert.Null(created.OffsetProposedAmount);
        Assert.Null(created.OffsetAmount);
        Assert.Null(created.CashPayoutAmount);

        // Manager cannot queue awaiting_final_approval without manually providing AssessedAmount
        var missingAmtEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.AssessClaimAsync(300, created.Id, new AssessCompensationClaimRequest(
                RootCauseSummary: "Rò rỉ ống thoát nước mái",
                LiabilityFinding: CompensationLiabilityFindingConstants.FacilityFault,
                AssessedAmount: null,
                ReadyForFinalApproval: true)));
        Assert.Equal(CompensationClaimErrors.AssessedAmountRequiredForFinalQueue.Code, missingAmtEx.Error.Code);

        // Manager saves draft assessment with manual 77,777,777 VND (no cap, no formula) + proposed offset 1,000,000 VND
        var assessed = await service.AssessClaimAsync(300, created.Id, new AssessCompensationClaimRequest(
            RootCauseSummary: "Rò rỉ ống thoát nước điều hòa thuộc hạ tầng kho",
            LiabilityFinding: CompensationLiabilityFindingConstants.FacilityFault,
            AssessmentNotes: "Đánh giá thủ công theo hóa đơn sửa chữa thực tế",
            AssessedAmount: 77_777_777m,
            OffsetProposedAmount: 1_000_000m,
            OffsetTargetInvoiceId: 900,
            ReadyForFinalApproval: false));

        Assert.Equal(CompensationClaimStatusConstants.UnderAssessment, assessed.Status);
        Assert.Null(assessed.RequestedAmount);
        Assert.Equal(77_777_777m, assessed.AssessedAmount);
        Assert.Equal(1_000_000m, assessed.OffsetProposedAmount);
        Assert.Null(assessed.OffsetAmount); // NOT consented yet!
        Assert.Equal(CompensationOffsetConsentStatusConstants.PendingCustomerConsent, assessed.OffsetConsentStatus);
        Assert.Null(assessed.CashPayoutAmount); // NEVER auto-computed as 77,777,777 - 1,000,000!
    }

    [Fact]
    public async Task OffsetConsentWorkflow_RequiresExplicitCustomerConsent_SupportsDecline_AndResetsOnReassessment()
    {
        await using var db = CreateDbContext();
        var now = DateTimeOffset.UtcNow;
        await SeedCoreDataAsync(db, now);
        var service = new CompensationClaimService(db);

        var claim = await service.CreateClaimAsync(100, new CreateCompensationClaimRequest(
            AgreementId: 500,
            Title: "Bồi thường ẩm mốc",
            IncidentDescription: "Hư hỏng thùng hàng do ẩm tường",
            RequestedAmount: 5_000_000m));

        // Cannot consent before Manager proposes an offset
        var noOffsetEx = await Assert.ThrowsAsync<AppConflictException>(() =>
            service.RespondOffsetConsentAsync(100, claim.Id, new RespondCompensationOffsetConsentRequest(Consent: true)));
        Assert.Equal(CompensationClaimErrors.OffsetNotProposed.Code, noOffsetEx.Error.Code);

        // Reject offset > assessedAmount
        var exceedsEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.AssessClaimAsync(300, claim.Id, new AssessCompensationClaimRequest(
                RootCauseSummary: "Ẩm tường",
                LiabilityFinding: CompensationLiabilityFindingConstants.SharedFault,
                AssessedAmount: 3_000_000m,
                OffsetProposedAmount: 3_500_000m)));
        Assert.Equal(CompensationClaimErrors.OffsetExceedsAssessedAmount.Code, exceedsEx.Error.Code);

        // Reject invoice belonging to another customer/agreement
        var wrongInvEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.AssessClaimAsync(300, claim.Id, new AssessCompensationClaimRequest(
                RootCauseSummary: "Ẩm tường",
                LiabilityFinding: CompensationLiabilityFindingConstants.FacilityFault,
                AssessedAmount: 3_000_000m,
                OffsetProposedAmount: 1_000_000m,
                OffsetTargetInvoiceId: 901)));
        Assert.Equal(CompensationClaimErrors.InvoiceAgreementMismatch.Code, wrongInvEx.Error.Code);

        // Manager proposes offset 1,000,000 VND against INV-G3-900
        await service.AssessClaimAsync(300, claim.Id, new AssessCompensationClaimRequest(
            RootCauseSummary: "Thấm tường ngoài do nứt ron",
            LiabilityFinding: CompensationLiabilityFindingConstants.FacilityFault,
            AssessedAmount: 3_000_000m,
            OffsetProposedAmount: 1_000_000m,
            OffsetTargetInvoiceId: 900,
            ReadyForFinalApproval: false));

        // Customer declines first -> offsetAmount stays NULL
        var declined = await service.RespondOffsetConsentAsync(100, claim.Id, new RespondCompensationOffsetConsentRequest(
            Consent: false,
            Note: "Tôi muốn nhận toàn bộ bằng chuyển khoản"));
        Assert.Equal(CompensationOffsetConsentStatusConstants.Declined, declined.OffsetConsentStatus);
        Assert.Null(declined.OffsetAmount);
        Assert.NotNull(declined.OffsetConsentedAt);
        Assert.Equal(100, declined.OffsetConsentedBy);

        // Duplicate response rejected
        var dupEx = await Assert.ThrowsAsync<AppConflictException>(() =>
            service.RespondOffsetConsentAsync(100, claim.Id, new RespondCompensationOffsetConsentRequest(Consent: true)));
        Assert.Equal(CompensationClaimErrors.OffsetConsentAlreadyRecorded.Code, dupEx.Error.Code);

        // Manager submits revised offset proposal (600,000 VND) -> re-opens PendingCustomerConsent
        var revised = await service.AssessClaimAsync(300, claim.Id, new AssessCompensationClaimRequest(
            RootCauseSummary: "Thấm tường ngoài do nứt ron",
            LiabilityFinding: CompensationLiabilityFindingConstants.FacilityFault,
            AssessedAmount: 3_200_000m,
            OffsetProposedAmount: 600_000m,
            OffsetTargetInvoiceId: 900,
            ReadyForFinalApproval: true));
        Assert.Equal(CompensationClaimStatusConstants.AwaitingFinalApproval, revised.Status);
        Assert.Equal(CompensationOffsetConsentStatusConstants.PendingCustomerConsent, revised.OffsetConsentStatus);
        Assert.Null(revised.OffsetAmount);

        // Customer consents with proof attachment -> OffsetAmount populated separately, CashPayoutAmount still NULL
        var consented = await service.RespondOffsetConsentAsync(100, claim.Id, new RespondCompensationOffsetConsentRequest(
            Consent: true,
            Note: "Đồng ý cấn trừ 600.000đ vào hóa đơn tháng này",
            Evidence: new AddCompensationClaimEvidenceRequest(
                DocumentType: CompensationEvidenceDocumentTypeConstants.OffsetConsentProof,
                Title: "Biên bản đồng thuận cấn trừ có chữ ký",
                FileName: "offset-consent-signed.pdf",
                MimeType: "application/pdf",
                ObjectUrl: "https://storage.example.com/proofs/offset-consent-signed.pdf",
                FileSizeBytes: 120_000)));

        Assert.Equal(CompensationOffsetConsentStatusConstants.Consented, consented.OffsetConsentStatus);
        Assert.Equal(600_000m, consented.OffsetAmount);
        Assert.Equal(3_200_000m, consented.AssessedAmount);
        Assert.Equal(5_000_000m, consented.RequestedAmount);
        Assert.Null(consented.CashPayoutAmount); // strictly separate, never auto-computed
        Assert.Equal("https://storage.example.com/proofs/offset-consent-signed.pdf", consented.ProofDocumentUrl);
        Assert.Single(consented.Evidences);

        // If Manager later changes assessedAmount/offsetProposedAmount, prior customer consent MUST reset!
        var mutated = await service.AssessClaimAsync(300, claim.Id, new AssessCompensationClaimRequest(
            RootCauseSummary: "Cập nhật đánh giá sau đối soát thêm",
            LiabilityFinding: CompensationLiabilityFindingConstants.FacilityFault,
            AssessedAmount: 2_800_000m,
            OffsetProposedAmount: 600_000m,
            OffsetTargetInvoiceId: 900,
            ReadyForFinalApproval: true));

        Assert.Equal(CompensationOffsetConsentStatusConstants.PendingCustomerConsent, mutated.OffsetConsentStatus);
        Assert.Null(mutated.OffsetAmount);
        Assert.Null(mutated.OffsetConsentedAt);
        Assert.Contains(mutated.AuditTrail, a => a.Action == AuditActionConstants.OffsetDecline);
        Assert.Contains(mutated.AuditTrail, a => a.Action == AuditActionConstants.OffsetConsent);
        Assert.Contains("Đồng ý cấn trừ 600.000đ", mutated.AuditTrail.First(a => a.Action == AuditActionConstants.OffsetConsent).NewValuesJson);
        Assert.Contains("\"priorOffsetConsentReset\":true", mutated.AuditTrail.First(a => a.Action == AuditActionConstants.Assess).NewValuesJson);

        // Confirm Invoices / Refunds / TicketChargeProposals were NOT silently mutated
        var inv = await db.Invoices.AsNoTracking().FirstAsync(i => i.Id == 900);
        Assert.Equal(0m, inv.PaidAmount);
        Assert.Equal(0, await db.Refunds.CountAsync());
        Assert.Equal(0, await db.TicketChargeProposals.CountAsync());
    }

    [Fact]
    public async Task Ownership_AndEvidenceValidation_RejectUnauthorizedCrossAccessAndUnsafeUrls()
    {
        await using var db = CreateDbContext();
        var now = DateTimeOffset.UtcNow;
        await SeedCoreDataAsync(db, now);
        var service = new CompensationClaimService(db);

        // Customer 101 cannot file on Customer 100's agreement
        await Assert.ThrowsAsync<AppNotFoundException>(() =>
            service.CreateClaimAsync(101, new CreateCompensationClaimRequest(
                AgreementId: 500, Title: "Spoof", IncidentDescription: "Attempt")));

        // Customer 100 cannot attach Customer 101's ticket
        await Assert.ThrowsAsync<AppNotFoundException>(() =>
            service.CreateClaimAsync(100, new CreateCompensationClaimRequest(
                AgreementId: 500, TicketId: 701, Title: "Bad ticket", IncidentDescription: "Attempt")));

        // Unsafe URL schemes rejected
        foreach (var badUrl in new[] { "javascript:alert(1)", "data:text/html,hi", "//evil.example.com/x.png", "ftp://files.example.com/a.jpg", "   " })
        {
            var ex = await Assert.ThrowsAsync<AppValidationException>(() =>
                service.CreateClaimAsync(100, new CreateCompensationClaimRequest(
                    AgreementId: 500,
                    Title: "Bad evidence",
                    IncidentDescription: "Desc",
                    Evidences: [new AddCompensationClaimEvidenceRequest("photo", "Bad", "a.jpg", "image/jpeg", badUrl, 100)])));
            Assert.Equal(CompensationClaimErrors.InvalidEvidenceUrl.Code, ex.Error.Code);
        }

        // Non-positive file size & invalid document type rejected
        var badSizeEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.CreateClaimAsync(100, new CreateCompensationClaimRequest(
                AgreementId: 500, Title: "Bad size", IncidentDescription: "Desc",
                Evidences: [new AddCompensationClaimEvidenceRequest("photo", "Zero", "a.jpg", "image/jpeg", "/uploads/a.jpg", 0)])));
        Assert.Equal(CompensationClaimErrors.InvalidEvidenceFileSize.Code, badSizeEx.Error.Code);

        var badDocEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.CreateClaimAsync(100, new CreateCompensationClaimRequest(
                AgreementId: 500, Title: "Bad doc", IncidentDescription: "Desc",
                Evidences: [new AddCompensationClaimEvidenceRequest("exe_payload", "Bad", "a.exe", "application/octet-stream", "/uploads/a.exe", 50)])));
        Assert.Equal(CompensationClaimErrors.InvalidDocumentType.Code, badDocEx.Error.Code);

        // Valid claim created by Customer 100
        var claim = await service.CreateClaimAsync(100, new CreateCompensationClaimRequest(
            AgreementId: 500, Title: "Claim hợp lệ", IncidentDescription: "Mô tả hợp lệ", RequestedAmount: 1_000_000m));

        // Customer 101 blocked from viewing, adding evidence, consenting, or withdrawing Customer 100's claim
        await Assert.ThrowsAsync<AppNotFoundException>(() => service.GetCustomerClaimDetailAsync(101, claim.Id));
        await Assert.ThrowsAsync<AppNotFoundException>(() => service.AddCustomerEvidenceAsync(101, claim.Id,
            new AddCompensationClaimEvidenceRequest("photo", "T", "f.jpg", "image/jpeg", "/uploads/f.jpg", 10)));
        await Assert.ThrowsAsync<AppNotFoundException>(() => service.RespondOffsetConsentAsync(101, claim.Id,
            new RespondCompensationOffsetConsentRequest(true)));
        await Assert.ThrowsAsync<AppNotFoundException>(() => service.WithdrawClaimAsync(101, claim.Id,
            new WithdrawCompensationClaimRequest("nope")));

        // Staff & Manager of Facility 2 are FORBIDDEN from Facility 1's claim
        await Assert.ThrowsAsync<AppForbiddenException>(() => service.GetStaffClaimDetailAsync(201, claim.Id));
        await Assert.ThrowsAsync<AppForbiddenException>(() => service.RecordIncidentReportAsync(201, claim.Id,
            new RecordStaffIncidentReportRequest("Cross facility report"), RoleConstants.FacilityStaff));
        await Assert.ThrowsAsync<AppForbiddenException>(() => service.GetManagerClaimDetailAsync(301, claim.Id));
        await Assert.ThrowsAsync<AppForbiddenException>(() => service.AssessClaimAsync(301, claim.Id,
            new AssessCompensationClaimRequest("Cross facility", CompensationLiabilityFindingConstants.Inconclusive, AssessedAmount: 0m)));

        // Customer withdraws claim -> subsequent evidence & assessment blocked with 409 Conflict
        var withdrawn = await service.WithdrawClaimAsync(100, claim.Id, new WithdrawCompensationClaimRequest("Đã tự kiểm tra, hàng không hư hỏng"));
        Assert.Equal(CompensationClaimStatusConstants.Withdrawn, withdrawn.Status);
        Assert.Contains(withdrawn.AuditTrail, a => a.Action == AuditActionConstants.Withdraw);

        await Assert.ThrowsAsync<AppConflictException>(() => service.AddCustomerEvidenceAsync(100, claim.Id,
            new AddCompensationClaimEvidenceRequest("photo", "Late", "f.jpg", "image/jpeg", "/uploads/f.jpg", 10)));
        await Assert.ThrowsAsync<AppConflictException>(() => service.AssessClaimAsync(300, claim.Id,
            new AssessCompensationClaimRequest("Late", CompensationLiabilityFindingConstants.Inconclusive, AssessedAmount: 0m)));
    }

    [Fact]
    public async Task HttpPipeline_Enforces5RoleRbac_FacilityScope_EndToEndFlow_AndReadOnlyAudit()
    {
        await using var factory = new Phase3Group1WebFactory();
        await factory.SeedBaselineAsync();

        var now = DateTimeOffset.UtcNow;
        long agreementId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ThreeKnightStorageDbContext>();
            var pwHash = BCrypt.Net.BCrypt.HashPassword("Pass@123");

            if (!await db.Roles.AnyAsync(r => r.Code == RoleConstants.SystemAdministrator))
                db.Roles.Add(new Role { Id = 4, Code = RoleConstants.SystemAdministrator, DisplayName = "System Administrator" });
            if (!await db.Roles.AnyAsync(r => r.Code == RoleConstants.BusinessOperationsManager))
                db.Roles.Add(new Role { Id = 5, Code = RoleConstants.BusinessOperationsManager, DisplayName = "Business Operations Manager" });

            db.Users.AddRange(
                new User { Id = 98, Email = "ops.g3@test.local", PhoneNumber = "0909000198", PasswordHash = pwHash, Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now },
                new User { Id = 99, Email = "admin.g3@test.local", PhoneNumber = "0909000199", PasswordHash = pwHash, Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now });
            db.UserRoles.AddRange(
                new UserRole { UserId = 98, RoleId = 5, GrantedAt = now },
                new UserRole { UserId = 99, RoleId = 4, GrantedAt = now });

            var cust1 = await db.Users.FirstAsync(u => u.Email == "cust1@test.local");
            if (!await db.CustomerProfiles.AnyAsync(cp => cp.UserId == cust1.Id))
                db.CustomerProfiles.Add(new CustomerProfile { UserId = cust1.Id, FullName = "Customer One", CreatedAt = now, UpdatedAt = now });

            var agr = new RentalAgreement
            {
                Id = 9500, AgreementNo = "AGR-HTTP-G3", ReservationId = 1, CustomerId = cust1.Id, FacilityId = 1, PolicyVersionId = 1,
                StartDate = DateOnly.FromDateTime(now.AddDays(-5).UtcDateTime),
                EndDate = DateOnly.FromDateTime(now.AddDays(25).UtcDateTime),
                MonthlyRateSnapshot = 900_000m, DepositSnapshot = 900_000m, DepositBalance = 900_000m,
                Status = RentalAgreementStatusConstants.Active, CheckedInAt = now.AddDays(-5), CreatedAt = now, UpdatedAt = now
            };
            db.RentalAgreements.Add(agr);
            db.StoredItems.Add(new StoredItem
            {
                Id = 9800, AgreementId = agr.Id, ItemName = "Máy ảnh chưa verify", Category = "electronics",
                Quantity = 1, EstimatedValue = 15_000_000m, RiskClassification = "high_value",
                DeclarationSource = StoredItemDeclarationSourceConstants.CustomerDeclared,
                VerificationStatus = StoredItemVerificationStatusConstants.Unverified,
                DeclaredAt = now.AddDays(-3), UpdatedAt = now.AddDays(-3)
            });
            await db.SaveChangesAsync();
            agreementId = agr.Id;
        }

        var client = factory.CreateClient();

        async Task<string> LoginAsync(string email)
        {
            var resp = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = email, Password = "Pass@123" });
            resp.EnsureSuccessStatusCode();
            return (await resp.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(JsonOpts))!.Data!.AccessToken;
        }

        var custToken = await LoginAsync("cust1@test.local");
        var staffToken = await LoginAsync("staff1@test.local");
        var mgrToken = await LoginAsync("mgr1@test.local");
        var opsToken = await LoginAsync("ops.g3@test.local");
        var adminToken = await LoginAsync("admin.g3@test.local");

        // 1. Customer submits claim with unverified stored item
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", custToken);
        var createResp = await client.PostAsJsonAsync("/api/customer/compensation-claims", new CreateCompensationClaimRequest(
            AgreementId: agreementId,
            Title: "Nước rò rỉ hỏng máy ảnh",
            IncidentDescription: "Hộp chống ẩm bị ngập nước từ đường ống",
            RequestedAmount: 12_000_000m,
            Items: [new CreateCompensationClaimItemInput(StoredItemId: 9800, ItemName: null, Category: null, QuantityClaimed: 1)]));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = (await createResp.Content.ReadFromJsonAsync<ApiResponse<CompensationClaimDetailDto>>(JsonOpts))!.Data!;
        Assert.True(created.HasUnverifiedItems);

        // Customer forbidden from staff/manager/admin/operations endpoints
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/staff/compensation-claims")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/manager/facilities/1/compensation-claims")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/compensation-claims")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/operations/compensation-claims")).StatusCode);

        // 2. Staff records field incident report + evidence; Staff FORBIDDEN from Manager assessment!
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        var reportResp = await client.PostAsJsonAsync($"/api/staff/compensation-claims/{created.Id}/incident-report",
            new RecordStaffIncidentReportRequest(
                Summary: "Xác nhận ống thoát nước góc phải rò rỉ",
                Details: "Đã khóa van và chụp 2 ảnh hiện trường",
                Evidences: [new AddCompensationClaimEvidenceRequest("incident_report", "Biên bản hiện trường", "bb-01.pdf", "application/pdf", "/uploads/bb-01.pdf", 88_000)]));
        reportResp.EnsureSuccessStatusCode();
        var reported = (await reportResp.Content.ReadFromJsonAsync<ApiResponse<CompensationClaimDetailDto>>(JsonOpts))!.Data!;
        Assert.Equal(CompensationClaimStatusConstants.EvidenceGathering, reported.Status);
        Assert.Single(reported.Evidences);

        var staffAssessResp = await client.PutAsJsonAsync($"/api/manager/compensation-claims/{created.Id}/assessment",
            new AssessCompensationClaimRequest("Unauthorized", CompensationLiabilityFindingConstants.FacilityFault, AssessedAmount: 1_000_000m));
        Assert.Equal(HttpStatusCode.Forbidden, staffAssessResp.StatusCode);

        // 3. Manager of Facility 1 assesses manually and cannot view Facility 2
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", mgrToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/manager/facilities/2/compensation-claims")).StatusCode);

        var assessResp = await client.PutAsJsonAsync($"/api/manager/compensation-claims/{created.Id}/assessment",
            new AssessCompensationClaimRequest(
                RootCauseSummary: "Khớp nối ống nước bị hở do bảo trì chậm",
                LiabilityFinding: CompensationLiabilityFindingConstants.FacilityFault,
                AssessedAmount: 9_500_000m,
                OffsetProposedAmount: 900_000m,
                ReadyForFinalApproval: true));
        assessResp.EnsureSuccessStatusCode();
        var assessed = (await assessResp.Content.ReadFromJsonAsync<ApiResponse<CompensationClaimDetailDto>>(JsonOpts))!.Data!;
        Assert.Equal(CompensationClaimStatusConstants.AwaitingFinalApproval, assessed.Status);
        Assert.Equal(9_500_000m, assessed.AssessedAmount);
        Assert.Null(assessed.OffsetAmount);
        Assert.Null(assessed.CashPayoutAmount);

        // 4. Before customer consents to offset, Operations CANNOT approve yet (409 OffsetConsentPending)
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opsToken);
        var prematureApprove = await client.PutAsJsonAsync(
            $"/api/operations/compensation-claims/{created.Id}/final-decision",
            new FinalDecideCompensationClaimRequest(CompensationFinalDecisionConstants.Approved, "Duyệt sớm"));
        Assert.Equal(HttpStatusCode.Conflict, prematureApprove.StatusCode);

        // 5. Customer consents to offset
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", custToken);
        var consentResp = await client.PostAsJsonAsync($"/api/customer/compensation-claims/{created.Id}/offset-consent",
            new RespondCompensationOffsetConsentRequest(Consent: true, Note: "Đồng ý cấn trừ 900k"));
        consentResp.EnsureSuccessStatusCode();
        var consented = (await consentResp.Content.ReadFromJsonAsync<ApiResponse<CompensationClaimDetailDto>>(JsonOpts))!.Data!;
        Assert.Equal(900_000m, consented.OffsetAmount);
        Assert.Null(consented.CashPayoutAmount);

        // 6. Option A SoD: ONLY BusinessOperationsManager can execute final-decision & payout;
        //    Manager (proposer), Admin (audit-only), Staff, and Customer ALL receive 403 Forbidden!
        foreach (var forbiddenToken in new[] { mgrToken, adminToken, staffToken, custToken })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", forbiddenToken);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(
                $"/api/operations/compensation-claims/{created.Id}/final-decision",
                new FinalDecideCompensationClaimRequest(CompensationFinalDecisionConstants.Approved, "Blocked"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(
                $"/api/operations/compensation-claims/{created.Id}/payout",
                new RecordCompensationPayoutRequest(8_600_000m, "UNC-001", ProofDocumentUrl: "/uploads/unc.pdf"))).StatusCode);
        }

        // 7. BusinessOperationsManager independently approves & records manual cash payout + proof
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opsToken);
        var approveResp = await client.PutAsJsonAsync(
            $"/api/operations/compensation-claims/{created.Id}/final-decision",
            new FinalDecideCompensationClaimRequest(CompensationFinalDecisionConstants.Approved, "Đồng ý duyệt mức đánh giá 9.5M (cấn trừ 900k có đồng thuận)"));
        approveResp.EnsureSuccessStatusCode();
        var approved = (await approveResp.Content.ReadFromJsonAsync<ApiResponse<CompensationClaimDetailDto>>(JsonOpts))!.Data!;
        Assert.Equal(CompensationClaimStatusConstants.Approved, approved.Status);
        Assert.Equal(RoleConstants.BusinessOperationsManager, approved.FinalDecisionRole);
        Assert.Equal(98, approved.FinalDecisionBy);
        Assert.Null(approved.CashPayoutAmount); // still manual, never auto-calculated

        var payoutResp = await client.PostAsJsonAsync(
            $"/api/operations/compensation-claims/{created.Id}/payout",
            new RecordCompensationPayoutRequest(
                CashPayoutAmount: 8_600_000m,
                PayoutReference: "VCB-UNC-20261205-01",
                MarkAsSettled: true,
                Note: "Chuyển khoản bồi thường đợt duy nhất",
                Evidence: new AddCompensationClaimEvidenceRequest(
                    DocumentType: CompensationEvidenceDocumentTypeConstants.PayoutProof,
                    Title: "Ủy nhiệm chi bồi thường",
                    FileName: "unc-01.pdf",
                    MimeType: "application/pdf",
                    ObjectUrl: "/uploads/payouts/unc-01.pdf",
                    FileSizeBytes: 150_000)));
        payoutResp.EnsureSuccessStatusCode();
        var settled = (await payoutResp.Content.ReadFromJsonAsync<ApiResponse<CompensationClaimDetailDto>>(JsonOpts))!.Data!;
        Assert.Equal(CompensationClaimStatusConstants.Settled, settled.Status);
        Assert.Equal(12_000_000m, settled.RequestedAmount);
        Assert.Equal(9_500_000m, settled.AssessedAmount);
        Assert.Equal(900_000m, settled.OffsetAmount);
        Assert.Equal(8_600_000m, settled.CashPayoutAmount);
        Assert.Equal("VCB-UNC-20261205-01", settled.PayoutReference);
        Assert.Equal("/uploads/payouts/unc-01.pdf", settled.ProofDocumentUrl);

        // 8. Admin & Operations both read complete audit trail (6 actions) and CANNOT mutate incident report / Manager assessment
        foreach (var (token, prefix) in new[] { (adminToken, "/api/admin"), (opsToken, "/api/operations") })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var list = await client.GetFromJsonAsync<ApiResponse<PagedResult<CompensationClaimSummaryDto>>>($"{prefix}/compensation-claims", JsonOpts);
            Assert.Equal(1, list!.Data!.TotalCount);

            var audit = await client.GetFromJsonAsync<ApiResponse<IReadOnlyList<CompensationClaimAuditEntryDto>>>($"{prefix}/compensation-claims/{created.Id}/audit", JsonOpts);
            Assert.Equal(6, audit!.Data!.Count); // CREATE, INCIDENT_REPORT, ASSESS, OFFSET_CONSENT, APPROVE, RECORD_PAYOUT

            Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(
                $"/api/manager/compensation-claims/{created.Id}/assessment",
                new AssessCompensationClaimRequest("Blocked", CompensationLiabilityFindingConstants.FacilityFault, AssessedAmount: 0m))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(
                $"/api/staff/compensation-claims/{created.Id}/incident-report",
                new RecordStaffIncidentReportRequest("Blocked"))).StatusCode);
        }

        // Verify strictly zero leakage into core.refunds or core.ticket_charge_proposals
        using (var verifyScope = factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ThreeKnightStorageDbContext>();
            Assert.Equal(0, await verifyDb.Refunds.CountAsync());
            Assert.Equal(0, await verifyDb.TicketChargeProposals.CountAsync());
        }
    }

    [Fact]
    public async Task FinalDecisionAndPayout_EnforcesSoD_ReturnForReassessment_Rejection_PartialInstallments_AndZeroCashOffsetSettlement()
    {
        await using var db = CreateDbContext();
        var now = DateTimeOffset.UtcNow;
        await SeedCoreDataAsync(db, now);
        db.Users.Add(new User { Id = 400, Email = "ops@g3.local", PasswordHash = "x", Status = UserStatusConstants.Active, CreatedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync();

        var service = new CompensationClaimService(db);

        // Claim 1: return for reassessment -> re-assess -> self-approval blocked -> approve -> partial + final payout
        var c1 = await service.CreateClaimAsync(100, new CreateCompensationClaimRequest(
            AgreementId: 500, Title: "Claim trả từng đợt", IncidentDescription: "Mô tả", RequestedAmount: 10_000_000m));

        // Cannot decide while still in 'submitted'
        await Assert.ThrowsAsync<AppConflictException>(() =>
            service.DecideFinalClaimAsync(400, c1.Id, new FinalDecideCompensationClaimRequest("approved")));

        await service.AssessClaimAsync(300, c1.Id, new AssessCompensationClaimRequest(
            RootCauseSummary: "Rò rỉ ống", LiabilityFinding: CompensationLiabilityFindingConstants.FacilityFault,
            AssessedAmount: 4_000_000m, OffsetProposedAmount: 1_000_000m, OffsetTargetInvoiceId: 900, ReadyForFinalApproval: true));

        // Return for reassessment requires mandatory reason note
        var noteReqEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.DecideFinalClaimAsync(400, c1.Id, new FinalDecideCompensationClaimRequest("return_for_reassessment", "   ")));
        Assert.Equal(CompensationClaimErrors.DecisionNoteRequired.Code, noteReqEx.Error.Code);

        var returned = await service.DecideFinalClaimAsync(400, c1.Id, new FinalDecideCompensationClaimRequest(
            "return_for_reassessment", "Bổ sung hóa đơn sửa chữa gốc"));
        Assert.Equal(CompensationClaimStatusConstants.UnderAssessment, returned.Status);

        // Manager re-submits assessment
        await service.AssessClaimAsync(300, c1.Id, new AssessCompensationClaimRequest(
            RootCauseSummary: "Rò rỉ ống (đã bổ sung hóa đơn)", LiabilityFinding: CompensationLiabilityFindingConstants.FacilityFault,
            AssessedAmount: 4_000_000m, OffsetProposedAmount: 1_000_000m, OffsetTargetInvoiceId: 900, ReadyForFinalApproval: true));

        // Pending offset consent blocks approval
        var pendingOffsetEx = await Assert.ThrowsAsync<AppConflictException>(() =>
            service.DecideFinalClaimAsync(400, c1.Id, new FinalDecideCompensationClaimRequest("approved")));
        Assert.Equal(CompensationClaimErrors.OffsetConsentPending.Code, pendingOffsetEx.Error.Code);

        // Customer consents to 1,000,000 VND offset
        await service.RespondOffsetConsentAsync(100, c1.Id, new RespondCompensationOffsetConsentRequest(true, "Đồng ý"));

        // Self-approval defense-in-depth: user 300 (AssessedBy) cannot approve own assessment!
        var selfEx = await Assert.ThrowsAsync<AppForbiddenException>(() =>
            service.DecideFinalClaimAsync(300, c1.Id, new FinalDecideCompensationClaimRequest("approved")));
        Assert.Equal(CompensationClaimErrors.SelfApprovalNotAllowed.Code, selfEx.Error.Code);

        // Operations (400) approves independently
        var approved = await service.DecideFinalClaimAsync(400, c1.Id, new FinalDecideCompensationClaimRequest("approved", "Đủ chứng từ"));
        Assert.Equal(CompensationClaimStatusConstants.Approved, approved.Status);
        Assert.Equal(RoleConstants.BusinessOperationsManager, approved.FinalDecisionRole);

        // Locked against reassessment, offset consent change, or withdrawal once approved
        await Assert.ThrowsAsync<AppConflictException>(() =>
            service.AssessClaimAsync(300, c1.Id, new AssessCompensationClaimRequest("Late", "facility_fault", AssessedAmount: 1m)));
        await Assert.ThrowsAsync<AppConflictException>(() =>
            service.WithdrawClaimAsync(100, c1.Id, new WithdrawCompensationClaimRequest("Late")));

        // Payout validation: missing reference, missing proof, over-disbursement (> assessed - offset = 3M)
        var noRefEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.RecordPayoutAsync(400, c1.Id, new RecordCompensationPayoutRequest(2_000_000m, null, ProofDocumentUrl: "/uploads/p1.pdf")));
        Assert.Equal(CompensationClaimErrors.PayoutReferenceRequired.Code, noRefEx.Error.Code);

        var noProofEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.RecordPayoutAsync(400, c1.Id, new RecordCompensationPayoutRequest(2_000_000m, "REF-1")));
        Assert.Equal(CompensationClaimErrors.PayoutProofRequired.Code, noProofEx.Error.Code);

        var overEx = await Assert.ThrowsAsync<AppValidationException>(() =>
            service.RecordPayoutAsync(400, c1.Id, new RecordCompensationPayoutRequest(3_500_000m, "REF-OVER", ProofDocumentUrl: "/uploads/over.pdf")));
        Assert.Equal(CompensationClaimErrors.PayoutExceedsAssessedAmount.Code, overEx.Error.Code);

        // Partial installment 1 (2M) -> partially_settled
        var part1 = await service.RecordPayoutAsync(400, c1.Id, new RecordCompensationPayoutRequest(
            2_000_000m, "REF-PART-1", ProofDocumentUrl: "/uploads/p1.pdf", MarkAsSettled: false));
        Assert.Equal(CompensationClaimStatusConstants.PartiallySettled, part1.Status);
        Assert.Equal(2_000_000m, part1.CashPayoutAmount);

        // Installment 2 exceeding remaining (1.5M + 2M + 1M offset = 4.5M > 4M) -> blocked
        await Assert.ThrowsAsync<AppValidationException>(() =>
            service.RecordPayoutAsync(400, c1.Id, new RecordCompensationPayoutRequest(1_500_000m, "REF-OVER-2", ProofDocumentUrl: "/uploads/p2.pdf")));

        // Installment 2 (1M) -> settled (cumulative cash = 3M, offset = 1M)
        var finalSettled = await service.RecordPayoutAsync(400, c1.Id, new RecordCompensationPayoutRequest(
            1_000_000m, "REF-PART-2", ProofDocumentUrl: "/uploads/p2.pdf", MarkAsSettled: true));
        Assert.Equal(CompensationClaimStatusConstants.Settled, finalSettled.Status);
        Assert.Equal(3_000_000m, finalSettled.CashPayoutAmount);
        Assert.Equal(1_000_000m, finalSettled.OffsetAmount);

        // Claim 2: 100% settled via consented offset (cashPayoutAmount = 0, proof required, no bank reference required)
        var c2 = await service.CreateClaimAsync(100, new CreateCompensationClaimRequest(
            AgreementId: 500, Title: "Claim cấn trừ 100%", IncidentDescription: "Mô tả", RequestedAmount: 1_000_000m));
        await service.AssessClaimAsync(300, c2.Id, new AssessCompensationClaimRequest(
            "Lỗi bảo trì", CompensationLiabilityFindingConstants.FacilityFault,
            AssessedAmount: 1_000_000m, OffsetProposedAmount: 1_000_000m, OffsetTargetInvoiceId: 900, ReadyForFinalApproval: true));
        await service.RespondOffsetConsentAsync(100, c2.Id, new RespondCompensationOffsetConsentRequest(true));
        await service.DecideFinalClaimAsync(400, c2.Id, new FinalDecideCompensationClaimRequest("approved"));
        var offsetOnlySettled = await service.RecordPayoutAsync(400, c2.Id, new RecordCompensationPayoutRequest(
            CashPayoutAmount: 0m, PayoutReference: null, ProofDocumentUrl: "/uploads/offset-memo.pdf", MarkAsSettled: true));
        Assert.Equal(CompensationClaimStatusConstants.Settled, offsetOnlySettled.Status);
        Assert.Equal(0m, offsetOnlySettled.CashPayoutAmount);
        Assert.Equal(1_000_000m, offsetOnlySettled.OffsetAmount);

        // Claim 3: rejected requires note and blocks payout
        var c3 = await service.CreateClaimAsync(100, new CreateCompensationClaimRequest(
            AgreementId: 500, Title: "Claim bị từ chối", IncidentDescription: "Mô tả", RequestedAmount: 500_000m));
        await service.AssessClaimAsync(300, c3.Id, new AssessCompensationClaimRequest(
            "Không do lỗi cơ sở", CompensationLiabilityFindingConstants.CustomerFault, AssessedAmount: 0m, ReadyForFinalApproval: true));
        await Assert.ThrowsAsync<AppValidationException>(() =>
            service.DecideFinalClaimAsync(400, c3.Id, new FinalDecideCompensationClaimRequest("rejected", null)));
        var rejected = await service.DecideFinalClaimAsync(400, c3.Id, new FinalDecideCompensationClaimRequest(
            "rejected", "Thiệt hại do khách đóng gói chất lỏng bị vỡ"));
        Assert.Equal(CompensationClaimStatusConstants.Rejected, rejected.Status);
        await Assert.ThrowsAsync<AppConflictException>(() =>
            service.RecordPayoutAsync(400, c3.Id, new RecordCompensationPayoutRequest(0m, ProofDocumentUrl: "/uploads/x.pdf")));

        // Invoices / Refunds / TicketChargeProposals untouched
        Assert.Equal(0m, (await db.Invoices.AsNoTracking().FirstAsync(i => i.Id == 900)).PaidAmount);
        Assert.Equal(0, await db.Refunds.CountAsync());
        Assert.Equal(0, await db.TicketChargeProposals.CountAsync());
    }

    [Fact]
    public void OptionASeparationOfDutiesGuard_FinalDecisionAndPayoutRequireOperationsOnly()
    {
        var decideMethod = typeof(CompensationClaimsController).GetMethod(nameof(CompensationClaimsController.DecideFinalClaim))!;
        var payoutMethod = typeof(CompensationClaimsController).GetMethod(nameof(CompensationClaimsController.RecordClaimPayout))!;
        var assessMethod = typeof(CompensationClaimsController).GetMethod(nameof(CompensationClaimsController.AssessClaim))!;

        Assert.Equal(RoleConstants.OperationsOnly, decideMethod.GetCustomAttribute<AuthorizeAttribute>()?.Roles);
        Assert.Equal(RoleConstants.OperationsOnly, payoutMethod.GetCustomAttribute<AuthorizeAttribute>()?.Roles);
        Assert.Equal(RoleConstants.FacilityManagerOnly, assessMethod.GetCustomAttribute<AuthorizeAttribute>()?.Roles);
    }
}
