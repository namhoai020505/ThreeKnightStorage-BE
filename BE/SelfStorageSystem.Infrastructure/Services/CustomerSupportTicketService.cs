using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SelfStorageSystem.Application.Interfaces;
using SelfStorageSystem.Application.Settings;
using SelfStorageSystem.Contracts.Customer.Rentals;
using SelfStorageSystem.Contracts.Customer.SupportTickets;
using SelfStorageSystem.Domain.Constants;
using SelfStorageSystem.Domain.Entities;
using SelfStorageSystem.Domain.Errors;
using SelfStorageSystem.Domain.Exceptions;
using SelfStorageSystem.Infrastructure.Persistence;

namespace SelfStorageSystem.Infrastructure.Services;

public class CustomerSupportTicketService : ICustomerSupportTicketService
{
    private readonly SelfStorageDbContext _dbContext;
    private readonly INotificationService? _notificationService;
    private readonly NotificationSettings _notificationSettings;

    public CustomerSupportTicketService(
        SelfStorageDbContext dbContext,
        INotificationService? notificationService = null,
        IOptions<NotificationSettings>? notificationOptions = null)
    {
        _dbContext = dbContext;
        _notificationService = notificationService;
        _notificationSettings = notificationOptions?.Value ?? new NotificationSettings();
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
