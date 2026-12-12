using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Customer.Rentals;
using ThreeKnightStorage.Contracts.Customer.SupportTickets;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Common;
using ThreeKnightStorage.Infrastructure.Persistence;

namespace ThreeKnightStorage.Infrastructure.Services;

public class CustomerSupportTicketService : ICustomerSupportTicketService
{
    private readonly ThreeKnightStorageDbContext _dbContext;
    private readonly INotificationService? _notificationService;
    private readonly NotificationSettings _notificationSettings;
    private readonly RentalSettings _rentalSettings;

    public CustomerSupportTicketService(
        ThreeKnightStorageDbContext dbContext,
        INotificationService? notificationService = null,
        IOptions<NotificationSettings>? notificationOptions = null,
        IOptions<RentalSettings>? rentalOptions = null)
    {
        _dbContext = dbContext;
        _notificationService = notificationService;
        _notificationSettings = notificationOptions?.Value ?? new NotificationSettings();
        _rentalSettings = rentalOptions?.Value ?? new RentalSettings();
    }

    public async Task<SupportTicketSummaryDto> CreateTicketAsync(long customerId, CreateSupportTicketRequest request, CancellationToken cancellationToken = default)
    {
        var facilityExists = await _dbContext.Facilities.AnyAsync(f => f.Id == request.FacilityId, cancellationToken);
        if (!facilityExists)
            throw AppException.FromError(TicketErrors.FacilityNotFound);

        var effectiveStorageUnitId = request.StorageUnitId;
        if (request.AgreementId.HasValue)
        {
            var agreementValid = await _dbContext.RentalAgreements
                .AnyAsync(a => a.Id == request.AgreementId && a.CustomerId == customerId && a.FacilityId == request.FacilityId, cancellationToken);
            if (!agreementValid)
                throw AppException.FromError(TicketErrors.AgreementNotFound);

            if (!effectiveStorageUnitId.HasValue)
            {
                effectiveStorageUnitId = await _dbContext.UnitAllocations
                    .Where(ua => ua.AgreementId == request.AgreementId.Value && ua.Status == AllocationStatusConstants.Active)
                    .Select(ua => (long?)ua.StorageUnitId)
                    .FirstOrDefaultAsync(cancellationToken);
            }
        }

        if (effectiveStorageUnitId.HasValue)
        {
            var unitValid = await _dbContext.StorageUnits
                .AnyAsync(u => u.Id == effectiveStorageUnitId && u.FacilityId == request.FacilityId, cancellationToken);
            if (!unitValid)
                throw AppException.FromError(TicketErrors.StorageUnitNotFound);
        }

        if (request.AgreementId.HasValue && effectiveStorageUnitId.HasValue)
        {
            var unitBelongsToAgreement = await _dbContext.UnitAllocations
                .AnyAsync(ua => ua.AgreementId == request.AgreementId.Value && ua.StorageUnitId == effectiveStorageUnitId.Value, cancellationToken);
            if (!unitBelongsToAgreement)
                throw AppException.FromError(TicketErrors.StorageUnitNotBelongToAgreement);
        }

        var category = request.Category?.ToLowerInvariant() ?? string.Empty;
        if (!TicketCategoryConstants.All.Contains(category))
            throw AppException.FromError(TicketErrors.InvalidCategory);

        var priority = string.IsNullOrWhiteSpace(request.Priority)
            ? TicketPriorityConstants.Normal
            : request.Priority.ToLowerInvariant();

        if (!TicketPriorityConstants.All.Contains(priority))
            throw AppException.FromError(TicketErrors.InvalidPriority);

        var ticketNo = TicketConstants.GenerateTicketNo();

        var ticket = new SupportTicket
        {
            TicketNo = ticketNo,
            CustomerId = customerId,
            FacilityId = request.FacilityId,
            AgreementId = request.AgreementId,
            StorageUnitId = effectiveStorageUnitId,
            Category = category,
            Priority = priority,
            Subject = request.Subject,
            Description = request.Description,
            Status = (category == TicketCategoryConstants.Maintenance || category == TicketCategoryConstants.Unit) 
                ? TicketStatusConstants.PendingManagerReview 
                : TicketStatusConstants.Open,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        if (request.Attachments != null && request.Attachments.Any())
        {
            foreach (var att in request.Attachments)
            {
                var attachment = new TicketAttachment
                {
                    UploadedBy = customerId,
                    FileName = att.FileName,
                    MimeType = att.MimeType,
                    FileSizeBytes = att.FileSizeBytes,
                    ObjectUrl = att.ObjectUrl,
                    Sha256 = att.Sha256,
                    CreatedAt = DateTimeOffset.UtcNow
                };
                ticket.TicketAttachments.Add(attachment);
            }
        }

        _dbContext.SupportTickets.Add(ticket);
        await _dbContext.SaveChangesAsync(cancellationToken);

        if (ticket.AgreementId.HasValue)
        {
            await CaptureStoredItemsSnapshotForTicketAsync(customerId, ticket, cancellationToken);
        }

        var facility = await _dbContext.Facilities
            .AsNoTracking()
            .Where(f => f.Id == ticket.FacilityId)
            .Select(f => new { f.Code, f.Name })
            .FirstOrDefaultAsync(cancellationToken);
        var facilityCode = facility?.Code;
        var facilityName = facility?.Name ?? facilityCode ?? TicketConstants.DefaultFacilityName;

        if (_notificationService != null && _notificationSettings.NotifyOnSupportTicketEvents)
        {
            await _notificationService.DispatchToFacilityRolesAsync(
                new NotificationDispatchRequest(
                    TemplateCode: NotificationTemplateCodes.SupportTicketCreatedFacility,
                    Tokens: new Dictionary<string, string?>
                    {
                        ["TicketNo"] = ticket.TicketNo,
                        ["Category"] = ticket.Category,
                        ["Priority"] = ticket.Priority,
                        ["Subject"] = ticket.Subject,
                        ["FacilityName"] = facilityName
                    },
                    Data: new
                    {
                        ticketId = ticket.Id,
                        ticketNo = ticket.TicketNo,
                        facilityId = ticket.FacilityId,
                        category = ticket.Category,
                        priority = ticket.Priority
                    },
                    DeduplicationKeyPrefix: $"ticket-created-{ticket.Id}"),
                ticket.FacilityId,
                _notificationSettings.FacilityOperationsRoles,
                cancellationToken);
        }

        return new SupportTicketSummaryDto(
            Id: ticket.Id,
            TicketNo: ticket.TicketNo,
            FacilityId: ticket.FacilityId,
            FacilityName: facilityCode ?? TicketConstants.DefaultFacilityName,
            Category: ticket.Category,
            Priority: ticket.Priority,
            Subject: ticket.Subject,
            Status: ticket.Status,
            DisplayStatus: GetDisplayStatus(ticket.Status),
            CreatedAt: ticket.CreatedAt,
            ResolvedAt: ticket.ResolvedAt,
            RatingScore: null
        );
    }

    public async Task<IReadOnlyList<SupportTicketSummaryDto>> GetCustomerTicketsAsync(long customerId, string? status = null, CancellationToken cancellationToken = default)
    {
        var query = _dbContext.SupportTickets
            .AsNoTracking()
            .Include(t => t.Facility)
            .Include(t => t.ServiceRating)
            .Include(t => t.Agreement)
            .Where(t => t.CustomerId == customerId)
            .Where(t => !t.Subject.StartsWith("[INTERNAL]") &&
                        !(t.Category == MaintenanceCategoryConstants.Cleaning && t.Agreement != null &&
                          (t.Agreement.Status == RentalAgreementStatusConstants.Terminated || t.Agreement.Status == RentalAgreementStatusConstants.Completed)));

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(t => t.Status == status);
        }

        var tickets = await query.OrderByDescending(t => t.CreatedAt).ToListAsync(cancellationToken);

        return tickets.Select(t => new SupportTicketSummaryDto(
            Id: t.Id,
            TicketNo: t.TicketNo,
            FacilityId: t.FacilityId,
            FacilityName: t.Facility.Code,
            Category: t.Category,
            Priority: t.Priority,
            Subject: t.Subject,
            Status: t.Status,
            DisplayStatus: GetDisplayStatus(t.Status),
            CreatedAt: t.CreatedAt,
            ResolvedAt: t.ResolvedAt,
            RatingScore: t.ServiceRating?.Score
        )).ToList();
    }

