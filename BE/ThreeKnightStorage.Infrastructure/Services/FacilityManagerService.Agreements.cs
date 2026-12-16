using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Customer.Rentals;
using ThreeKnightStorage.Contracts.Manager;
using ThreeKnightStorage.Contracts.Staff;
using ThreeKnightStorage.Domain.Common;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;

namespace ThreeKnightStorage.Infrastructure.Services;

public partial class FacilityManagerService : IFacilityManagerService
{
    // ==========================================

    // 4. Giám Sát Hợp Đồng & Xử Lý Quá Hạn Kéo Dài

    // ==========================================



    public async Task<PagedResult<ManagerAgreementSummaryDto>> GetAgreementsAsync(

        long facilityId,

        string? status,

        string? search,

        int pageNumber,

        int pageSize,

        long currentUserId,

        bool isSystemAdmin,

        CancellationToken cancellationToken = default)

    {

        await EnsureFacilityAccessAsync(facilityId, currentUserId, isSystemAdmin, cancellationToken);



        pageNumber = pageNumber < 1 ? AdminConstants.DefaultPageNumber : pageNumber;

        pageSize = pageSize < 1 ? AdminConstants.DefaultPageSize 

            : Math.Min(pageSize, AdminConstants.MaxPageSize);



        var query = _dbContext.RentalAgreements

            .AsNoTracking()

            .Include(a => a.Customer)

                .ThenInclude(c => c.User)

            .Include(a => a.UnitAllocations)

                .ThenInclude(ua => ua.StorageUnit)

            .Include(a => a.Invoices)

            .Where(a => a.FacilityId == facilityId)

            .AsQueryable();



        if (!string.IsNullOrWhiteSpace(status))

        {

            var s = status.Trim().ToLowerInvariant();

            query = query.Where(a => a.Status.ToLower() == s);

        }



        if (!string.IsNullOrWhiteSpace(search))

        {

            var term = search.Trim().ToLowerInvariant();

            query = query.Where(a => a.AgreementNo.ToLower().Contains(term) ||

                                     a.Customer.FullName.ToLower().Contains(term) ||

                                     (a.Customer.User.PhoneNumber != null && a.Customer.User.PhoneNumber.Contains(term)) ||

                                     a.UnitAllocations.Any(ua => ua.StorageUnit.UnitCode.ToLower().Contains(term)));

        }



        var totalCount = await query.CountAsync(cancellationToken);



        var rawItems = await query

            .OrderByDescending(a => a.CreatedAt)

            .Skip((pageNumber - 1) * pageSize)

            .Take(pageSize)

            .ToListAsync(cancellationToken);



        var items = rawItems.Select(a =>

        {

            var activeAlloc = a.UnitAllocations.FirstOrDefault(u => u.Status == AllocationStatusConstants.Active)

                ?? a.UnitAllocations.OrderByDescending(u => u.Id).FirstOrDefault();



            return new ManagerAgreementSummaryDto

            {

                Id = a.Id,

                AgreementNo = a.AgreementNo,

                CustomerId = a.CustomerId,

                CustomerName = a.Customer.FullName,

                CustomerPhone = a.Customer.User.PhoneNumber,

                CustomerEmail = a.Customer.User.Email,

                StorageUnitId = activeAlloc?.StorageUnitId ?? 0,

                UnitCode = activeAlloc?.StorageUnit?.UnitCode ?? string.Empty,

                StartDate = a.StartDate,

                EndDate = a.EndDate,

                MonthlyRent = a.MonthlyRateSnapshot,

                DepositAmount = a.DepositSnapshot,

                Status = a.Status,

                OutstandingBalance = a.Invoices

                    .Where(i => i.Status != InvoiceStatusConstants.Paid && i.Status != InvoiceStatusConstants.Voided)

                    .Sum(i => i.TotalAmount - i.PaidAmount),

                UnpaidInvoicesCount = a.Invoices.Count(i => i.Status != InvoiceStatusConstants.Paid && i.Status != InvoiceStatusConstants.Voided),

                CreatedAt = a.CreatedAt

            };

        }).ToList();



        return new PagedResult<ManagerAgreementSummaryDto>(items, totalCount, pageNumber, pageSize);

    }



    public async Task<ManagerAgreementDetailDto> GetAgreementDetailAsync(

        long agreementId,

        long currentUserId,

        bool isSystemAdmin,

        CancellationToken cancellationToken = default)

