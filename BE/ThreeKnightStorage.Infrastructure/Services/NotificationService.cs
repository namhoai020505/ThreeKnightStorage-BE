using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Notifications;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Enums;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;

namespace ThreeKnightStorage.Infrastructure.Services;

/// <summary>
/// Persisted in-app notification inbox + configurable template-based SignalR dispatch service.
/// </summary>
public sealed class NotificationService(
    ThreeKnightStorageDbContext db,
    IOptions<NotificationSettings>? notificationOptions = null,
    IRealtimeNotifier? realtimeNotifier = null,
    ILogger<NotificationService>? logger = null) : INotificationService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly string[] ActiveAgreementStatuses =
    [
        ContractStatus.Scheduled.ToDbValue(),
        ContractStatus.Active.ToDbValue(),
        ContractStatus.ExpiringSoon.ToDbValue(),
        ContractStatus.Extended.ToDbValue()
    ];

    private static readonly string[] ActiveReservationStatuses =
    [
        ReservationStatus.AwaitingDeposit.ToDbValue(),
        ReservationStatus.Confirmed.ToDbValue()
    ];

    private readonly NotificationSettings _settings = notificationOptions?.Value ?? new NotificationSettings();

    public async Task<NotificationInboxPageDto> GetMyNotificationsAsync(
        long userId,
        NotificationQueryParameters query,
        CancellationToken cancellationToken = default)
    {
        var pageNumber = Math.Max(NotificationDefaults.DefaultPageNumber, query.PageNumber > 0 ? query.PageNumber : _settings.DefaultPageNumber);
        var configuredMax = Math.Max(NotificationDefaults.DefaultPageNumber, _settings.MaxPageSize);
        var defaultSize = Math.Clamp(_settings.DefaultPageSize, NotificationDefaults.DefaultPageNumber, configuredMax);
        var pageSize = Math.Clamp(query.PageSize > 0 ? query.PageSize : defaultSize, NotificationDefaults.DefaultPageNumber, configuredMax);

        var baseQuery = db.Notifications
            .AsNoTracking()
            .Where(n => n.UserId == userId);

        if (query.UnreadOnly == true)
            baseQuery = baseQuery.Where(n => n.ReadAt == null);

        if (!string.IsNullOrWhiteSpace(query.TemplateCode))
        {
            var code = query.TemplateCode.Trim();
            baseQuery = baseQuery.Where(n => n.TemplateCode == code);
        }

        var totalCount = await baseQuery.CountAsync(cancellationToken);
        var unreadCount = await db.Notifications
            .AsNoTracking()
            .CountAsync(n => n.UserId == userId && n.ReadAt == null, cancellationToken);

        var rows = await baseQuery
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var items = rows.Select(MapNotificationItem).ToList();
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)pageSize);

        return new NotificationInboxPageDto
        {
            Items = items,
            TotalCount = totalCount,
            UnreadCount = unreadCount,
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalPages = totalPages
        };
    }

    public async Task<UnreadCountDto> GetUnreadCountAsync(long userId, CancellationToken cancellationToken = default)
    {
        var count = await db.Notifications
            .AsNoTracking()
            .CountAsync(n => n.UserId == userId && n.ReadAt == null, cancellationToken);
        return new UnreadCountDto { UnreadCount = count };
    }

    public async Task<NotificationItemDto> MarkAsReadAsync(long userId, long notificationId, CancellationToken cancellationToken = default)
    {
        var entity = await db.Notifications
            .FirstOrDefaultAsync(n => n.Id == notificationId && n.UserId == userId, cancellationToken)
            ?? throw AppException.FromError(NotificationErrors.NotificationNotFound);

        if (!entity.ReadAt.HasValue)
        {
            entity.ReadAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
        }

        return MapNotificationItem(entity);
    }

    public async Task<MarkAllNotificationsReadResultDto> MarkAllAsReadAsync(long userId, CancellationToken cancellationToken = default)
    {
        var unreadRows = await db.Notifications
            .Where(n => n.UserId == userId && n.ReadAt == null)
            .ToListAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        if (unreadRows.Count > 0)
        {
            foreach (var row in unreadRows)
            {
                row.ReadAt = now;
            }
            await db.SaveChangesAsync(cancellationToken);
        }

        return new MarkAllNotificationsReadResultDto
        {
            MarkedCount = unreadRows.Count,
            ReadAt = now
        };
    }

    public async Task DispatchToUsersAsync(
        NotificationDispatchRequest request,
        IEnumerable<long> recipientUserIds,
        CancellationToken cancellationToken = default)
    {
        var candidateIds = recipientUserIds
            .Where(id => id > 0)
            .Distinct()
            .ToList();
        if (candidateIds.Count == 0) return;

        try
        {
            var activeStatus = UserStatus.Active.ToDbValue();
            var validUserIds = await db.Users
                .AsNoTracking()
                .Where(u => candidateIds.Contains(u.Id) && u.Status == activeStatus)
                .Select(u => u.Id)
                .ToListAsync(cancellationToken);

            await PersistAndPushBatchAsync(request, validUserIds, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex,
                "Notification direct user dispatch failed (non-fatal) for template {TemplateCode}.",
                request.TemplateCode);
        }
    }

    public async Task DispatchToFacilityRolesAsync(
        NotificationDispatchRequest request,
        long facilityId,
        IEnumerable<string> roleCodes,
        CancellationToken cancellationToken = default)
    {
        if (facilityId <= 0) return;

        var normalizedRoles = roleCodes
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r.Trim().ToLowerInvariant())
            .Distinct()
            .ToList();
        if (normalizedRoles.Count == 0) return;

        try
        {
            var now = DateTimeOffset.UtcNow;
            var activeStatus = UserStatus.Active.ToDbValue();

            var activeAssignments = await (
                from a in db.StaffFacilityAssignments.AsNoTracking()
                join u in db.Users.AsNoTracking() on a.EmployeeId equals u.Id
                where a.FacilityId == facilityId
                   && a.StartsAt <= now
                   && (a.EndsAt == null || a.EndsAt > now)
                   && u.Status == activeStatus
                select new { a.EmployeeId, a.AssignmentRole }
            ).ToListAsync(cancellationToken);

            if (activeAssignments.Count == 0) return;

            var directMatches = activeAssignments
                .Where(a => !string.IsNullOrWhiteSpace(a.AssignmentRole)
                         && normalizedRoles.Contains(a.AssignmentRole.Trim().ToLowerInvariant()))
                .Select(a => a.EmployeeId);

            var assignedEmployeeIds = activeAssignments.Select(a => a.EmployeeId).Distinct().ToList();

            var userRoleMatches = await (
                from ur in db.UserRoles.AsNoTracking()
                join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
                where assignedEmployeeIds.Contains(ur.UserId)
                select new { ur.UserId, r.Code }
            ).ToListAsync(cancellationToken);

            var targetUserIds = directMatches
                .Concat(userRoleMatches
                    .Where(x => !string.IsNullOrWhiteSpace(x.Code) && normalizedRoles.Contains(x.Code.Trim().ToLowerInvariant()))
                    .Select(x => x.UserId))
                .Distinct()
                .ToList();

            await PersistAndPushBatchAsync(request, targetUserIds, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex,
                "Notification facility role dispatch failed (non-fatal) for template {TemplateCode}, facility {FacilityId}.",
                request.TemplateCode, facilityId);
        }
    }

    public async Task DispatchToActiveCustomersAsync(
        NotificationDispatchRequest request,
        long? scopeFacilityId = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var activeStatus = UserStatus.Active.ToDbValue();
            List<long> recipientIds;

            if (scopeFacilityId.HasValue && scopeFacilityId.Value > 0)
            {
                var facId = scopeFacilityId.Value;
                var agreementCustomerIds = await (
                    from a in db.RentalAgreements.AsNoTracking()
                    join u in db.Users.AsNoTracking() on a.CustomerId equals u.Id
                    where a.FacilityId == facId
                       && ActiveAgreementStatuses.Contains(a.Status)
                       && u.Status == activeStatus
                    select a.CustomerId
                ).ToListAsync(cancellationToken);

                var reservationCustomerIds = await (
                    from r in db.Reservations.AsNoTracking()
                    join u in db.Users.AsNoTracking() on r.CustomerId equals u.Id
                    where r.FacilityId == facId
                       && ActiveReservationStatuses.Contains(r.Status)
                       && u.Status == activeStatus
                    select r.CustomerId
                ).ToListAsync(cancellationToken);

                recipientIds = agreementCustomerIds
                    .Concat(reservationCustomerIds)
                    .Distinct()
                    .ToList();
            }
            else
            {
                var customerRoleCode = RoleConstants.Customer;
                recipientIds = await (
                    from ur in db.UserRoles.AsNoTracking()
                    join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
                    join u in db.Users.AsNoTracking() on ur.UserId equals u.Id
                    where u.Status == activeStatus && r.Code == customerRoleCode
                    select u.Id
                ).Distinct().ToListAsync(cancellationToken);
            }

            await PersistAndPushBatchAsync(request, recipientIds, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex,
                "Notification customer broadcast failed (non-fatal) for template {TemplateCode}, scopeFacilityId {ScopeFacilityId}.",
                request.TemplateCode, scopeFacilityId);
        }
    }

    public async Task DispatchToRolesAsync(
        NotificationDispatchRequest request,
        IEnumerable<string> roleCodes,
        long? scopeFacilityId = null,
        CancellationToken cancellationToken = default)
    {
        if (scopeFacilityId.HasValue && scopeFacilityId.Value > 0)
        {
            await DispatchToFacilityRolesAsync(request, scopeFacilityId.Value, roleCodes, cancellationToken);
            return;
        }

        var normalizedRoles = roleCodes
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r.Trim().ToLowerInvariant())
            .Distinct()
            .ToList();
        if (normalizedRoles.Count == 0) return;

        try
        {
            var now = DateTimeOffset.UtcNow;
            var activeStatus = UserStatus.Active.ToDbValue();
            var roleUsers = await (
                from ur in db.UserRoles.AsNoTracking()
                join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
                join u in db.Users.AsNoTracking() on ur.UserId equals u.Id
                where u.Status == activeStatus
                select new { u.Id, r.Code }
            ).ToListAsync(cancellationToken);

            var activeAssignmentUsers = await (
                from a in db.StaffFacilityAssignments.AsNoTracking()
                join u in db.Users.AsNoTracking() on a.EmployeeId equals u.Id
                where a.StartsAt <= now
                   && (a.EndsAt == null || a.EndsAt > now)
                   && u.Status == activeStatus
                select new { Id = a.EmployeeId, Code = a.AssignmentRole }
            ).ToListAsync(cancellationToken);

            var recipientIds = roleUsers
                .Where(x => !string.IsNullOrWhiteSpace(x.Code) && normalizedRoles.Contains(x.Code.Trim().ToLowerInvariant()))
                .Select(x => x.Id)
                .Concat(activeAssignmentUsers
                    .Where(x => !string.IsNullOrWhiteSpace(x.Code) && normalizedRoles.Contains(x.Code.Trim().ToLowerInvariant()))
                    .Select(x => x.Id))
                .Distinct()
                .ToList();

            await PersistAndPushBatchAsync(request, recipientIds, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex,
                "Notification global role broadcast failed (non-fatal) for template {TemplateCode}.",
                request.TemplateCode);
        }
    }

    private async Task PersistAndPushBatchAsync(
        NotificationDispatchRequest request,
        IReadOnlyList<long> userIds,
        CancellationToken cancellationToken)
    {
        if (userIds.Count == 0) return;

        try
        {
            var now = DateTimeOffset.UtcNow;
            var (subject, body) = RenderTemplate(request.TemplateCode, request.Tokens);
            var channel = string.IsNullOrWhiteSpace(request.Channel) ? _settings.DefaultChannel : request.Channel.Trim().ToLowerInvariant();
            var payloadJson = JsonSerializer.Serialize(new
            {
                type = request.TemplateCode,
                message = body,
                data = request.Data
            }, JsonOptions);

            var keyByUser = userIds.ToDictionary(
                id => id,
                id => BuildDeduplicationKey(request.DeduplicationKeyPrefix, id));

            var candidateKeys = keyByUser.Values
                .Where(k => !string.IsNullOrEmpty(k))
                .Cast<string>()
                .ToList();

            var existingKeys = candidateKeys.Count == 0
                ? new HashSet<string>(StringComparer.Ordinal)
                : (await db.Notifications.AsNoTracking()
                    .Where(n => n.DeduplicationKey != null && candidateKeys.Contains(n.DeduplicationKey))
                    .Select(n => n.DeduplicationKey!)
                    .ToListAsync(cancellationToken))
                    .ToHashSet(StringComparer.Ordinal);

            var newNotifications = new List<Notification>();
            var sentStatus = NotificationStatus.Sent.ToDbValue();

            foreach (var userId in userIds)
            {
                var dedupKey = keyByUser[userId];
                if (dedupKey != null && existingKeys.Contains(dedupKey))
                    continue;

                newNotifications.Add(new Notification
                {
                    UserId = userId,
                    Channel = channel,
                    TemplateCode = request.TemplateCode,
                    Subject = subject,
                    Payload = payloadJson,
                    Status = sentStatus,
                    ScheduledAt = now,
                    SentAt = now,
                    Attempts = 1,
                    DeduplicationKey = dedupKey,
                    CreatedAt = now
                });
            }

            if (newNotifications.Count == 0) return;

            db.Notifications.AddRange(newNotifications);
            await db.SaveChangesAsync(cancellationToken);

            if (realtimeNotifier != null)
            {
                foreach (var entity in newNotifications)
                {
                    await realtimeNotifier.SendNotificationToUserAsync(
                        entity.UserId,
                        entity.Subject ?? entity.TemplateCode,
                        body,
                        new
                        {
                            notificationId = entity.Id,
                            templateCode = entity.TemplateCode,
                            data = request.Data
                        });
                }
            }
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Non-fatal failure dispatching notification template {TemplateCode}: {Message}",
                request.TemplateCode, ex.Message);
        }
    }

    private (string Subject, string Body) RenderTemplate(
        string templateCode,
        IReadOnlyDictionary<string, string?> tokens)
    {
        NotificationTemplateConfig? template = null;
        if (_settings.Templates.TryGetValue(templateCode, out var configured)
            && !string.IsNullOrWhiteSpace(configured.SubjectTemplate)
            && !string.IsNullOrWhiteSpace(configured.BodyTemplate))
        {
            template = configured;
        }
        else if (NotificationSettings.CreateDefaultTemplates().TryGetValue(templateCode, out var fallback))
        {
            template = fallback;
        }

        var subjectRaw = template?.SubjectTemplate ?? templateCode;
        var bodyRaw = template?.BodyTemplate ?? templateCode;

        foreach (var kvp in tokens)
        {
            var placeholder = $"{{{kvp.Key}}}";
            var value = kvp.Value ?? string.Empty;
            subjectRaw = subjectRaw.Replace(placeholder, value, StringComparison.OrdinalIgnoreCase);
            bodyRaw = bodyRaw.Replace(placeholder, value, StringComparison.OrdinalIgnoreCase);
        }

        var subjectTrimmed = subjectRaw.Trim();
        var maxSubject = Math.Max(32, NotificationDefaults.MaxSubjectLength);
        if (subjectTrimmed.Length > maxSubject)
            subjectTrimmed = subjectTrimmed[..maxSubject];

        return (subjectTrimmed, bodyRaw.Trim());
    }

    private static string? BuildDeduplicationKey(string? prefix, long userId)
    {
        if (string.IsNullOrWhiteSpace(prefix)) return null;
        var suffix = $":{userId}";
        var maxPrefixLength = NotificationDefaults.MaxDeduplicationKeyLength - suffix.Length;
        var cleanPrefix = prefix.Trim();
        if (cleanPrefix.Length > maxPrefixLength)
            cleanPrefix = cleanPrefix[..maxPrefixLength];
        return $"{cleanPrefix}{suffix}";
    }

    private static NotificationItemDto MapNotificationItem(Notification entity)
    {
        string message = entity.Subject ?? entity.TemplateCode;
        object? data = null;

        if (!string.IsNullOrWhiteSpace(entity.Payload))
        {
            try
            {
                using var doc = JsonDocument.Parse(entity.Payload);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty(NotificationPayloadFields.Message, out var msgProp)
                        && msgProp.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(msgProp.GetString()))
                    {
                        message = msgProp.GetString()!;
                    }
                    else if (root.TryGetProperty(NotificationPayloadFields.Body, out var bodyProp)
                        && bodyProp.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(bodyProp.GetString()))
                    {
                        message = bodyProp.GetString()!;
                    }

                    if (root.TryGetProperty(NotificationPayloadFields.Data, out var dataProp)
                        && dataProp.ValueKind != JsonValueKind.Null
                        && dataProp.ValueKind != JsonValueKind.Undefined)
                    {
                        data = dataProp.Clone();
                    }
                    else
                    {
                        data = root.Clone();
                    }
                }
            }
            catch (JsonException)
            {
                // Preserve fallback message if payload JSON is malformed
            }
        }

        return new NotificationItemDto
        {
            Id = entity.Id,
            Channel = entity.Channel,
            TemplateCode = entity.TemplateCode,
            Title = !string.IsNullOrWhiteSpace(entity.Subject) ? entity.Subject : entity.TemplateCode,
            Message = message,
            PayloadJson = entity.Payload,
            Data = data,
            Status = entity.Status,
            IsRead = entity.ReadAt.HasValue,
            ReadAt = entity.ReadAt,
            ScheduledAt = entity.ScheduledAt,
            SentAt = entity.SentAt,
            CreatedAt = entity.CreatedAt
        };
    }
}