    public async Task<SupportTicketDetailDto> GetTicketDetailAsync(long customerId, long ticketId, CancellationToken cancellationToken = default)
    {
        var ticket = await _dbContext.SupportTickets
            .AsNoTracking()
            .Include(t => t.Facility)
            .Include(t => t.StorageUnit)
            .Include(t => t.ServiceRating)
            .Include(t => t.TicketAttachments.Where(a => a.MessageId == null))
            .Include(t => t.TicketMessages.Where(m => !m.IsInternal))
                .ThenInclude(m => m.AuthorUser!)
                    .ThenInclude(u => u.CustomerProfile)
            .Include(t => t.TicketMessages.Where(m => !m.IsInternal))
                .ThenInclude(m => m.AuthorUser!)
                    .ThenInclude(u => u.EmployeeProfile)
            .Include(t => t.TicketMessages.Where(m => !m.IsInternal))
                .ThenInclude(m => m.TicketAttachmentMessages)
            .FirstOrDefaultAsync(t => t.Id == ticketId && t.CustomerId == customerId && !t.Subject.StartsWith("[INTERNAL]"), cancellationToken);

        if (ticket == null)
            throw AppException.FromError(TicketErrors.TicketNotFound);

        var messages = ticket.TicketMessages.OrderBy(m => m.CreatedAt).Select(m => new TicketMessageDto(
            Id: m.Id,
            TicketId: m.TicketId,
            AuthorUserId: m.AuthorUserId,
            AuthorName: m.AuthorUser?.CustomerProfile?.FullName ?? m.AuthorUser?.EmployeeProfile?.FullName,
            AuthorRole: m.AuthorUser?.CustomerProfile != null ? RoleConstants.CustomerDisplay : m.AuthorUser?.EmployeeProfile != null ? RoleConstants.StaffDisplay : null,
            Body: m.Body,
            CreatedAt: m.CreatedAt,
            Attachments: m.TicketAttachmentMessages.Select(a => new TicketAttachmentDto(
                Id: a.Id,
                TicketId: a.TicketId,
                MessageId: a.MessageId,
                UploadedBy: a.UploadedBy,
                FileName: a.FileName,
                MimeType: a.MimeType,
                FileSizeBytes: a.FileSizeBytes,
                ObjectUrl: a.ObjectUrl,
                CreatedAt: a.CreatedAt
            )).ToList()
        )).ToList();

        var initialAttachments = ticket.TicketAttachments.Where(a => a.MessageId == null).Select(a => new TicketAttachmentDto(
            Id: a.Id,
            TicketId: a.TicketId,
            MessageId: null,
            UploadedBy: a.UploadedBy,
            FileName: a.FileName,
            MimeType: a.MimeType,
            FileSizeBytes: a.FileSizeBytes,
            ObjectUrl: a.ObjectUrl,
            CreatedAt: a.CreatedAt
        )).ToList();

        ServiceRatingDto? ratingDto = null;
        if (ticket.ServiceRating != null)
        {
            ratingDto = new ServiceRatingDto(
                ticket.ServiceRating.TicketId,
                ticket.ServiceRating.CustomerId,
                ticket.ServiceRating.Score,
                ticket.ServiceRating.Comment,
                ticket.ServiceRating.CreatedAt
            );
        }

        var storedItemsSnapshot = await LoadTicketStoredItemsSnapshotAsync(ticket.Id, cancellationToken);

        return new SupportTicketDetailDto(
            Id: ticket.Id,
            TicketNo: ticket.TicketNo,
            FacilityId: ticket.FacilityId,
            FacilityName: ticket.Facility.Code,
            AgreementId: ticket.AgreementId,
            StorageUnitId: ticket.StorageUnitId,
            UnitName: ticket.StorageUnit?.UnitCode,
            Category: ticket.Category,
            Priority: ticket.Priority,
            Subject: ticket.Subject,
            Description: ticket.Description,
            Status: ticket.Status,
            DisplayStatus: GetDisplayStatus(ticket.Status),
            Resolution: ticket.Resolution,
            ResolvedAt: ticket.ResolvedAt,
            CreatedAt: ticket.CreatedAt,
            UpdatedAt: ticket.UpdatedAt,
            InitialAttachments: initialAttachments,
            Messages: messages,
            Rating: ratingDto,
            StoredItemsSnapshot: storedItemsSnapshot
        );
    }