    {

        var agreement = await _dbContext.RentalAgreements
            .AsNoTracking()
            .Include(a => a.Facility)
            .Include(a => a.PolicyVersion)
            .Include(a => a.Customer)
                .ThenInclude(c => c.User)
            .Include(a => a.Reservation)
                .ThenInclude(r => r.UnitType)
            .Include(a => a.Reservation)
                .ThenInclude(r => r.UnitAllocation)
                    .ThenInclude(ua => ua!.StorageUnit)
            .Include(a => a.UnitAllocations)
                .ThenInclude(ua => ua.StorageUnit)
                    .ThenInclude(u => u.UnitType)
            .Include(a => a.Invoices)
            .FirstOrDefaultAsync(a => a.Id == agreementId, cancellationToken);



        if (agreement == null)

        {

            throw AppException.FromError(ManagerErrors.AgreementNotFound);

        }



        await EnsureFacilityAccessAsync(agreement.FacilityId, currentUserId, isSystemAdmin, cancellationToken);



        var activeAlloc = agreement.UnitAllocations.FirstOrDefault(u => u.Status == AllocationStatusConstants.Active)

            ?? agreement.UnitAllocations.OrderByDescending(u => u.Id).FirstOrDefault();



        var totalDebt = agreement.Invoices

            .Where(i => i.Status != InvoiceStatusConstants.Paid && i.Status != InvoiceStatusConstants.Voided)

            .Sum(i => i.TotalAmount - i.PaidAmount);



        var invoices = agreement.Invoices

            .OrderByDescending(i => i.IssueDate)

            .Select(i => new ManagerAgreementInvoiceItemDto

            {

                Id = i.Id,

                InvoiceNo = i.InvoiceNo,

                IssueDate = i.IssueDate,

                DueDate = i.DueDate,

                TotalAmount = i.TotalAmount,

                PaidAmount = i.PaidAmount,

                Status = i.Status

            })

            .ToList();



        var agreementInspections = await _dbContext.Inspections
            .AsNoTracking()
            .Include(i => i.InspectedByNavigation)
            .Include(i => i.InspectionItems)
            .Where(i => i.AgreementId == agreementId
                     && (i.InspectionType == InspectionTypeConstants.CheckIn
                         || i.InspectionType == InspectionTypeConstants.CheckOut
                         || i.InspectionType == "move_out"))
            .OrderByDescending(i => i.InspectedAt ?? i.CreatedAt)
            .ThenByDescending(i => i.Id)
            .ToListAsync(cancellationToken);

        static ManagerAgreementInspectionDto? MapAgreementInspection(Inspection? insp)
        {
            if (insp is null) return null;
            var items = (insp.InspectionItems ?? [])
                .OrderBy(it => it.Id)
                .Select(it => new ManagerAgreementInspectionItemDto
                {
                    Id = it.Id,
                    ItemName = it.ItemName,
                    Condition = it.Condition,
                    Notes = it.Notes,
                    PhotoUrl = it.PhotoUrl,
                    ChargeAmount = it.ChargeAmount
                })
                .ToList();

            var photos = items
                .Where(it => !string.IsNullOrWhiteSpace(it.PhotoUrl))
                .Select(it => it.PhotoUrl!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new ManagerAgreementInspectionDto
            {
                InspectionId = insp.Id,
                InspectionType = insp.InspectionType,
                Status = insp.Status,
                OverallCondition = insp.OverallCondition,
                Summary = insp.Summary,
                InspectedAt = insp.InspectedAt ?? insp.CreatedAt,
                InspectedByName = insp.InspectedByNavigation?.FullName,
                PhotoUrls = photos,
                Items = items
            };
        }

        var checkInInspection = MapAgreementInspection(
            agreementInspections.FirstOrDefault(i => string.Equals(i.InspectionType, InspectionTypeConstants.CheckIn, StringComparison.OrdinalIgnoreCase)));
        var checkOutInspection = MapAgreementInspection(
            agreementInspections.FirstOrDefault(i => string.Equals(i.InspectionType, InspectionTypeConstants.CheckOut, StringComparison.OrdinalIgnoreCase)
                                                  || string.Equals(i.InspectionType, "move_out", StringComparison.OrdinalIgnoreCase)));

        var unit = activeAlloc?.StorageUnit ?? agreement.Reservation?.UnitAllocation?.StorageUnit;
        var unitType = unit?.UnitType ?? agreement.Reservation?.UnitType;

        return new ManagerAgreementDetailDto
        {
            Id = agreement.Id,
            AgreementNo = agreement.AgreementNo,
            CustomerId = agreement.CustomerId,
            CustomerName = agreement.Customer.FullName,
            CustomerPhone = agreement.Customer.User.PhoneNumber,
            CustomerEmail = agreement.Customer.User.Email,
            StorageUnitId = unit?.Id ?? 0,
            UnitCode = unit?.UnitCode ?? string.Empty,
            UnitTypeName = unitType?.Name ?? "Tiêu chuẩn",
            FacilityId = agreement.FacilityId,
            StartDate = agreement.StartDate,
            EndDate = agreement.EndDate,
            MonthlyRent = agreement.MonthlyRateSnapshot,
            DepositAmount = agreement.DepositSnapshot,
            Status = agreement.Status,
            TotalDebt = totalDebt,
            Invoices = invoices,
            StoredItems = [],

            // Timestamps
            CreatedAt = agreement.CreatedAt,
            UpdatedAt = agreement.UpdatedAt,
            SignedAt = agreement.SignedAt,
            CheckedInAt = agreement.CheckedInAt,
            CheckedOutAt = agreement.CheckedOutAt,
            ActualEndDate = agreement.ActualEndDate,

            // Facility details
            FacilityName = agreement.Facility?.Name,
            FacilityCode = agreement.Facility?.Code,
            FacilityAddress = agreement.Facility?.AddressLine,
            FacilityWard = agreement.Facility?.Ward,
            FacilityDistrict = agreement.Facility?.District,
            FacilityCity = agreement.Facility?.City,
            FacilityOpeningTime = agreement.Facility?.OpeningTime,
            FacilityClosingTime = agreement.Facility?.ClosingTime,

            // Customer details
            CustomerIdentityNumber = agreement.Customer?.IdentityNumber,
            CustomerAddress = agreement.Customer?.Address,
            CustomerDateOfBirth = agreement.Customer?.DateOfBirth,
            EmergencyContactName = agreement.Customer?.EmergencyContactName,
            EmergencyContactPhone = agreement.Customer?.EmergencyContactPhone,

            // Storage Unit & Specifications
            FloorLabel = unit?.FloorLabel,
            ZoneLabel = unit?.ZoneLabel,
            UnitPhysicalStatus = unit?.PhysicalStatus,
            UnitAreaM2 = unitType?.AreaM2,
            UnitVolumeM3 = unitType?.VolumeM3,
            UnitWidthM = unitType?.WidthM,
            UnitLengthM = unitType?.LengthM,
            UnitHeightM = unitType?.HeightM,
            ClimateControlled = unitType?.ClimateControlled,

            // Policy & Terms
            PolicyVersionId = agreement.PolicyVersionId,
            PolicyType = agreement.PolicyVersion?.PolicyType,
            PolicyVersion = agreement.PolicyVersion?.Version,
            PolicyContent = agreement.PolicyVersion?.Content,

            // Pre-handover & move-out unit condition photo evidence
            CheckInInspection = checkInInspection,
            CheckOutInspection = checkOutInspection
        };

    }



    public async Task<ManagerReassignUnitResponseDto> ReassignAgreementUnitAsync(

        long agreementId,

        ManagerReassignUnitRequest request,

        long currentUserId,

        bool isSystemAdmin,

        CancellationToken cancellationToken = default)

    {

        var agreement = await _dbContext.RentalAgreements

            .Include(a => a.Customer)

                .ThenInclude(c => c.User)

            .Include(a => a.UnitAllocations.Where(ua => ua.Status == AllocationStatusConstants.Active))

                .ThenInclude(ua => ua.StorageUnit)

                    .ThenInclude(u => u.UnitType)

            .FirstOrDefaultAsync(a => a.Id == agreementId, cancellationToken);



        if (agreement == null)

            throw AppException.FromError(ManagerErrors.AgreementNotFound);



        await EnsureFacilityAccessAsync(agreement.FacilityId, currentUserId, isSystemAdmin, cancellationToken);



        if (agreement.Status != RentalAgreementStatusConstants.Active &&

            agreement.Status != RentalAgreementStatusConstants.ExpiringSoon)

        {

            throw AppException.FromError(ManagerErrors.AgreementNotActive);

        }



        var activeAlloc = agreement.UnitAllocations.FirstOrDefault(ua => ua.Status == AllocationStatusConstants.Active);

        if (activeAlloc == null || activeAlloc.StorageUnit == null)

        {

            throw AppException.FromError(ManagerErrors.UnitNotFound);

        }



        var oldUnit = activeAlloc.StorageUnit;



        var newUnit = await _dbContext.StorageUnits

            .Include(u => u.UnitType)

            .FirstOrDefaultAsync(u => u.Id == request.NewStorageUnitId, cancellationToken);



        if (newUnit == null)
            throw AppException.FromError(ManagerErrors.UnitNotFound);

        if (newUnit.Id == oldUnit.Id)
            throw AppException.FromError(ManagerErrors.TargetUnitNotAvailable);

        if (newUnit.FacilityId != agreement.FacilityId)
            throw AppException.FromError(ManagerErrors.TargetUnitDifferentFacility);

        if (!string.Equals(newUnit.PhysicalStatus, StorageUnitStatusConstants.Available, StringComparison.OrdinalIgnoreCase) ||
            (_dbContext.Database.IsSqlServer() && !newUnit.IsListed))
            throw AppException.FromError(ManagerErrors.TargetUnitNotAvailable);

        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var newAllocStartDate = today < agreement.StartDate ? agreement.StartDate : today;
        var newAllocEndDate = agreement.EndDate;
        if (newAllocEndDate <= newAllocStartDate)
            throw AppException.FromError(ManagerErrors.AgreementNotActive);

        var hasOverlap = await _dbContext.UnitAllocations.AnyAsync(ua =>
            ua.StorageUnitId == newUnit.Id &&
            ua.Id != activeAlloc.Id &&
            ua.Status == AllocationStatusConstants.Active &&
            ua.AllocationStartDate < newAllocEndDate &&
            ua.AllocationEndDate > newAllocStartDate, cancellationToken);
        if (hasOverlap)
            throw AppException.FromError(ManagerErrors.TargetUnitNotAvailable);

        IDbContextTransaction? transaction = _dbContext.Database.IsRelational() && _dbContext.Database.CurrentTransaction == null
            ? await _dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;

        try
        {
            // 1. Release old allocation and set old unit status
            activeAlloc.Status = AllocationStatusConstants.Released;
            activeAlloc.EndedAt = now;
            if (today > activeAlloc.AllocationStartDate)
            {
                activeAlloc.AllocationEndDate = today;
            }
            else if (activeAlloc.AllocationEndDate <= activeAlloc.AllocationStartDate)
            {
                activeAlloc.AllocationEndDate = activeAlloc.AllocationStartDate.AddDays(1);
            }

            string oldUnitNewStatus;
            if (request.SetOldUnitUnderMaintenance)
            {
                oldUnitNewStatus = StorageUnitStatusConstants.Maintenance;
            }
            else
            {
                var otherAllocExists = await _dbContext.UnitAllocations.AnyAsync(ua =>
                    ua.StorageUnitId == oldUnit.Id &&
                    ua.Id != activeAlloc.Id &&
                    ua.Status == AllocationStatusConstants.Active, cancellationToken);
                oldUnitNewStatus = otherAllocExists ? StorageUnitStatusConstants.Reserved : StorageUnitStatusConstants.Available;
            }

            if (oldUnit.PhysicalStatus != oldUnitNewStatus)
            {
                var previousOldUnitStatus = oldUnit.PhysicalStatus;
                oldUnit.PhysicalStatus = oldUnitNewStatus;
                oldUnit.UpdatedAt = now;

                _dbContext.UnitStatusHistories.Add(new UnitStatusHistory
                {
                    StorageUnitId = oldUnit.Id,
                    OldStatus = previousOldUnitStatus,
                    NewStatus = oldUnitNewStatus,
                    Reason = TruncateText($"Manager unit re-assignment for agreement #{agreement.AgreementNo}: {request.Reason}", 255),
                    ChangedBy = currentUserId,
                    ChangedAt = now
                });
            }
            else
            {
                oldUnit.UpdatedAt = now;
            }

            // Persist the release of the old allocation first inside the transaction
            await _dbContext.SaveChangesAsync(cancellationToken);

            // 2. Occupy new unit and allocate to agreement
            var previousNewUnitStatus = newUnit.PhysicalStatus;
            newUnit.PhysicalStatus = StorageUnitStatusConstants.Occupied;
            newUnit.UpdatedAt = now;

            _dbContext.UnitStatusHistories.Add(new UnitStatusHistory
            {
                StorageUnitId = newUnit.Id,
                OldStatus = previousNewUnitStatus,
                NewStatus = StorageUnitStatusConstants.Occupied,
                Reason = TruncateText($"Manager unit re-assignment from unit {oldUnit.UnitCode} for agreement #{agreement.AgreementNo}", 255),
                ChangedBy = currentUserId,
                ChangedAt = now
            });

            _dbContext.UnitAllocations.Add(new UnitAllocation
            {
                StorageUnitId = newUnit.Id,
                AgreementId = agreement.Id,
                AllocationKind = AllocationKindConstants.Rental,
                AllocationStartDate = newAllocStartDate,
                AllocationEndDate = newAllocEndDate,
                Status = AllocationStatusConstants.Active,
                CreatedAt = now,
                EndedAt = null
            });

            // 3. Issue fresh 6-digit PIN credential for new unit
            var randomPin = System.Security.Cryptography.RandomNumberGenerator.GetInt32(100000, 1000000).ToString("D6");
            var pinCred = await _dbContext.AccessCredentials
                .FirstOrDefaultAsync(c => c.AgreementId == agreement.Id && c.CredentialType == CredentialTypeConstants.Pin, cancellationToken);

            if (pinCred != null)
            {
                pinCred.SecretDigest = BCrypt.Net.BCrypt.HashPassword(randomPin);
                pinCred.DisplayHint = PinProtectionHelper.Encrypt(randomPin);
                pinCred.IssuedAt = now;
                pinCred.ExpiresAt = agreement.EndDate.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);
                pinCred.RevokedAt = null;
                pinCred.Status = CredentialStatusConstants.Active;
            }
            else
            {
                _dbContext.AccessCredentials.Add(new AccessCredential
                {
                    AgreementId = agreement.Id,
                    CredentialType = CredentialTypeConstants.Pin,
                    SecretDigest = BCrypt.Net.BCrypt.HashPassword(randomPin),
                    DisplayHint = PinProtectionHelper.Encrypt(randomPin),
                    IssuedAt = now,
                    ExpiresAt = agreement.EndDate.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc),
                    Status = CredentialStatusConstants.Active,
                    CreatedAt = now
                });
            }

            if (request.TicketId.HasValue && request.TicketId.Value > 0)
            {
                var ticket = await _dbContext.SupportTickets
                    .FirstOrDefaultAsync(t => t.Id == request.TicketId.Value && t.FacilityId == agreement.FacilityId, cancellationToken);
                if (ticket != null)
                {
                    ticket.Status = TicketStatusConstants.Resolved;
                    ticket.Resolution = TruncateText($"Đã xử lý: Chuyển sang kho {newUnit.UnitCode}. Lý do: {request.Reason}", 255);
                    ticket.ResolvedAt = now;
                    ticket.UpdatedAt = now;
                }
            }

            agreement.UpdatedAt = now;

            await _dbContext.SaveChangesAsync(cancellationToken);
            if (transaction != null) await transaction.CommitAsync(cancellationToken);

            await DispatchManagerUserNotificationOrFallbackAsync(
                agreement.CustomerId,
                NotificationTemplateCodes.UnitReassignedCustomer,
                _notificationSettings.NotifyOnUnitReassignment,
                new Dictionary<string, string?>
                {
                    ["AgreementNo"] = agreement.AgreementNo,
                    ["OldUnitCode"] = oldUnit.UnitCode,
                    ["NewUnitCode"] = newUnit.UnitCode,
                    ["Reason"] = string.IsNullOrWhiteSpace(request.Reason) ? string.Empty : request.Reason.Trim()
                },
                new { agreementId = agreement.Id, agreementNo = agreement.AgreementNo, oldUnitId = oldUnit.Id, newUnitId = newUnit.Id, newUnitCode = newUnit.UnitCode },
                $"unit-reassign-{agreement.Id}-{newUnit.Id}",
                $"Đổi ô kho mới HĐ #{agreement.AgreementNo}",
                $"Hợp đồng #{agreement.AgreementNo} đã được chuyển từ ô {oldUnit.UnitCode} sang ô {newUnit.UnitCode}.",
                cancellationToken);

            _logger.LogInformation("Manager {UserId} reassigned agreement #{AgreementNo} from unit {OldUnit} to unit {NewUnit}. Reason: {Reason}",
                currentUserId, agreement.AgreementNo, oldUnit.UnitCode, newUnit.UnitCode, request.Reason);

            return new ManagerReassignUnitResponseDto
            {
                AgreementId = agreement.Id,
                AgreementNo = agreement.AgreementNo,
                CustomerId = agreement.CustomerId,
                CustomerName = agreement.Customer.FullName,
                FacilityId = agreement.FacilityId,
                OldStorageUnitId = oldUnit.Id,
                OldUnitCode = oldUnit.UnitCode,
                OldUnitStatus = oldUnit.PhysicalStatus,
                NewStorageUnitId = newUnit.Id,
                NewUnitCode = newUnit.UnitCode,
                NewUnitStatus = newUnit.PhysicalStatus,
                NewUnitTypeName = newUnit.UnitType.Name,
                NewPinCode = randomPin,
                Reason = request.Reason,
                ReassignedAt = now,
                Message = $"Customer successfully reassigned from unit {oldUnit.UnitCode} to equivalent unit {newUnit.UnitCode}. New PIN: {randomPin}."
            };
        }
        catch (DbUpdateConcurrencyException)
        {
            if (transaction != null) await transaction.RollbackAsync(cancellationToken);
            throw AppException.FromError(ManagerErrors.TargetUnitNotAvailable);
        }
        catch
        {
            if (transaction != null) await transaction.RollbackAsync(cancellationToken);
            throw;
        }
        finally
        {
            if (transaction != null) await transaction.DisposeAsync();
        }

    }



    public async Task<ManagerEmergencyCancelRefundResponseDto> EmergencyCancelAndRefundAgreementAsync(
        long agreementId,
        ManagerEmergencyCancelRefundRequest request,
        long currentUserId,
        bool isSystemAdmin,
        CancellationToken cancellationToken = default)
    {
        var agreement = await _dbContext.RentalAgreements
            .Include(a => a.Customer)
                .ThenInclude(c => c.User)
            .Include(a => a.UnitAllocations.Where(ua => ua.Status == AllocationStatusConstants.Active))
                .ThenInclude(ua => ua.StorageUnit)
            .FirstOrDefaultAsync(a => a.Id == agreementId, cancellationToken);

        if (agreement == null)
            throw AppException.FromError(ManagerErrors.AgreementNotFound);

        await EnsureFacilityAccessAsync(agreement.FacilityId, currentUserId, isSystemAdmin, cancellationToken);

        if (agreement.Status is RentalAgreementStatusConstants.Cancelled
            or RentalAgreementStatusConstants.Completed
            or RentalAgreementStatusConstants.Terminated)
        {
            throw AppException.FromError(ManagerErrors.AgreementAlreadyClosed);
        }

        var reservation = agreement.ReservationId > 0
            ? await _dbContext.Reservations
                .Include(r => r.UnitAllocation)
                    .ThenInclude(ua => ua!.StorageUnit)
                .FirstOrDefaultAsync(r => r.Id == agreement.ReservationId, cancellationToken)
            : null;

        var activeAlloc = agreement.UnitAllocations.FirstOrDefault(ua => ua.Status == AllocationStatusConstants.Active)
            ?? (reservation?.UnitAllocation is { Status: AllocationStatusConstants.Active } rsvAlloc ? rsvAlloc : null);

        var oldUnit = activeAlloc?.StorageUnit ?? (activeAlloc != null
            ? await _dbContext.StorageUnits.FirstOrDefaultAsync(u => u.Id == activeAlloc.StorageUnitId, cancellationToken)
            : null);

        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        IDbContextTransaction? transaction = _dbContext.Database.IsRelational() && _dbContext.Database.CurrentTransaction == null
            ? await _dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;

        try
        {
            // 1. Release active allocation (agreement rental allocation or pre-check-in reservation hold)
            if (activeAlloc != null)
            {
                activeAlloc.Status = AllocationStatusConstants.Released;
                activeAlloc.EndedAt = now;
                if (today > activeAlloc.AllocationStartDate)
                {
                    activeAlloc.AllocationEndDate = today;
                }
                else if (activeAlloc.AllocationEndDate <= activeAlloc.AllocationStartDate)
                {
                    activeAlloc.AllocationEndDate = activeAlloc.AllocationStartDate.AddDays(1);
                }
            }

            if (reservation != null && reservation.Status is ReservationStatusConstants.Pending
                or ReservationStatusConstants.AwaitingDeposit
                or ReservationStatusConstants.Confirmed)
            {
                reservation.Status = ReservationStatusConstants.Cancelled;
                reservation.CancelledAt = now;
                reservation.CancellationReason = TruncateText(request.Reason, 255);
                reservation.UpdatedAt = now;
            }

            // 2. Put unit into maintenance with lock notes
            if (oldUnit != null)
            {
                if (oldUnit.PhysicalStatus != StorageUnitStatusConstants.Maintenance &&
                    oldUnit.PhysicalStatus != StorageUnitStatusConstants.UnderMaintenanceValue)
                {
                    var previousStatus = oldUnit.PhysicalStatus;
                    oldUnit.PhysicalStatus = StorageUnitStatusConstants.Maintenance;
                    _dbContext.UnitStatusHistories.Add(new UnitStatusHistory
                    {
                        StorageUnitId = oldUnit.Id,
                        OldStatus = previousStatus,
                        NewStatus = StorageUnitStatusConstants.Maintenance,
                        Reason = TruncateText($"Emergency cancel & full refund: {request.Reason}", 255),
                        ChangedBy = currentUserId,
                        ChangedAt = now
                    });
                }

                oldUnit.Notes = TruncateText($"[LOCKED_BY:{currentUserId}:Manager] Sự cố Check-in - Hết kho thay thế: {request.Reason}", 250);
                oldUnit.UpdatedAt = now;
            }

            // 3. Mark agreement cancelled & void unpaid invoices
            agreement.Status = RentalAgreementStatusConstants.Cancelled;
            agreement.ActualEndDate = today;
            agreement.UpdatedAt = now;

            var unpaidInvoices = await _dbContext.Invoices
                .Where(inv => (inv.AgreementId == agreement.Id ||
                              (agreement.ReservationId > 0 && inv.ReservationId == agreement.ReservationId)) &&
                              (inv.Status == InvoiceStatusConstants.Draft ||
                               inv.Status == InvoiceStatusConstants.Open ||
                               inv.Status == InvoiceStatusConstants.Overdue))
                .ToListAsync(cancellationToken);
            foreach (var inv in unpaidInvoices)
            {
                inv.Status = InvoiceStatusConstants.Voided;
                inv.VoidedAt = now;
                inv.UpdatedAt = now;
            }

            // 4. Revoke active access credentials
            var credentials = await _dbContext.AccessCredentials
                .Where(c => c.AgreementId == agreement.Id && c.Status == CredentialStatusConstants.Active)
                .ToListAsync(cancellationToken);

            foreach (var cred in credentials)
            {
                cred.Status = CredentialStatusConstants.Revoked;
                cred.RevokedAt = now;
            }

            // 5. Resolve ticket if provided
            if (request.TicketId.HasValue && request.TicketId.Value > 0)
            {
                var ticket = await _dbContext.SupportTickets
                    .FirstOrDefaultAsync(t => t.Id == request.TicketId.Value && t.FacilityId == agreement.FacilityId, cancellationToken);
                if (ticket != null)
                {
                    ticket.Status = TicketStatusConstants.Resolved;
                    ticket.Resolution = TruncateText($"Đã xử lý: Hủy hợp đồng #{agreement.AgreementNo} và hoàn tiền 100% ({request.Reason}).", 255);
                    ticket.ResolvedAt = now;
                    ticket.UpdatedAt = now;
                }
            }

            // 6. Calculate remaining refundable balance across settled payments & satisfy trg_refunds_guard
            var settledPayments = await _dbContext.Payments
                .Include(p => p.TargetInvoice)
                .Where(p => (p.Status == PaymentConstants.StatusSucceeded ||
                             p.Status == PaymentConstants.StatusPartiallyRefunded) &&
                            ((p.TargetInvoice != null && p.TargetInvoice.AgreementId == agreement.Id) ||
                             (agreement.ReservationId > 0 && p.TargetInvoice != null && p.TargetInvoice.ReservationId == agreement.ReservationId)))
                .OrderBy(p => p.Id)
                .ToListAsync(cancellationToken);

            var empProfile = await _dbContext.EmployeeProfiles.FirstOrDefaultAsync(ep => ep.UserId == currentUserId, cancellationToken);
            long decidedByEmpId = empProfile != null
                ? currentUserId
                : await _dbContext.EmployeeProfiles.Select(ep => ep.UserId).FirstOrDefaultAsync(cancellationToken);

            var createdRefunds = new List<Refund>();
            decimal totalRefundAmount = 0m;

            if (settledPayments.Count > 0)
            {
                var paymentIds = settledPayments.Select(p => p.Id).ToList();
                var existingRefundsByPayment = await _dbContext.Refunds
                    .AsNoTracking()
                    .Where(r => paymentIds.Contains(r.PaymentId) &&
                                r.Status != "failed" &&
                                r.Status != RefundStatusConstants.Rejected)
                    .GroupBy(r => r.PaymentId)
                    .Select(g => new { PaymentId = g.Key, Total = g.Sum(x => x.Amount) })
                    .ToDictionaryAsync(x => x.PaymentId, x => x.Total, cancellationToken);

                foreach (var srcPayment in settledPayments)
                {
                    var alreadyRefunded = existingRefundsByPayment.GetValueOrDefault(srcPayment.Id, 0m);
                    var remainingRefundable = srcPayment.Amount - alreadyRefunded;
                    if (remainingRefundable <= 0m)
                        continue;

                    var refundItem = new Refund
                    {
                        PaymentId = srcPayment.Id,
                        AgreementId = agreement.Id,
                        Amount = remainingRefundable,
                        Currency = srcPayment.Currency ?? PaymentConstants.CurrencyVnd,
                        Reason = TruncateText($"Hủy HĐ #{agreement.AgreementNo} & hoàn tiền 100%: {request.Reason}", 255),
                        Provider = srcPayment.Provider ?? PaymentConstants.ProviderManual,
                        IdempotencyKey = $"REFUND-EMERGENCY-CANCEL-{agreement.Id}-{srcPayment.Id}-{now.ToUnixTimeSeconds()}",
                        Status = RefundStatusConstants.Approved,
                        RequestedBy = currentUserId,
                        CreatedAt = now,
                        UpdatedAt = now
                    };
                    _dbContext.Refunds.Add(refundItem);
                    createdRefunds.Add(refundItem);
                    totalRefundAmount += remainingRefundable;
                }
            }
            else
            {
                var deposit = agreement.DepositSnapshot > 0 ? agreement.DepositSnapshot : agreement.DepositBalance;
                var rent = agreement.MonthlyRateSnapshot;
                totalRefundAmount = Math.Max(0m, deposit + rent);

                if (totalRefundAmount > 0m)
                {
                    var depInvoice = new Invoice
                    {
                        InvoiceNo = $"INV-CANC-{agreement.Id}-{now.ToUnixTimeSeconds()}",
                        AgreementId = agreement.Id,
                        CustomerId = agreement.CustomerId,
                        BillingPeriod = $"REF-{now:yyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpper()}",
                        IssueDate = today,
                        DueDate = today,
                        Currency = PaymentConstants.CurrencyVnd,
                        SubtotalAmount = totalRefundAmount,
                        TaxAmount = 0m,
                        TotalAmount = totalRefundAmount,
                        PaidAmount = totalRefundAmount,
                        Status = InvoiceStatusConstants.Paid,
                        CreatedAt = now,
                        UpdatedAt = now
                    };
                    _dbContext.Invoices.Add(depInvoice);
                    await _dbContext.SaveChangesAsync(cancellationToken);

                    var syntheticPayment = new Payment
                    {
                        CustomerId = agreement.CustomerId,
                        TargetInvoiceId = depInvoice.Id,
                        Amount = totalRefundAmount,
                        Currency = PaymentConstants.CurrencyVnd,
                        Method = PaymentConstants.MethodBankTransfer,
                        Provider = PaymentConstants.ProviderManual,
                        IdempotencyKey = $"PAY-CANC-{agreement.Id}-{now.ToUnixTimeSeconds()}",
                        Status = PaymentConstants.StatusSucceeded,
                        PaidAt = now,
                        Metadata = "{}",
                        CreatedAt = now,
                        UpdatedAt = now
                    };
                    _dbContext.Payments.Add(syntheticPayment);
                    await _dbContext.SaveChangesAsync(cancellationToken);

                    var refundItem = new Refund
                    {
                        PaymentId = syntheticPayment.Id,
                        AgreementId = agreement.Id,
                        Amount = totalRefundAmount,
                        Currency = PaymentConstants.CurrencyVnd,
                        Reason = TruncateText($"Hủy HĐ #{agreement.AgreementNo} & hoàn tiền 100%: {request.Reason}", 255),
                        Provider = PaymentConstants.ProviderManual,
                        IdempotencyKey = $"REFUND-EMERGENCY-CANCEL-{agreement.Id}-{now.ToUnixTimeSeconds()}",
                        Status = RefundStatusConstants.Approved,
                        RequestedBy = currentUserId,
                        CreatedAt = now,
                        UpdatedAt = now
                    };
                    _dbContext.Refunds.Add(refundItem);
                    createdRefunds.Add(refundItem);
                }
            }

            if (createdRefunds.Count > 0)
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
                var approvalReason = TruncateText($"Emergency cancel approved: {request.Reason}", 255);
                foreach (var createdRefund in createdRefunds)
                {
                    _dbContext.RefundApprovals.Add(new RefundApproval
                    {
                        RefundId = createdRefund.Id,
                        Decision = "approved",
                        DecidedBy = decidedByEmpId,
                        Reason = approvalReason,
                        DecidedAt = now
                    });
                }
            }

            // 7. Send in-app notification to customer
            var customerUserId = agreement.Customer?.UserId;
            if (customerUserId.HasValue)
            {
                _dbContext.Notifications.Add(new Notification
                {
                    UserId = customerUserId.Value,
                    Channel = "in_app",
                    TemplateCode = "AGREEMENT_CANCELLED_FULL_REFUND",
                    Subject = TruncateText($"[Hủy hợp đồng & Hoàn tiền 100%] HĐ #{agreement.AgreementNo}", 255),
                    Payload = System.Text.Json.JsonSerializer.Serialize(new
                    {
                        agreementId = agreement.Id,
                        agreementNo = agreement.AgreementNo,
                        amount = totalRefundAmount,
                        message = $"Hợp đồng #{agreement.AgreementNo} đã được hủy do cơ sở không còn kho thay thế sự cố. Khoản tiền {totalRefundAmount:N0} VND đã được duyệt hoàn 100% cho bạn."
                    }),
                    Status = "pending",
                    ScheduledAt = now,
                    CreatedAt = now
                });
            }

            await _dbContext.SaveChangesAsync(cancellationToken);
            if (transaction != null) await transaction.CommitAsync(cancellationToken);

            var primaryRefund = createdRefunds.FirstOrDefault();

            _logger.LogInformation("Manager {UserId} emergency-cancelled agreement #{AgreementNo} with 100% refund {Amount} VND due to no replacement units. Unit {UnitCode} put into maintenance.",
                currentUserId, agreement.AgreementNo, totalRefundAmount, oldUnit?.UnitCode);

            return new ManagerEmergencyCancelRefundResponseDto
            {
                AgreementId = agreement.Id,
                AgreementNo = agreement.AgreementNo,
                CustomerId = agreement.CustomerId,
                CustomerName = agreement.Customer?.FullName ?? "Khách hàng",
                StorageUnitId = oldUnit?.Id ?? 0,
                UnitCode = oldUnit?.UnitCode ?? "—",
                TotalRefundAmount = totalRefundAmount,
                RefundId = primaryRefund?.Id,
                RefundStatus = primaryRefund?.Status ?? "none",
                AgreementStatus = agreement.Status,
                UnitStatus = oldUnit?.PhysicalStatus ?? StorageUnitStatusConstants.Maintenance,
                CancelledAt = now,
                Message = $"Đã hủy hợp đồng #{agreement.AgreementNo} và phê duyệt hoàn trả 100% ({totalRefundAmount:N0} VNĐ) cho khách hàng thành công."
            };
        }
        catch
        {
            if (transaction != null) await transaction.RollbackAsync(cancellationToken);
            throw;
        }
        finally
        {
            if (transaction != null) await transaction.DisposeAsync();
        }
    }

    private static string TruncateText(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }



    public async Task<IReadOnlyList<ManagerDelinquencyCaseDto>> GetDelinquentCasesAsync(

        long facilityId,

        long currentUserId,

        bool isSystemAdmin,

        CancellationToken cancellationToken = default)

    {

        await EnsureFacilityAccessAsync(facilityId, currentUserId, isSystemAdmin, cancellationToken);

        var nowSync = DateTimeOffset.UtcNow;

        var todaySync = DateOnly.FromDateTime(DateTime.UtcNow);



        // Auto-sync delinquent cases for overdue agreements with unpaid invoices or past-due end date

        var existingAgreementIds = await _dbContext.DelinquencyCases

            .Where(dc => dc.Agreement.FacilityId == facilityId)

            .Select(dc => dc.AgreementId)

            .ToListAsync(cancellationToken);



        var candidateAgreements = await _dbContext.RentalAgreements

            .Include(a => a.Invoices)

            .Where(a => a.FacilityId == facilityId &&

                        (a.Status == RentalAgreementStatusConstants.Active || a.Status == RentalAgreementStatusConstants.ExpiringSoon || a.Status == RentalAgreementStatusConstants.Overdue || a.Status == RentalAgreementStatusConstants.CheckoutPending || a.Status == RentalAgreementStatusConstants.Defaulted) &&

                        !existingAgreementIds.Contains(a.Id))

            .ToListAsync(cancellationToken);



        bool hasNewCases = false;

        foreach (var agr in candidateAgreements)

        {

            var unpaid = agr.Invoices

                .Where(i => i.DueDate < todaySync && i.Status != InvoiceStatusConstants.Paid && i.Status != InvoiceStatusConstants.Voided && (i.TotalAmount - i.PaidAmount) > 0)

                .ToList();

            var isPastEndDate = agr.EndDate < todaySync;

            if (unpaid.Count > 0 || isPastEndDate)

            {

                var debt = unpaid.Sum(i => i.TotalAmount - i.PaidAmount);

                if (debt <= 0 && isPastEndDate)

                {

                    debt = agr.MonthlyRateSnapshot;

                }

                var earliestDueDate = unpaid.OrderBy(i => i.DueDate).Select(i => (DateOnly?)i.DueDate).FirstOrDefault() ?? agr.EndDate;

                var policy = await _dbContext.PolicyVersions
                    .AsNoTracking()
                    .Where(p => p.PolicyType == OperationsConstants.PolicyTypeOverdue)
                    .OrderByDescending(p => p.ValidFrom)
                    .FirstOrDefaultAsync(cancellationToken);
                int policyGraceDays = 0;
                if (!string.IsNullOrWhiteSpace(policy?.Content))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(policy.Content);
                        if (doc.RootElement.TryGetProperty("grace_days", out var g) && g.TryGetInt32(out var gv))
                            policyGraceDays = Math.Max(0, gv);
                    }
                    catch (JsonException) { }
                }

                var graceEnd = new DateTimeOffset(earliestDueDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddDays(policyGraceDays);

                var targetInvoiceId = unpaid.OrderBy(i => i.DueDate).Select(i => i.Id).FirstOrDefault();
                if (targetInvoiceId == 0)
                {
                    targetInvoiceId = agr.Invoices.OrderByDescending(i => i.Id).Select(i => i.Id).FirstOrDefault();
                }
                if (targetInvoiceId > 0)
                {
                    var openedAt = graceEnd < nowSync ? graceEnd.AddDays(-policyGraceDays) : nowSync;
                    var caseStatus = nowSync <= graceEnd ? DelinquencyCaseStatusConstants.Grace : DelinquencyCaseStatusConstants.Delinquent;
                    _dbContext.DelinquencyCases.Add(new DelinquencyCase
                    {
                        AgreementId = agr.Id,
                        InvoiceId = targetInvoiceId,
                        OutstandingSnapshot = debt,
                        GraceEndsAt = graceEnd,
                        Status = caseStatus,
                        OpenedAt = openedAt,
                        Notes = $"Tự động mở hồ sơ công nợ quá hạn do nợ chưa thanh toán hoặc hợp đồng đã kết thúc."
                    });
                    hasNewCases = true;
                }

            }

        }

        if (hasNewCases)

        {

            await _dbContext.SaveChangesAsync(cancellationToken);

        }



        var cases = await _dbContext.DelinquencyCases

            .AsNoTracking()

            .Include(d => d.Agreement)

                .ThenInclude(a => a.Customer)

                    .ThenInclude(c => c.User)

            .Include(d => d.Agreement)

                .ThenInclude(a => a.UnitAllocations)

                    .ThenInclude(ua => ua.StorageUnit)

            .Include(d => d.DelinquencyActions)

                .ThenInclude(da => da.PerformedByNavigation)

            .Where(d => d.Agreement.FacilityId == facilityId)

            .OrderByDescending(d => d.OpenedAt)

            .ToListAsync(cancellationToken);



        var now = DateTimeOffset.UtcNow;

        var result = cases.Select(d =>
        {
            var overdueDays = (int)(now - d.GraceEndsAt).TotalDays;
            var activeAlloc = d.Agreement.UnitAllocations.FirstOrDefault(u => u.Status == AllocationStatusConstants.Active)
                ?? d.Agreement.UnitAllocations.OrderByDescending(u => u.Id).FirstOrDefault();
            var isResolved = string.Equals(d.Status, DelinquencyCaseStatusConstants.Cured, StringComparison.OrdinalIgnoreCase)
                || string.Equals(d.Status, DelinquencyCaseStatusConstants.Waived, StringComparison.OrdinalIgnoreCase);

            return new ManagerDelinquencyCaseDto
            {
                Id = d.Id,
                AgreementId = d.AgreementId,
                AgreementNo = d.Agreement.AgreementNo,
                UnitCode = activeAlloc?.StorageUnit?.UnitCode ?? string.Empty,
                CustomerId = d.Agreement.CustomerId,
                CustomerName = d.Agreement.Customer.FullName,
                CustomerPhone = d.Agreement.Customer.User.PhoneNumber,
                Status = d.Status,
                OutstandingSnapshot = isResolved ? 0m : d.OutstandingSnapshot,
                CurrentDebt = isResolved ? 0m : d.OutstandingSnapshot,
                OverdueDays = isResolved ? 0 : Math.Max(0, overdueDays),

                OpenedAt = d.OpenedAt,

                GraceEndsAt = d.GraceEndsAt,

                ResolvedAt = d.ResolvedAt,

                Notes = d.Notes,

                Actions = d.DelinquencyActions

                    .OrderByDescending(a => a.OccurredAt)

                    .Select(a => new ManagerDelinquencyActionDto

                    {

                        Id = a.Id,

                        ActionType = a.ActionType,

                        PerformedBy = a.PerformedBy,

                        PerformedByName = a.PerformedByNavigation?.Email,

                        Details = a.Details,

                        OccurredAt = a.OccurredAt

                    })

                    .ToList()

            };

        }).ToList();



        return result;

    }



    public async Task<ManagerDelinquencyActionDto> AddDelinquencyActionAsync(

        long caseId,

        ManagerAddDelinquencyActionRequest request,

        long currentUserId,

        bool isSystemAdmin,

        CancellationToken cancellationToken = default)

    {

        var dCase = await _dbContext.DelinquencyCases
            .Include(d => d.Agreement)
            .FirstOrDefaultAsync(d => d.Id == caseId, cancellationToken);



        if (dCase == null)

        {

            throw AppException.FromError(ManagerErrors.DelinquencyCaseNotFound);

        }



        await EnsureFacilityAccessAsync(dCase.Agreement.FacilityId, currentUserId, isSystemAdmin, cancellationToken);



        var actionType = request.ActionType.Trim().ToLowerInvariant();

        if (!DelinquencyActionTypeConstants.All.Contains(actionType))

        {

            throw AppException.FromError(ManagerErrors.InvalidActionType);

        }



        var detailsObj = new
        {
            note = request.Note ?? string.Empty,
            lateFeeAmount = request.LateFeeAmount,
            registeredBy = currentUserId
        };

        var jsonDetails = JsonSerializer.Serialize(detailsObj);

        var now = DateTimeOffset.UtcNow;

        if (actionType == DelinquencyActionTypeConstants.LateFeeAdded && request.LateFeeAmount.HasValue && request.LateFeeAmount.Value > 0m)
        {
            var targetInvoice = await _dbContext.Invoices.FirstOrDefaultAsync(i => i.Id == dCase.InvoiceId, cancellationToken);
            if (targetInvoice != null)
            {
                var feeAmt = request.LateFeeAmount.Value;
                _dbContext.InvoiceLines.Add(new InvoiceLine
                {
                    InvoiceId = targetInvoice.Id,
                    LineType = InvoiceLineTypeConstants.LateFee,
                    Description = string.IsNullOrWhiteSpace(request.Note)
                        ? $"Phí phạt quá hạn thủ công ({now:yyyy-MM-dd})"
                        : request.Note.Trim(),
                    Quantity = 1,
                    UnitPrice = feeAmt,
                    LineAmount = feeAmt,
                    Metadata = JsonSerializer.Serialize(new { manualBy = currentUserId, amount = feeAmt })
                });

                if (_dbContext.Database.IsSqlServer())
                {
                    await _dbContext.SaveChangesAsync(cancellationToken);
                    await _dbContext.Entry(targetInvoice).ReloadAsync(cancellationToken);
                }
                else
                {
                    targetInvoice.SubtotalAmount += feeAmt;
                    targetInvoice.TotalAmount += feeAmt;
                    targetInvoice.UpdatedAt = now;
                }
                dCase.OutstandingSnapshot = Math.Max(1m, targetInvoice.TotalAmount - targetInvoice.PaidAmount);
            }
        }

        if (actionType == DelinquencyActionTypeConstants.CredentialSuspended)
        {
            var activeCreds = await _dbContext.AccessCredentials
                .Where(c => c.AgreementId == dCase.AgreementId && (c.Status == CredentialStatusConstants.Active || c.Status == CredentialStatusConstants.Pending))
                .ToListAsync(cancellationToken);
            foreach (var cred in activeCreds)
            {
                cred.Status = CredentialStatusConstants.Suspended;
                cred.RevokedAt = null;
            }
        }

        var action = new DelinquencyAction

        {

            DelinquencyCaseId = dCase.Id,

            ActionType = actionType,

            PerformedBy = currentUserId,

            Details = jsonDetails,

            OccurredAt = now

        };



        _dbContext.DelinquencyActions.Add(action);



        if (!string.IsNullOrWhiteSpace(request.UpdateCaseStatus))

        {

            var newStatus = request.UpdateCaseStatus.Trim().ToLowerInvariant();

            if (DelinquencyCaseStatusConstants.All.Contains(newStatus))

            {

                dCase.Status = newStatus;

                if (newStatus == DelinquencyCaseStatusConstants.Cured || newStatus == DelinquencyCaseStatusConstants.Waived)

                {

                    dCase.ResolvedAt = now;

                }

            }

        }



        await _dbContext.SaveChangesAsync(cancellationToken);



        return new ManagerDelinquencyActionDto

        {

            Id = action.Id,

            ActionType = action.ActionType,

            PerformedBy = currentUserId,

            Details = action.Details,

            OccurredAt = action.OccurredAt

        };

    }
}