    public async Task<TicketMessageDto> AddMessageAsync(long customerId, long ticketId, AddTicketMessageRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Body))
            throw AppException.FromError(TicketErrors.EmptyMessage);

        var ticket = await _dbContext.SupportTickets
            .FirstOrDefaultAsync(t => t.Id == ticketId && t.CustomerId == customerId && !t.Subject.StartsWith("[INTERNAL]"), cancellationToken);

        if (ticket == null)
            throw AppException.FromError(TicketErrors.TicketNotFound);

        if (ticket.Status == TicketStatusConstants.Closed || ticket.Status == TicketStatusConstants.Cancelled)
            throw AppException.FromError(TicketErrors.TicketClosed);

        var message = new TicketMessage
        {
            TicketId = ticket.Id,
            AuthorUserId = customerId,
            Body = request.Body,
            IsInternal = false,
            CreatedAt = DateTimeOffset.UtcNow
        };

        if (request.Attachments != null && request.Attachments.Any())
        {
            foreach (var att in request.Attachments)
            {
                message.TicketAttachmentMessages.Add(new TicketAttachment
                {
                    TicketId = ticket.Id,
                    UploadedBy = customerId,
                    FileName = att.FileName,
                    MimeType = att.MimeType,
                    FileSizeBytes = att.FileSizeBytes,
                    ObjectUrl = att.ObjectUrl,
                    Sha256 = att.Sha256,
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }
        }

        _dbContext.TicketMessages.Add(message);
        
        ticket.UpdatedAt = DateTimeOffset.UtcNow;
        if (ticket.Status == TicketStatusConstants.WaitingForCustomer)
        {
            ticket.Status = TicketStatusConstants.InProgress;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        
        var userProfile = await _dbContext.CustomerProfiles.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == customerId, cancellationToken);

        return new TicketMessageDto(
            Id: message.Id,
            TicketId: message.TicketId,
            AuthorUserId: message.AuthorUserId,
            AuthorName: userProfile?.FullName,
            AuthorRole: RoleConstants.CustomerDisplay,
            Body: message.Body,
            CreatedAt: message.CreatedAt,
            Attachments: message.TicketAttachmentMessages.Select(a => new TicketAttachmentDto(
                Id: a.Id,
                TicketId: a.TicketId,
                MessageId: a.MessageId,
                UploadedBy: a.UploadedBy,
                FileName: a.FileName,
                MimeType: a.MimeType,
                FileSizeBytes: a.FileSizeBytes,
                ObjectUrl: a.ObjectUrl,
                CreatedAt: a.CreatedAt
            )).ToList()
        );
    }

    public async Task ConfirmAndRateTicketAsync(long customerId, long ticketId, ConfirmAndRateTicketRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Score < TicketRatingConstants.MinScore || request.Score > TicketRatingConstants.MaxScore)
            throw AppException.FromError(TicketErrors.InvalidRatingScore);

        var ticket = await _dbContext.SupportTickets
            .Include(t => t.ServiceRating)
            .FirstOrDefaultAsync(t => t.Id == ticketId && t.CustomerId == customerId && !t.Subject.StartsWith("[INTERNAL]"), cancellationToken);

        if (ticket == null)
            throw AppException.FromError(TicketErrors.TicketNotFound);

        if (ticket.Status != TicketStatusConstants.Resolved &&
            ticket.Status != TicketStatusConstants.Closed &&
            string.IsNullOrWhiteSpace(ticket.Resolution) &&
            !ticket.ResolvedAt.HasValue)
            throw AppException.FromError(TicketErrors.TicketNotResolved);

        if (ticket.ServiceRating != null)
            throw AppException.FromError(TicketErrors.TicketAlreadyRated);

        ticket.Status = TicketStatusConstants.Closed;
        ticket.UpdatedAt = DateTimeOffset.UtcNow;
        if (!ticket.ResolvedAt.HasValue)
        {
             ticket.ResolvedAt = DateTimeOffset.UtcNow;
        }
        if (string.IsNullOrWhiteSpace(ticket.Resolution))
        {
             ticket.Resolution = TicketConstants.DefaultCustomerResolution;
        }

        var rating = new ServiceRating
        {
            TicketId = ticket.Id,
            CustomerId = customerId,
            Score = request.Score,
            Comment = request.Comment,
            CreatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.ServiceRatings.Add(rating);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<UrgentCheckInAssistanceResponseDto> RequestUrgentCheckInAssistanceAsync(
        long customerId,
        CreateUrgentCheckInAssistanceRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!request.AgreementId.HasValue && !request.ReservationId.HasValue)
            throw AppException.FromError(TicketErrors.CheckInTargetRequired);

        RentalAgreement? agreement = null;
        Reservation? reservation = null;

        if (request.AgreementId.HasValue)
        {
            agreement = await _dbContext.RentalAgreements
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == request.AgreementId.Value && a.CustomerId == customerId, cancellationToken)
                ?? throw AppException.FromError(TicketErrors.AgreementNotFound);

            if (agreement.CheckedInAt.HasValue)
                throw AppException.FromError(TicketErrors.AlreadyCheckedIn);

            if (agreement.Status is RentalAgreementStatusConstants.Cancelled
                or RentalAgreementStatusConstants.Terminated
                or RentalAgreementStatusConstants.Completed)
            {
                throw AppException.FromError(TicketErrors.CheckInNotEligible);
            }
        }

        if (request.ReservationId.HasValue)
        {
            reservation = await _dbContext.Reservations
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == request.ReservationId.Value && r.CustomerId == customerId, cancellationToken)
                ?? throw AppException.FromError(TicketErrors.ReservationNotFound);

            if (agreement != null && agreement.ReservationId != reservation.Id)
                throw AppException.FromError(TicketErrors.CheckInTargetMismatch);

            if (agreement == null)
            {
                agreement = await _dbContext.RentalAgreements
                    .AsNoTracking()
                    .FirstOrDefaultAsync(a => a.ReservationId == reservation.Id && a.CustomerId == customerId, cancellationToken);

                if (agreement?.CheckedInAt != null)
                    throw AppException.FromError(TicketErrors.AlreadyCheckedIn);
            }

            if (reservation.Status is not (ReservationStatusConstants.Confirmed or ReservationStatusConstants.Converted))
                throw AppException.FromError(TicketErrors.CheckInNotEligible);
        }

        // FacilityId is ALWAYS derived from the customer's verified agreement/reservation (never caller-spoofed).
        var facilityId = agreement?.FacilityId ?? reservation!.FacilityId;
        var referenceCode = agreement?.AgreementNo ?? reservation!.ReservationCode;

        long? storageUnitId = null;
        if (agreement != null)
        {
            storageUnitId = await _dbContext.UnitAllocations
                .AsNoTracking()
                .Where(ua => ua.AgreementId == agreement.Id && ua.Status == AllocationStatusConstants.Active)
                .Select(ua => (long?)ua.StorageUnitId)
                .FirstOrDefaultAsync(cancellationToken);
        }
        else if (reservation != null)
        {
            storageUnitId = await _dbContext.UnitAllocations
                .AsNoTracking()
                .Where(ua => ua.ReservationId == reservation.Id && ua.Status == AllocationStatusConstants.Active)
                .Select(ua => (long?)ua.StorageUnitId)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var now = DateTimeOffset.UtcNow;
        var coverage = await FacilityShiftCoverageQuery.EvaluateAsync(
            _dbContext,
            facilityId,
            requestedDate: null,
            now,
            _rentalSettings.DefaultTimezone,
            cancellationToken);

        // Escalation is only allowed when NO staff member is actually checked in on shift right now (AC-6.3).
        if (coverage.HasActiveStaffOnShiftNow)
            throw AppException.FromError(TicketErrors.StaffCurrentlyOnShift);

        var cooldownMinutes = Math.Max(1, _rentalSettings.CheckInEscalationCooldownMinutes);
        var maxPerDay = Math.Max(1, _rentalSettings.CheckInEscalationMaxPerDay);
        var prefix = TicketConstants.UrgentCheckInSubjectPrefix;

        // Anti-spam 1: Block duplicate open urgent check-in ticket for the same booking reference.
        var hasOpenSameTarget = await _dbContext.SupportTickets
            .AsNoTracking()
            .AnyAsync(t => t.CustomerId == customerId
                        && t.FacilityId == facilityId
                        && t.Subject.StartsWith(prefix)
                        && t.Status != TicketStatusConstants.Resolved
                        && t.Status != TicketStatusConstants.Closed
                        && t.Status != TicketStatusConstants.Cancelled
                        && ((agreement != null && t.AgreementId == agreement.Id)
                            || t.Subject.Contains(referenceCode)),
                cancellationToken);

        if (hasOpenSameTarget)
            throw AppException.FromError(TicketErrors.UrgentCheckInAlreadyOpen);

        // Anti-spam 2: Enforce configurable cooldown window per customer & facility (even if previous was resolved/closed).
        var cooldownCutoff = now.AddMinutes(-cooldownMinutes);
        var hasRecentInCooldown = await _dbContext.SupportTickets
            .AsNoTracking()
            .AnyAsync(t => t.CustomerId == customerId
                        && t.FacilityId == facilityId
                        && t.Subject.StartsWith(prefix)
                        && t.Status != TicketStatusConstants.Cancelled
                        && t.CreatedAt >= cooldownCutoff,
                cancellationToken);

        if (hasRecentInCooldown)
            throw AppException.FromError(TicketErrors.UrgentCheckInCooldownActiveFor(cooldownMinutes));

        // Anti-spam 3: Enforce rolling lookback cap per customer.
        var dailyCutoff = now.AddHours(-Math.Max(1, _rentalSettings.CheckInEscalationLookbackHours));
        var sentLast24Hours = await _dbContext.SupportTickets
            .AsNoTracking()
            .CountAsync(t => t.CustomerId == customerId
                          && t.Subject.StartsWith(prefix)
                          && t.Status != TicketStatusConstants.Cancelled
                          && t.CreatedAt >= dailyCutoff,
                cancellationToken);

        if (sentLast24Hours >= maxPerDay)
            throw AppException.FromError(TicketErrors.UrgentCheckInDailyLimitReachedFor(maxPerDay));

        var trimmedNote = string.IsNullOrWhiteSpace(request.Note)
            ? "Khách đang cần hỗ trợ check-in trực tiếp tại cơ sở nhưng chưa có nhân viên đang trực."
            : request.Note.Trim();
        var phoneClause = string.IsNullOrWhiteSpace(request.ContactPhone)
            ? string.Empty
            : $" | SĐT: {request.ContactPhone.Trim()}";

        var subject = TruncateTicketText($"{prefix} Hỗ trợ nhận kho {referenceCode}", TicketConstants.MaxSubjectLength);
        var description = TruncateTicketText(
            $"[{referenceCode}] Không có nhân viên điểm danh trực tại {coverage.FacilityName}. {trimmedNote}{phoneClause}",
            TicketConstants.MaxDescriptionLength);

        var ticket = new SupportTicket
        {
            TicketNo = TicketConstants.GenerateTicketNo(),
            CustomerId = customerId,
            FacilityId = facilityId,
            AgreementId = agreement?.Id,
            StorageUnitId = storageUnitId,
            Category = TicketCategoryConstants.Access,
            Priority = TicketPriorityConstants.Urgent,
            Subject = subject,
            Description = description,
            Status = TicketStatusConstants.PendingManagerReview,
            CreatedAt = now,
            UpdatedAt = now
        };

        _dbContext.SupportTickets.Add(ticket);
        await _dbContext.SaveChangesAsync(cancellationToken);

        if (ticket.AgreementId.HasValue)
        {
            await CaptureStoredItemsSnapshotForTicketAsync(customerId, ticket, cancellationToken);
        }

        var facilityCode = await _dbContext.Facilities
            .AsNoTracking()
            .Where(f => f.Id == facilityId)
            .Select(f => f.Code)
            .FirstOrDefaultAsync(cancellationToken);

        if (_notificationService != null && _notificationSettings.NotifyOnSupportTicketEvents)
        {
            await _notificationService.DispatchToFacilityRolesAsync(
                new NotificationDispatchRequest(
                    TemplateCode: NotificationTemplateCodes.UrgentCheckInAssistanceFacility,
                    Tokens: new Dictionary<string, string?>
                    {
                        ["TicketNo"] = ticket.TicketNo,
                        ["ReferenceCode"] = referenceCode,
                        ["FacilityName"] = coverage.FacilityName,
                        ["Note"] = trimmedNote
                    },
                    Data: new
                    {
                        ticketId = ticket.Id,
                        ticketNo = ticket.TicketNo,
                        facilityId,
                        agreementId = agreement?.Id,
                        reservationId = reservation?.Id,
                        referenceCode,
                        priority = ticket.Priority,
                        category = ticket.Category,
                        hasAssignedShiftToday = coverage.HasAssignedShiftOnDate,
                        hasActiveStaffOnShiftNow = coverage.HasActiveStaffOnShiftNow
                    },
                    DeduplicationKeyPrefix: $"urgent-checkin-{ticket.Id}"),
                facilityId,
                _notificationSettings.FacilityOperationsRoles,
                cancellationToken);
        }

        var summary = new SupportTicketSummaryDto(
            Id: ticket.Id,
            TicketNo: ticket.TicketNo,
            FacilityId: ticket.FacilityId,
            FacilityName: facilityCode ?? coverage.FacilityName,
            Category: ticket.Category,
            Priority: ticket.Priority,
            Subject: ticket.Subject,
            Status: ticket.Status,
            DisplayStatus: GetDisplayStatus(ticket.Status),
            CreatedAt: ticket.CreatedAt,
            ResolvedAt: ticket.ResolvedAt,
            RatingScore: null);

        return new UrgentCheckInAssistanceResponseDto(
            Ticket: summary,
            FacilityId: facilityId,
            FacilityName: coverage.FacilityName,
            AgreementId: agreement?.Id,
            ReservationId: reservation?.Id,
            HasActiveStaffOnShiftNow: coverage.HasActiveStaffOnShiftNow,
            HasAssignedShiftToday: coverage.HasAssignedShiftOnDate,
            CooldownMinutes: cooldownMinutes,
            NextAllowedAt: now.AddMinutes(cooldownMinutes));
    }

    private static string TruncateTicketText(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private static readonly JsonSerializerOptions SnapshotJsonOptions = new(JsonSerializerDefaults.Web);

    private async Task CaptureStoredItemsSnapshotForTicketAsync(
        long customerId,
        SupportTicket ticket,
        CancellationToken cancellationToken)
    {
        if (!ticket.AgreementId.HasValue)
            return;

        var agreementId = ticket.AgreementId.Value;
        var items = await _dbContext.StoredItems
            .AsNoTracking()
            .Include(i => i.VerifiedByNavigation!)
                .ThenInclude(u => u.EmployeeProfile)
            .Where(i => i.AgreementId == agreementId)
            .OrderBy(i => i.Id)
            .ToListAsync(cancellationToken);

        var itemDtos = items.Select(CustomerStoredItemService.MapToDto).ToList();
        var payload = new TicketStoredItemsSnapshotPayload(
            TicketId: ticket.Id,
            AgreementId: agreementId,
            CapturedAt: ticket.CreatedAt,
            TotalItemsCount: itemDtos.Sum(i => i.Quantity),
            TotalEstimatedValue: itemDtos.Sum(i => (i.EstimatedValue ?? 0m) * i.Quantity),
            Items: itemDtos);

        _dbContext.AuditLogs.Add(new AuditLog
        {
            ActorUserId = customerId,
            ActorRole = RoleConstants.Customer,
            EntitySchema = AdminConstants.DefaultAuditSchema,
            EntityType = AuditEntityTypeConstants.StoredItemSnapshot,
            EntityId = ticket.Id.ToString(),
            Action = AuditActionConstants.Snapshot,
            OldValues = null,
            NewValues = JsonSerializer.Serialize(payload, SnapshotJsonOptions),
            RequestId = StoredItemAuditConstants.BuildAgreementScopeKey(agreementId),
            OccurredAt = ticket.CreatedAt
        });

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<TicketStoredItemsSnapshotDto?> LoadTicketStoredItemsSnapshotAsync(
        long ticketId,
        CancellationToken cancellationToken)
    {
        var snapshotLog = await _dbContext.AuditLogs
            .AsNoTracking()
            .Where(l => l.EntityType == AuditEntityTypeConstants.StoredItemSnapshot
                     && l.EntityId == ticketId.ToString()
                     && l.Action == AuditActionConstants.Snapshot)
            .OrderByDescending(l => l.OccurredAt)
            .ThenByDescending(l => l.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (snapshotLog == null || string.IsNullOrWhiteSpace(snapshotLog.NewValues))
            return null;

        try
        {
            var payload = JsonSerializer.Deserialize<TicketStoredItemsSnapshotPayload>(snapshotLog.NewValues, SnapshotJsonOptions);
            if (payload == null)
                return null;

            return new TicketStoredItemsSnapshotDto(
                AuditLogId: snapshotLog.Id,
                TicketId: payload.TicketId,
                AgreementId: payload.AgreementId,
                CapturedAt: payload.CapturedAt,
                TotalItemsCount: payload.TotalItemsCount,
                TotalEstimatedValue: payload.TotalEstimatedValue,
                Items: payload.Items ?? []);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record TicketStoredItemsSnapshotPayload(
        long TicketId,
        long AgreementId,
        DateTimeOffset CapturedAt,
        int TotalItemsCount,
        decimal TotalEstimatedValue,
        List<StoredItemDto> Items);

    private static string GetDisplayStatus(string status) => status switch
    {
        TicketStatusConstants.Open => TicketDisplayStatusConstants.Reported,
        TicketStatusConstants.InProgress => TicketDisplayStatusConstants.Investigating,
        TicketStatusConstants.WaitingForCustomer => TicketDisplayStatusConstants.WaitingForCustomer,
        TicketStatusConstants.WaitingForMaintenance => TicketDisplayStatusConstants.WaitingForMaintenance,
        TicketStatusConstants.Assessed => TicketDisplayStatusConstants.Assessed,
        TicketStatusConstants.Resolved => TicketDisplayStatusConstants.Resolved,
        TicketStatusConstants.Closed => TicketDisplayStatusConstants.Closed,
        TicketStatusConstants.Cancelled => TicketDisplayStatusConstants.Cancelled,
        _ => status
    };
}
