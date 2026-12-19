using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Customer.Payments;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Enums;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Common;
using ThreeKnightStorage.Infrastructure.Persistence;

namespace ThreeKnightStorage.Infrastructure.Services;

public partial class CustomerPaymentService : ICustomerPaymentService
{
    private readonly ThreeKnightStorageDbContext _dbContext;
    private readonly IEmailService _emailService;
    private readonly PaymentSettings _paymentSettings;
    private readonly VietQrConfig _vietQrConfig;
    private readonly SePayConfig _sePayConfig;
    private readonly PayOsConfig _payOsConfig;
    private readonly RentalSettings _rentalSettings;
    private readonly ILogger<CustomerPaymentService> _logger;
    private readonly IQrTokenService? _qrTokenService;
    private readonly IRealtimeNotifier? _realtimeNotifier;
    private readonly IPayOsGateway? _payOsGateway;
    private readonly INotificationService? _notificationService;
    private readonly NotificationSettings _notificationSettings;
    private readonly BrandingSettings _brandingSettings;

    public CustomerPaymentService(
        ThreeKnightStorageDbContext dbContext,
        IEmailService emailService,
        IOptions<PaymentSettings> paymentOptions,
        ILogger<CustomerPaymentService> logger,
        IOptions<RentalSettings>? rentalOptions = null,
        IQrTokenService? qrTokenService = null,
        IRealtimeNotifier? realtimeNotifier = null,
        IPayOsGateway? payOsGateway = null,
        INotificationService? notificationService = null,
        IOptions<NotificationSettings>? notificationOptions = null,
        IOptions<BrandingSettings>? brandingOptions = null)
    {
        _dbContext = dbContext;
        _emailService = emailService;
        _paymentSettings = paymentOptions.Value;
        _vietQrConfig = paymentOptions.Value.VietQr;
        _sePayConfig = paymentOptions.Value.SePay;
        _payOsConfig = paymentOptions.Value.PayOs;
        _rentalSettings = rentalOptions?.Value ?? new RentalSettings();
        _logger = logger;
        _qrTokenService = qrTokenService;
        _realtimeNotifier = realtimeNotifier;
        _payOsGateway = payOsGateway;
        _notificationService = notificationService;
        _notificationSettings = notificationOptions?.Value ?? new NotificationSettings();
        _brandingSettings = brandingOptions?.Value ?? new BrandingSettings();
    }

    public async Task<CheckoutResponse> CreateCheckoutAsync(
        long customerId,
        CreateCheckoutRequest request,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;

        var targetCount = (request.ReservationId.HasValue ? 1 : 0) +
                          (request.InvoiceId.HasValue ? 1 : 0) +
                          (request.RenewalId.HasValue ? 1 : 0);
        if ((request.ReservationId.HasValue && request.ReservationId <= 0) ||
            (request.InvoiceId.HasValue && request.InvoiceId <= 0) ||
            (request.RenewalId.HasValue && request.RenewalId <= 0) || targetCount != 1)
        {
            throw AppException.FromError(PaymentErrors.InvoiceNotFound);
        }

        if (request.RenewalId.HasValue)
        {
            var renewal = await _dbContext.RentalRenewals
                .Include(r => r.Agreement)
                    .ThenInclude(a => a.Facility)
                .FirstOrDefaultAsync(r => r.Id == request.RenewalId.Value && r.RequestedBy == customerId, cancellationToken);
            if (renewal == null || renewal.Status != RenewalStatusConstants.PendingPayment ||
                now - renewal.CreatedAt > TimeSpan.FromMinutes(_rentalSettings.RenewalHoldMinutes))
            {
                throw AppException.FromError(PaymentErrors.InvoiceNotFound);
            }

            var renewalPeriod = $"{PaymentConstants.RenewalInvoicePrefix}{renewal.Id}";
            var renewalInvoice = await _dbContext.Invoices
                .FirstOrDefaultAsync(i => i.AgreementId == renewal.AgreementId
                                       && i.BillingPeriod == renewalPeriod
                                       && i.Status != InvoiceStatusConstants.Voided, cancellationToken);

            if (renewalInvoice == null)
            {
                var months = Math.Max(1, (renewal.RequestedEndDate.Year - renewal.OldEndDate.Year) * 12
                    + renewal.RequestedEndDate.Month - renewal.OldEndDate.Month);
                var amount = (renewal.NewMonthlyRate ?? renewal.OldMonthlyRate) * months;
                var tzRnw = TimeZoneHelper.ResolveTimeZone(renewal.Agreement?.Facility?.Timezone, _rentalSettings.DefaultTimezone);
                var todayRnw = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, tzRnw).DateTime);

                renewalInvoice = new Invoice
                {
                    InvoiceNo = $"INV-RNW-{renewal.Id}-{now:yyMMdd}",
                    AgreementId = renewal.AgreementId,
                    CustomerId = customerId,
                    BillingPeriod = renewalPeriod,
                    IssueDate = todayRnw,
                    DueDate = todayRnw.AddDays(Math.Max(1, _rentalSettings.RenewalInvoiceDueDays)),
                    Currency = PaymentConstants.CurrencyVnd,
                    SubtotalAmount = amount,
                    DiscountAmount = 0m,
                    TaxAmount = 0m,
                    TotalAmount = amount,
                    PaidAmount = 0m,
                    Status = InvoiceStatusConstants.Draft,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                _dbContext.Invoices.Add(renewalInvoice);
                await _dbContext.SaveChangesAsync(cancellationToken);

                _dbContext.InvoiceLines.Add(new InvoiceLine
                {
                    InvoiceId = renewalInvoice.Id,
                    LineType = InvoiceLineTypeConstants.Rent,
                    Description = $"Gia hạn hợp đồng ({months} tháng)",
                    Quantity = months,
                    UnitPrice = renewal.NewMonthlyRate ?? renewal.OldMonthlyRate,
                    LineAmount = amount,
                    Metadata = "{}"
                });
                await _dbContext.SaveChangesAsync(cancellationToken);

                renewalInvoice.Status = InvoiceStatusConstants.Open;
                renewalInvoice.UpdatedAt = DateTimeOffset.UtcNow;
                await _dbContext.SaveChangesAsync(cancellationToken);
            }

            request.InvoiceId = renewalInvoice.Id;
            request.RenewalId = null;
        }

        Reservation? reservation;
        Invoice? invoice;

        if (request.ReservationId.HasValue)
        {
            reservation = await _dbContext.Reservations
                .Include(r => r.Facility)
                .Include(r => r.UnitType)
                .Include(r => r.Invoices)
                .FirstOrDefaultAsync(r => r.Id == request.ReservationId.Value && r.CustomerId == customerId, cancellationToken)
                ?? throw AppException.FromError(PaymentErrors.ReservationNotFound);

            if (reservation.HoldUntil < now ||
                reservation.Status == ReservationStatusConstants.Expired ||
                reservation.Status == ReservationStatusConstants.Cancelled)
            {
                throw AppException.FromError(PaymentErrors.HoldExpired);
            }

            if (reservation.Status is ReservationStatusConstants.Confirmed or ReservationStatusConstants.Converted)
                throw AppException.FromError(PaymentErrors.AlreadyConfirmed);

            invoice = reservation.Invoices.FirstOrDefault(i =>
                i.Status?.Trim().ToLowerInvariant() is
                    InvoiceStatusConstants.Open or InvoiceStatusConstants.Draft or
                    InvoiceStatusConstants.PartiallyPaid or InvoiceStatusConstants.Overdue);
        }
        else
        {
            invoice = await _dbContext.Invoices
                .Include(i => i.Reservation).ThenInclude(r => r!.Facility)
                .Include(i => i.Reservation).ThenInclude(r => r!.UnitType)
                .FirstOrDefaultAsync(i => i.Id == request.InvoiceId!.Value && i.CustomerId == customerId, cancellationToken);
            reservation = invoice?.Reservation;

            if (reservation != null)
            {
                if (reservation.Status is ReservationStatusConstants.Cancelled or ReservationStatusConstants.Expired || reservation.HoldUntil < now)
                    throw AppException.FromError(PaymentErrors.HoldExpired);

                if (reservation.Status is ReservationStatusConstants.Confirmed or ReservationStatusConstants.Converted)
                    throw AppException.FromError(PaymentErrors.AlreadyConfirmed);
            }
        }

        var normalizedInvoiceStatus = invoice?.Status?.Trim().ToLowerInvariant();
        if (invoice == null || normalizedInvoiceStatus is not (
            InvoiceStatusConstants.Open or InvoiceStatusConstants.Draft or InvoiceStatusConstants.PartiallyPaid or InvoiceStatusConstants.Overdue))
        {
            _logger.LogWarning(
                "CreateCheckout InvoiceNotFound: RequestInvoiceId={InvoiceId}, RequestReservationId={ReservationId}, RequestCustomerId={CustomerId}, Found={Found}, ActualCustomerId={ActualCustomerId}, ActualStatus={ActualStatus}, Total={Total}, Paid={Paid}",
                request.InvoiceId, request.ReservationId, customerId, invoice != null, invoice?.CustomerId, invoice?.Status, invoice?.TotalAmount, invoice?.PaidAmount);
            throw AppException.FromError(PaymentErrors.InvoiceNotFound);
        }

        if (!string.IsNullOrWhiteSpace(invoice.BillingPeriod)
            && invoice.BillingPeriod.StartsWith(TransferConstants.BillingPeriodPrefix, StringComparison.OrdinalIgnoreCase)
            && long.TryParse(invoice.BillingPeriod[TransferConstants.BillingPeriodPrefix.Length..], out var transferRequestId))
        {
            var transferReq = await _dbContext.UnitTransferRequests
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == transferRequestId, cancellationToken);

            if (transferReq == null
                || !transferReq.CustomerAcceptedAt.HasValue
                || !transferReq.ReviewedAt.HasValue
                || transferReq.Status != TransferRequestStatusConstants.PendingPayment)
            {
                throw AppException.FromError(RentalErrors.TransferNotApprovedForPayment);
            }
        }

        var amountToPay = invoice.TotalAmount - invoice.PaidAmount;
        if (amountToPay <= 0)
            throw AppException.FromError(PaymentErrors.InvoiceAlreadyPaid);

        var expiresInSeconds = reservation == null
            ? _rentalSettings.CheckoutExpirySeconds
            : (int)Math.Max(0, (reservation.HoldUntil - now).TotalSeconds);

        if (ShouldUsePayOs(request.PaymentMethod))
        {
            return await CreatePayOsCheckoutAsync(
                customerId,
                invoice,
                reservation,
                amountToPay,
                expiresInSeconds,
                now,
                cancellationToken);
        }

        const string paymentMethod = PaymentConstants.MethodBankTransfer;
        const string provider = PaymentConstants.ProviderSePay;

        var payment = await _dbContext.Payments
            .FirstOrDefaultAsync(p => p.CustomerId == customerId
                                   && p.TargetInvoiceId == invoice.Id
                                   && p.Status == PaymentConstants.StatusPending
                                   && p.Provider == provider, cancellationToken);

        if (payment == null)
        {
            payment = new Payment
            {
                CustomerId = customerId,
                TargetInvoiceId = invoice.Id,
                TargetInvoice = invoice,
                Amount = amountToPay,
                Currency = PaymentConstants.CurrencyVnd,
                Method = paymentMethod,
                Provider = provider,
                IdempotencyKey = Guid.NewGuid().ToString("N"),
                Status = PaymentConstants.StatusPending,
                Metadata = "{}",
                CreatedAt = now,
                UpdatedAt = now
            };
            _dbContext.Payments.Add(payment);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        else if (payment.Amount != amountToPay)
        {
            payment.Amount = amountToPay;
            payment.UpdatedAt = now;
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        var prefix = !string.IsNullOrWhiteSpace(_sePayConfig.InvoicePrefix)
            ? _sePayConfig.InvoicePrefix.Trim()
            : SePayConstants.DefaultInvoicePrefix;
        var transferContent = $"{prefix}{invoice.Id}";

        return BuildCheckoutResponse(
            payment.Id,
            reservation?.Id ?? 0,
            invoice.Id,
            invoice.InvoiceNo,
            amountToPay,
            expiresInSeconds,
            transferContent);
    }

    public async Task<PaymentStatusDto> GetPaymentStatusAsync(
        long customerId,
        long paymentId,
        CancellationToken cancellationToken = default)
    {
        var payment = await _dbContext.Payments
            .AsNoTracking()
            .Include(p => p.TargetInvoice)
                .ThenInclude(i => i.Reservation)
                    .ThenInclude(r => r!.RentalAgreement)
            .FirstOrDefaultAsync(p => p.Id == paymentId, cancellationToken)
            ?? throw AppException.FromError(PaymentErrors.InvoiceNotFound);

        if (payment.CustomerId != customerId)
            throw AppException.FromError(ReservationErrors.Unauthorized);

        if (string.Equals(payment.Provider, PaymentConstants.ProviderPayOs, StringComparison.OrdinalIgnoreCase) &&
            payment.Status == PaymentConstants.StatusPending &&
            _payOsConfig.IsConfigured &&
            _payOsGateway != null)
        {
            var synced = await TrySyncPayOsPendingPaymentAsync(payment.Id, cancellationToken);
            if (synced)
            {
                payment = await _dbContext.Payments
                    .AsNoTracking()
                    .Include(p => p.TargetInvoice)
                        .ThenInclude(i => i.Reservation)
                            .ThenInclude(r => r!.RentalAgreement)
                    .FirstOrDefaultAsync(p => p.Id == paymentId, cancellationToken)
                    ?? payment;
            }
        }

        var invoice = payment.TargetInvoice;
        var reservation = invoice?.Reservation;
        string? checkInQrToken = null;
        if (reservation?.Status == ReservationStatusConstants.Confirmed)
        {
            checkInQrToken = _qrTokenService?.IssueToken(
                QrTokenPurposeConstants.CheckIn,
                reservation.Id,
                reservation.RentalAgreement?.Id,
                customerId,
                reservation.FacilityId,
                TimeSpan.FromDays(Math.Max(1, _rentalSettings.CheckInQrTtlDays)));
        }

        return new PaymentStatusDto
        {
            PaymentId = payment.Id,
            InvoiceId = payment.TargetInvoiceId,
            InvoiceStatus = invoice?.Status ?? string.Empty,
            ReservationId = reservation?.Id,
            ReservationStatus = reservation?.Status,
            PaymentStatus = payment.Status,
            PaidAmount = invoice?.PaidAmount ?? payment.Amount,
            TotalAmount = invoice?.TotalAmount ?? payment.Amount,
            RequiresReconciliation = NeedsReconciliation(payment.Metadata),
            CheckInQrToken = checkInQrToken
        };
    }

    public async Task<bool> ProcessSePayWebhookAsync(
        SePayWebhookPayload payload,
        CancellationToken cancellationToken = default)
    {
        var result = await ProcessSePayWebhookWithResultAsync(payload, cancellationToken);
        return result.Processed;
    }

    public async Task<SePayWebhookResultDto> ProcessSePayWebhookWithResultAsync(
        SePayWebhookPayload payload,
        CancellationToken cancellationToken = default)
    {
        if (payload == null)
            return Unmatched();

        var contentText = $"{payload.Code} {payload.Content} {payload.Description}".Trim();
        if (string.IsNullOrWhiteSpace(contentText))
            return Unmatched();

        if (payload.TransferAmount <= 0)
        {
            _logger.LogWarning(PaymentLogMessages.NonPositiveTransfer, payload.TransferAmount);
            return Unmatched();
        }

        if (string.Equals(payload.TransferType, SePayConstants.TransferTypeOut, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogInformation(PaymentLogMessages.OutgoingDebitIgnored);
            return Unmatched();
        }

        var externalEventId = ResolveExternalEventId(payload);
        var transactionRef = !string.IsNullOrWhiteSpace(payload.ReferenceCode)
            ? payload.ReferenceCode.Trim()
            : (payload.Id > 0 ? payload.Id.ToString(CultureInfo.InvariantCulture) : externalEventId);

        // 1. Primary Idempotency check in integration_events & payments
        if (await IsDuplicateEventAsync(externalEventId, transactionRef, cancellationToken))
        {
            _logger.LogInformation(PaymentLogMessages.TransactionReplay, transactionRef);
            var prev = await _dbContext.Payments.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Provider == PaymentConstants.ProviderSePay && p.ProviderTransactionId == transactionRef, cancellationToken);
            return new SePayWebhookResultDto
            {
                Processed = true,
                Action = "duplicate_ignored",
                PaymentId = prev?.Id,
                InvoiceId = prev?.TargetInvoiceId
            };
        }

        var prefix = !string.IsNullOrWhiteSpace(_sePayConfig.InvoicePrefix)
            ? _sePayConfig.InvoicePrefix.Trim()
            : SePayConstants.DefaultInvoicePrefix;
        var prefixMatch = Regex.Match(contentText, $@"{Regex.Escape(prefix)}[\s\-_]*(\d+)", RegexOptions.IgnoreCase);

        var invoice = await MatchInvoiceAsync(contentText, prefixMatch, cancellationToken);
        if (invoice == null)
        {
            var renewalResult = await TryProcessRenewalWebhookAsync(contentText, prefixMatch, payload, externalEventId, cancellationToken);
            if (renewalResult != null) return renewalResult;

            _logger.LogWarning("SePay webhook unmatched: Content='{Content}', Amount={Amount}, ReferenceCode='{ReferenceCode}', GatewayId={GatewayId}",
                payload.Content, payload.TransferAmount, payload.ReferenceCode, payload.Id);
            return Unmatched();
        }

        if (invoice.Status == InvoiceStatusConstants.Paid)
        {
            _logger.LogInformation(PaymentLogMessages.InvoiceAlreadyPaid, invoice.Id);
            await RecordIntegrationEventAsync("sepay", externalEventId, "bank_transfer", invoice.Id, payload.TransferAmount, IntegrationEventStatus.Ignored, cancellationToken);
            return new SePayWebhookResultDto { Processed = true, Action = "duplicate_ignored", InvoiceId = invoice.Id, ReservationId = invoice.ReservationId };
        }

        var now = DateTimeOffset.UtcNow;
        var remainingBalance = Math.Max(0m, invoice.TotalAmount - invoice.PaidAmount);

        var requiresReconciliation = invoice.Status == InvoiceStatusConstants.Voided ||
            invoice.Reservation?.Status is ReservationStatusConstants.Cancelled or ReservationStatusConstants.Expired;

        // 2. Partial Payment (Underpayment) on still-active invoice
        if (!requiresReconciliation && payload.TransferAmount < remainingBalance)
        {
            return await RecordPartialPaymentAsync(
                invoice,
                payload.TransferAmount,
                PaymentConstants.MethodBankTransfer,
                PaymentConstants.ProviderSePay,
                transactionRef,
                externalEventId,
                cancellationToken);
        }

        // 3. Full, Overpayment, Transfer, or Late Payment
        var payment = await _dbContext.Payments
            .FirstOrDefaultAsync(p => p.TargetInvoiceId == invoice.Id && p.Status == PaymentConstants.StatusPending, cancellationToken);

        if (payment == null)
        {
            payment = new Payment
            {
                CustomerId = invoice.CustomerId,
                TargetInvoiceId = invoice.Id,
                TargetInvoice = invoice,
                Customer = invoice.Customer,
                Amount = payload.TransferAmount,
                Currency = PaymentConstants.CurrencyVnd,
                Method = PaymentConstants.MethodBankTransfer,
                Provider = PaymentConstants.ProviderSePay,
                ProviderTransactionId = transactionRef,
                IdempotencyKey = $"SEPAY-{externalEventId}-{Guid.NewGuid():N}",
                Status = PaymentConstants.StatusPending,
                Metadata = "{}",
                CreatedAt = now,
                UpdatedAt = now
            };
            _dbContext.Payments.Add(payment);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        else
        {
            payment.TargetInvoice = invoice;
            payment.Customer = invoice.Customer;
            payment.Amount = payload.TransferAmount;
            payment.ProviderTransactionId = transactionRef;
            payment.UpdatedAt = now;
        }

        return await CompletePaymentWithResultAsync(payment, transactionRef, externalEventId, cancellationToken);
    }

    public async Task<List<PaymentHistoryDto>> GetMyPaymentHistoryAsync(
        long customerId,
        CancellationToken cancellationToken = default)
    {
        var list = await _dbContext.Payments
            .AsNoTracking()
            .Include(p => p.TargetInvoice)
                .ThenInclude(i => i.Reservation)
                    .ThenInclude(r => r!.RentalAgreement)
            .Where(p => p.CustomerId == customerId)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync(cancellationToken);

        var history = list.Select(p => new PaymentHistoryDto
        {
            PaymentId = p.Id,
            InvoiceId = p.TargetInvoiceId,
            InvoiceNo = p.TargetInvoice?.InvoiceNo ?? string.Empty,
            ReservationId = p.TargetInvoice?.ReservationId,
            ReservationCode = p.TargetInvoice?.Reservation?.ReservationCode,
            ReservationStatus = p.TargetInvoice?.Reservation?.Status,
            HoldUntil = p.TargetInvoice?.Reservation?.HoldUntil,
            CanCancelReservation = p.TargetInvoice?.Reservation is { } reservation &&
                (reservation.Status == ReservationStatusConstants.Pending ||
                 reservation.Status == ReservationStatusConstants.AwaitingDeposit ||
                 reservation.Status == ReservationStatusConstants.Confirmed) &&
                (reservation.RentalAgreement == null ||
                 (reservation.RentalAgreement.Status == RentalAgreementStatusConstants.Draft &&
                  reservation.RentalAgreement.CheckedInAt == null)),
            Amount = p.Amount,
            Currency = p.Currency,
            Method = p.Method,
            Provider = p.Provider,
            ProviderTransactionId = p.ProviderTransactionId,
            Status = (p.Status == PaymentConstants.StatusPending &&
                      string.Equals(p.TargetInvoice?.Status, InvoiceStatusConstants.Voided, StringComparison.OrdinalIgnoreCase))
                ? PaymentConstants.StatusCancelled
                : p.Status,
            PaidAt = p.PaidAt,
            CreatedAt = p.CreatedAt,
            FailureReason = p.FailureReason,
            RequiresReconciliation = NeedsReconciliation(p.Metadata)
        }).ToList();

        var renewals = await _dbContext.RentalRenewals
            .AsNoTracking()
            .Include(r => r.Agreement)
            .Where(r => r.RequestedBy == customerId || (r.Agreement != null && r.Agreement.CustomerId == customerId))
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        foreach (var r in renewals)
        {
            var months = Math.Max(1, (r.RequestedEndDate.Year - r.OldEndDate.Year) * 12 + r.RequestedEndDate.Month - r.OldEndDate.Month);
            var amount = (r.NewMonthlyRate ?? r.OldMonthlyRate) * months;
            var status = r.Status switch
            {
                _ when string.Equals(r.Status, RenewalStatusConstants.PendingPayment, StringComparison.OrdinalIgnoreCase) =>
                    now - r.CreatedAt > TimeSpan.FromMinutes(_rentalSettings.RenewalHoldMinutes) ? PaymentConstants.StatusExpired : PaymentConstants.StatusPending,
                _ when string.Equals(r.Status, RenewalStatusConstants.Paid, StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(r.Status, RenewalStatusConstants.Approved, StringComparison.OrdinalIgnoreCase) => PaymentConstants.StatusSucceeded,
                _ when string.Equals(r.Status, RenewalStatusConstants.Cancelled, StringComparison.OrdinalIgnoreCase) => PaymentConstants.StatusCancelled,
                _ when string.Equals(r.Status, RenewalStatusConstants.Rejected, StringComparison.OrdinalIgnoreCase) => PaymentConstants.StatusFailed,
                _ => r.Status
            };

            history.Add(new PaymentHistoryDto
            {
                PaymentId = 0,
                InvoiceId = 0,
                InvoiceNo = $"RNW-{r.Id}",
                ReservationId = null,
                ReservationCode = !string.IsNullOrWhiteSpace(r.Agreement?.AgreementNo) ? $"RNW-{r.Agreement.AgreementNo}" : $"RNW-{r.Id}",
                Amount = amount,
                Currency = PaymentConstants.CurrencyVnd,
                Method = PaymentConstants.MethodBankTransfer,
                Provider = PaymentConstants.ProviderSePay,
                Status = status,
                PaidAt = r.ReviewedAt,
                CreatedAt = r.CreatedAt,
                RenewalId = r.Id,
                AgreementNo = r.Agreement?.AgreementNo
            });
        }

        return history.OrderByDescending(h => h.CreatedAt).ToList();
    }

    public async Task<PagedResult<PaymentHistoryDto>> GetMyPaymentHistoryPagedAsync(
        long customerId,
        int page = PaginationConstants.DefaultPageNumber,
        int pageSize = PaginationConstants.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        page = Math.Max(PaginationConstants.DefaultPageNumber, page);
        pageSize = Math.Clamp(pageSize, PaginationConstants.MinPageSize, PaginationConstants.MaxPageSize);
        var all = await GetMyPaymentHistoryAsync(customerId, cancellationToken);
        var items = all.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return new PagedResult<PaymentHistoryDto>(items, all.Count, page, pageSize);
    }

    public async Task<List<UnpaidInvoiceDto>> GetMyUnpaidInvoicesAsync(
        long customerId,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        return await _dbContext.Invoices
            .AsNoTracking()
            .Include(i => i.Reservation)
            .Include(i => i.Agreement)
            .Where(i => i.CustomerId == customerId &&
                        (i.Status == InvoiceStatusConstants.Open || i.Status == InvoiceStatusConstants.Draft ||
                         i.Status == InvoiceStatusConstants.PartiallyPaid || i.Status == InvoiceStatusConstants.Overdue) &&
                        i.TotalAmount > i.PaidAmount &&
                        (i.Reservation == null ||
                         ((i.Reservation.Status == ReservationStatusConstants.Pending ||
                           i.Reservation.Status == ReservationStatusConstants.AwaitingDeposit) &&
                          i.Reservation.HoldUntil > now)))
            .OrderBy(i => i.DueDate)
            .ThenByDescending(i => i.CreatedAt)
            .Select(i => new UnpaidInvoiceDto
            {
                InvoiceId = i.Id,
                InvoiceNo = i.InvoiceNo,
                ReservationId = i.ReservationId,
                ReservationCode = i.Reservation != null ? i.Reservation.ReservationCode : null,
                ReservationStatus = i.Reservation != null ? i.Reservation.Status : null,
                HoldUntil = i.Reservation != null ? i.Reservation.HoldUntil : null,
                AgreementNo = i.Agreement != null ? i.Agreement.AgreementNo : null,
                AmountDue = i.TotalAmount - i.PaidAmount,
                Currency = i.Currency,
                Status = i.Status,
                DueDate = i.DueDate,
                CreatedAt = i.CreatedAt
            })
            .ToListAsync(cancellationToken);
    }

    private CheckoutResponse BuildCheckoutResponse(long paymentId, long reservationId, long invoiceId, string invoiceNo, decimal amount, int expiresInSeconds, string transferContent)
    {
        var qrUrl = VietQrUrlBuilder.Build(_vietQrConfig, amount, transferContent);
        return new CheckoutResponse
        {
            PaymentId = paymentId,
            ReservationId = reservationId,
            InvoiceId = invoiceId,
            InvoiceNo = invoiceNo,
            Amount = amount,
            Currency = PaymentConstants.CurrencyVnd,
            PaymentMethod = PaymentConstants.MethodBankTransfer,
            ExpiresInSeconds = expiresInSeconds,
            VietQr = new VietQrPaymentInfo
            {
                BankCode = _vietQrConfig.BankCode ?? string.Empty,
                AccountNo = _vietQrConfig.AccountNo ?? string.Empty,
                AccountName = _vietQrConfig.AccountName ?? string.Empty,
                Amount = amount,
                TransferContent = transferContent,
                QrImageUrl = qrUrl
            }
        };
    }

    private async Task<Invoice?> MatchInvoiceAsync(string contentText, Match prefixMatch, CancellationToken ct)
    {
        if (prefixMatch.Success && long.TryParse(prefixMatch.Groups[1].Value, out var invoiceId))
        {
            var matched = await LoadInvoiceGraphAsync(i => i.Id == invoiceId, ct);
            if (matched != null) return matched;
        }

        var invMatch = Regex.Match(contentText, @"INV[\s\-_]*([0-9A-Za-z\-_]+)", RegexOptions.IgnoreCase);
        if (invMatch.Success)
        {
            var matchedCode = invMatch.Groups[0].Value.Replace(" ", "");
            var exact = await LoadInvoiceGraphAsync(i => i.InvoiceNo == matchedCode, ct);
            if (exact != null) return exact;

            var matched = await LoadInvoiceGraphAsync(i => i.InvoiceNo.Contains(matchedCode) || matchedCode.Contains(i.InvoiceNo), ct);
            if (matched != null) return matched;
        }

        var rsvMatch = Regex.Match(contentText, @"RSV[\s\-_]*([0-9A-Za-z\-_]+)", RegexOptions.IgnoreCase);
        if (rsvMatch.Success)
        {
            var matchedRsv = rsvMatch.Groups[0].Value.Replace(" ", "");
            var exact = await LoadInvoiceGraphAsync(i => i.Reservation != null && i.Reservation.ReservationCode == matchedRsv, ct);
            if (exact != null) return exact;

            return await LoadInvoiceGraphAsync(i => i.Reservation != null &&
                (i.Reservation.ReservationCode.Contains(matchedRsv) || matchedRsv.Contains(i.Reservation.ReservationCode)), ct);
        }

        return null;
    }

    private Task<Invoice?> LoadInvoiceGraphAsync(System.Linq.Expressions.Expression<Func<Invoice, bool>> predicate, CancellationToken ct) =>
        _dbContext.Invoices
            .Include(i => i.Reservation).ThenInclude(r => r!.Facility)
            .Include(i => i.Reservation).ThenInclude(r => r!.UnitType)
            .Include(i => i.Customer).ThenInclude(c => c.User)
            .FirstOrDefaultAsync(predicate, ct);

    private async Task<SePayWebhookResultDto?> TryProcessRenewalWebhookAsync(
        string contentText,
        Match prefixMatch,
        SePayWebhookPayload payload,
        string externalEventId,
        CancellationToken ct)
    {
        RentalRenewal? renewal = null;
        var rnwMatch = Regex.Match(contentText, @"RNW[\s\-_]*(\d+)", RegexOptions.IgnoreCase);
        if (rnwMatch.Success && long.TryParse(rnwMatch.Groups[1].Value, out var parsedRnwId))
            renewal = await _dbContext.RentalRenewals.Include(r => r.Agreement).FirstOrDefaultAsync(r => r.Id == parsedRnwId, ct);

        if (renewal == null && prefixMatch.Success && long.TryParse(prefixMatch.Groups[1].Value, out var prefixNum))
            renewal = await _dbContext.RentalRenewals.Include(r => r.Agreement).FirstOrDefaultAsync(r => r.Id == prefixNum, ct);

        if (renewal == null) return null;

        var renewalPeriod = $"{PaymentConstants.RenewalInvoicePrefix}{renewal.Id}";
        var renewalInvoice = await _dbContext.Invoices
            .FirstOrDefaultAsync(i => i.AgreementId == renewal.AgreementId
                                   && i.BillingPeriod == renewalPeriod
                                   && i.Status != InvoiceStatusConstants.Voided, ct);

        var months = Math.Max(1, (renewal.RequestedEndDate.Year - renewal.OldEndDate.Year) * 12 + renewal.RequestedEndDate.Month - renewal.OldEndDate.Month);
        var renewalAmount = renewalInvoice != null
            ? Math.Max(0m, renewalInvoice.TotalAmount - renewalInvoice.PaidAmount)
            : (renewal.NewMonthlyRate ?? renewal.OldMonthlyRate) * months;

        if (payload.TransferAmount != renewalAmount)
        {
            _logger.LogWarning("Renewal #{RenewalId} received {ReceivedAmount:N0} VND but requires {ExpectedAmount:N0} VND.", renewal.Id, payload.TransferAmount, renewalAmount);
            return Unmatched();
        }

        var renewalEventId = !string.IsNullOrWhiteSpace(payload.ReferenceCode)
            ? payload.ReferenceCode.Trim()
            : $"renewal-{payload.Id}";

        if (await _dbContext.IntegrationEvents.AnyAsync(e =>
                (e.Source == "sepay_renewal" || e.Source == "sepay") &&
                (e.ExternalEventId == renewalEventId || e.ExternalEventId == externalEventId) &&
                e.Status == "processed", ct))
        {
            return new SePayWebhookResultDto { Processed = true, Action = "duplicate_ignored" };
        }

        var nowTime = DateTimeOffset.UtcNow;

        if (renewalInvoice != null && renewalInvoice.Status != InvoiceStatusConstants.Paid)
        {
            var payment = await _dbContext.Payments
                .FirstOrDefaultAsync(p => p.TargetInvoiceId == renewalInvoice.Id && p.Status == PaymentConstants.StatusPending, ct);

            if (payment == null)
            {
                payment = new Payment
                {
                    CustomerId = renewalInvoice.CustomerId,
                    TargetInvoiceId = renewalInvoice.Id,
                    Amount = payload.TransferAmount,
                    Currency = renewalInvoice.Currency ?? PaymentConstants.CurrencyVnd,
                    Method = PaymentConstants.MethodBankTransfer,
                    Provider = PaymentConstants.ProviderSePay,
                    ProviderTransactionId = renewalEventId,
                    IdempotencyKey = $"RNW-{renewal.Id}-{renewalEventId}",
                    Status = PaymentConstants.StatusSucceeded,
                    Metadata = "{}",
                    PaidAt = nowTime,
                    CreatedAt = nowTime,
                    UpdatedAt = nowTime
                };
                _dbContext.Payments.Add(payment);
            }
            else
            {
                payment.Status = PaymentConstants.StatusSucceeded;
                payment.PaidAt = nowTime;
                payment.ProviderTransactionId = renewalEventId;
                payment.UpdatedAt = nowTime;
            }
            await _dbContext.SaveChangesAsync(ct);

            var hasAlloc = await _dbContext.PaymentAllocations
                .AnyAsync(pa => pa.PaymentId == payment.Id && pa.InvoiceId == renewalInvoice.Id, ct);
            if (!hasAlloc && payload.TransferAmount > 0)
            {
                _dbContext.PaymentAllocations.Add(new PaymentAllocation
                {
                    PaymentId = payment.Id,
                    InvoiceId = renewalInvoice.Id,
                    AllocatedAmount = Math.Min(payload.TransferAmount, Math.Max(0m, renewalInvoice.TotalAmount - renewalInvoice.PaidAmount)),
                    AllocatedAt = nowTime
                });
                await _dbContext.SaveChangesAsync(ct);
            }

            renewalInvoice.PaidAmount = renewalInvoice.TotalAmount;
            renewalInvoice.Status = InvoiceStatusConstants.Paid;
            renewalInvoice.UpdatedAt = nowTime;
        }

        await ApplyRenewalAndCureAgreementAsync(renewal, renewalInvoice?.Id, nowTime, ct);

        _dbContext.IntegrationEvents.Add(new IntegrationEvent
        {
            Source = "sepay_renewal",
            ExternalEventId = renewalEventId,
            EventType = "renewal_payment",
            Payload = $"{{\"renewalId\":{renewal.Id},\"amount\":{payload.TransferAmount.ToString(CultureInfo.InvariantCulture)}}}",
            Status = IntegrationEventStatus.Processed.ToDbValue(),
            ReceivedAt = nowTime,
            ProcessedAt = nowTime
        });

        await _dbContext.SaveChangesAsync(ct);
        _logger.LogInformation("Renewal #{RenewalId} confirmed and agreement restored via SePay webhook.", renewal.Id);
        return new SePayWebhookResultDto
        {
            Processed = true,
            Action = "renewal_confirmed",
            InvoiceId = renewalInvoice?.Id
        };
    }

    private async Task ApplyRenewalAndCureAgreementAsync(
        RentalRenewal renewal,
        long? renewalInvoiceId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        renewal.Status = RenewalStatusConstants.Approved;
        renewal.ApprovedEndDate = renewal.RequestedEndDate;
        renewal.ReviewedAt = now;

        if (renewalInvoiceId.HasValue)
        {
            var renewalRedemptions = await _dbContext.PromotionRedemptions
                .Where(pr => pr.InvoiceId == renewalInvoiceId.Value
                             && pr.Status == PromotionRedemptionStatusConstants.Reserved)
                .ToListAsync(ct);
            foreach (var red in renewalRedemptions)
            {
                red.Status = PromotionRedemptionStatusConstants.Applied;
            }
        }

        var agreement = renewal.Agreement ?? await _dbContext.RentalAgreements
            .FirstOrDefaultAsync(a => a.Id == renewal.AgreementId, ct);

        if (agreement != null)
        {
            agreement.EndDate = renewal.RequestedEndDate;
            if (renewal.NewMonthlyRate.HasValue && renewal.NewMonthlyRate.Value > 0)
            {
                agreement.MonthlyRateSnapshot = renewal.NewMonthlyRate.Value;
            }
            if (agreement.Status is RentalAgreementStatusConstants.ExpiringSoon
                or RentalAgreementStatusConstants.Overdue
                or "extended"
                or "expired")
            {
                agreement.Status = RentalAgreementStatusConstants.Active;
            }
            agreement.UpdatedAt = now;

            // Settle carried-over past-due non-transfer invoices covered by renewal
            var overdueInvoices = await _dbContext.Invoices
                .Where(i => i.AgreementId == agreement.Id
                            && (renewalInvoiceId == null || i.Id != renewalInvoiceId.Value)
                            && (i.Status == InvoiceStatusConstants.Overdue || i.Status == InvoiceStatusConstants.Open || i.Status == InvoiceStatusConstants.PartiallyPaid)
                            && (i.BillingPeriod == null || (!i.BillingPeriod.StartsWith(TransferConstants.BillingPeriodPrefix)
                                                             && !i.BillingPeriod.StartsWith(PaymentConstants.RenewalInvoicePrefix))))
                .ToListAsync(ct);

            foreach (var ovd in overdueInvoices)
            {
                if (ovd.Status == InvoiceStatusConstants.Overdue || ovd.DueDate <= DateOnly.FromDateTime(now.UtcDateTime))
                {
                    var isAutoRenewalInvoice = !string.IsNullOrWhiteSpace(ovd.BillingPeriod)
                        && (ovd.BillingPeriod.StartsWith("AUTO-RNW-", StringComparison.OrdinalIgnoreCase)
                            || ovd.BillingPeriod.StartsWith("AUTO-OVD-", StringComparison.OrdinalIgnoreCase));

                    if (isAutoRenewalInvoice && ovd.PaidAmount <= 0m)
                    {
                        ovd.Status = InvoiceStatusConstants.Voided;
                    }
                    else
                    {
                        ovd.PaidAmount = ovd.TotalAmount;
                        ovd.Status = InvoiceStatusConstants.Paid;
                    }
                    ovd.UpdatedAt = now;
                }
            }
        }

        var activeAllocations = await _dbContext.UnitAllocations
            .Where(ua => ua.AgreementId == renewal.AgreementId && ua.Status == AllocationStatusConstants.Active)
            .ToListAsync(ct);
        foreach (var alloc in activeAllocations)
        {
            alloc.AllocationEndDate = renewal.RequestedEndDate;
        }

        // Cure any open delinquency cases on this agreement
        var openCases = await _dbContext.DelinquencyCases
            .Where(dc => dc.AgreementId == renewal.AgreementId && dc.ResolvedAt == null
                         && dc.Status != DelinquencyCaseStatusConstants.Cured && dc.Status != DelinquencyCaseStatusConstants.Waived)
            .ToListAsync(ct);

        foreach (var dc in openCases)
        {
            dc.Status = DelinquencyCaseStatusConstants.Cured;
            dc.ResolvedAt = now;
            _dbContext.DelinquencyActions.Add(new DelinquencyAction
            {
                DelinquencyCaseId = dc.Id,
                ActionType = DelinquencyActionTypeConstants.Note,
                Details = JsonSerializer.Serialize(new { note = $"Delinquency cured automatically by renewal #{renewal.Id}.", system = true }),
                PerformedBy = null,
                OccurredAt = now
            });
        }

        // Restore any suspended PIN / access credentials
        var suspendedCreds = await _dbContext.AccessCredentials
            .Where(ac => ac.AgreementId == renewal.AgreementId && ac.Status == CredentialStatusConstants.Suspended)
            .ToListAsync(ct);

        foreach (var cred in suspendedCreds)
        {
            cred.Status = CredentialStatusConstants.Active;
            cred.RevokedAt = null;
        }

        if (agreement != null)
        {
            await DispatchUserNotificationOrFallbackAsync(
                agreement.CustomerId,
                NotificationTemplateCodes.RentalRenewalCompleted,
                _notificationSettings.NotifyOnPaymentEvents,
                new Dictionary<string, string?>
                {
                    ["AgreementNo"] = agreement.AgreementNo,
                    ["NewEndDate"] = _notificationSettings.FormatDate(renewal.RequestedEndDate)
                },
                new { agreementId = agreement.Id, renewalId = renewal.Id, newEndDate = renewal.RequestedEndDate },
                $"renewal-paid-{renewal.Id}",
                $"Gia hạn hợp đồng #{agreement.AgreementNo} thành công",
                $"Hợp đồng #{agreement.AgreementNo} đã được gia hạn đến {renewal.RequestedEndDate:dd/MM/yyyy} và quyền truy cập đã được khôi phục.",
                ct);
        }
    }

    private async Task TryCureOverdueAgreementOnInvoiceSettledAsync(long agreementId, DateTimeOffset now, CancellationToken ct, Invoice? settledInvoice = null)
    {
        var agreement = await _dbContext.RentalAgreements
            .Include(a => a.Facility)
            .Include(a => a.Invoices)
            .FirstOrDefaultAsync(a => a.Id == agreementId, ct);

        if (agreement == null) return;

        var isAutoRenewalPaid = settledInvoice != null
            && !string.IsNullOrWhiteSpace(settledInvoice.BillingPeriod)
            && (settledInvoice.BillingPeriod.StartsWith("AUTO-RNW-", StringComparison.OrdinalIgnoreCase)
                || settledInvoice.BillingPeriod.StartsWith("AUTO-OVD-", StringComparison.OrdinalIgnoreCase));

        if (isAutoRenewalPaid)
        {
            agreement.EndDate = agreement.EndDate.AddMonths(1);
            agreement.UpdatedAt = now;

            var activeAllocations = await _dbContext.UnitAllocations
                .Where(ua => ua.AgreementId == agreementId && ua.Status == AllocationStatusConstants.Active)
                .ToListAsync(ct);
            foreach (var alloc in activeAllocations)
            {
                alloc.AllocationEndDate = agreement.EndDate;
            }
        }

        var tz = TimeZoneHelper.ResolveTimeZone(agreement.Facility?.Timezone, _rentalSettings.DefaultTimezone);
        var localToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, tz).DateTime);

        var hasRemainingDebt = agreement.Invoices.Any(i =>
            (i.Status == InvoiceStatusConstants.Overdue || ((i.Status == InvoiceStatusConstants.Open || i.Status == InvoiceStatusConstants.PartiallyPaid) && i.DueDate < localToday))
            && (i.TotalAmount - i.PaidAmount) > 0
            && (i.BillingPeriod == null || !i.BillingPeriod.StartsWith(TransferConstants.BillingPeriodPrefix, StringComparison.OrdinalIgnoreCase)));

        if (hasRemainingDebt) return;

        var openCases = await _dbContext.DelinquencyCases
            .Where(dc => dc.AgreementId == agreementId && dc.ResolvedAt == null
                         && dc.Status != DelinquencyCaseStatusConstants.Cured && dc.Status != DelinquencyCaseStatusConstants.Waived)
            .ToListAsync(ct);

        foreach (var dc in openCases)
        {
            dc.Status = DelinquencyCaseStatusConstants.Cured;
            dc.ResolvedAt = now;
            _dbContext.DelinquencyActions.Add(new DelinquencyAction
            {
                DelinquencyCaseId = dc.Id,
                ActionType = DelinquencyActionTypeConstants.Note,
                Details = JsonSerializer.Serialize(new { note = "Overdue invoices settled via payment.", system = true }),
                PerformedBy = null,
                OccurredAt = now
            });
        }

        var suspendedCreds = await _dbContext.AccessCredentials
            .Where(ac => ac.AgreementId == agreementId && ac.Status == CredentialStatusConstants.Suspended)
            .ToListAsync(ct);

        foreach (var cred in suspendedCreds)
        {
            cred.Status = CredentialStatusConstants.Active;
            cred.RevokedAt = null;
        }

        if (agreement.Status is RentalAgreementStatusConstants.Overdue or RentalAgreementStatusConstants.ExpiringSoon or "extended" or "expired"
            && agreement.EndDate >= localToday)
        {
            agreement.Status = RentalAgreementStatusConstants.Active;
            agreement.UpdatedAt = now;
        }

        if (agreement.DepositBalance < 0)
        {
            agreement.DepositBalance = 0m;
            agreement.NegativeDebtNotifiedAt = null;
            agreement.UpdatedAt = now;
        }

        if (agreement.Status == RentalAgreementStatusConstants.CheckoutPending)
        {
            var hasAnyUnpaid = agreement.Invoices.Any(i =>
                (i.Status == InvoiceStatusConstants.Open || i.Status == InvoiceStatusConstants.Overdue || i.Status == InvoiceStatusConstants.PartiallyPaid)
                && (i.TotalAmount - i.PaidAmount) > 0);

            var hasPendingRefunds = await _dbContext.Refunds
                .AnyAsync(r => r.AgreementId == agreementId && (r.Status == RefundStatusConstants.Pending || r.Status == RefundStatusConstants.PendingManagerPayout || r.Status == RefundStatusConstants.PendingCounterPayout), ct);

            if (!hasAnyUnpaid && !hasPendingRefunds)
            {
                agreement.Status = RentalAgreementStatusConstants.Completed;
                agreement.ActualEndDate ??= localToday;
                agreement.UpdatedAt = now;

                var moveOut = await _dbContext.MoveOutRequests
                    .FirstOrDefaultAsync(m => m.AgreementId == agreementId && m.Status != MoveOutStatusConstants.Completed && m.Status != MoveOutStatusConstants.Cancelled, ct);
                if (moveOut != null)
                {
                    moveOut.Status = MoveOutStatusConstants.Completed;
                    moveOut.FinalizedAt = now;
                    moveOut.UpdatedAt = now;
                }
            }
        }
    }

    private async Task ExecutePaidUnitTransferAsync(
        UnitTransferRequest transfer,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (!transfer.ReviewedAt.HasValue)
        {
            return;
        }

        var agreement = transfer.Agreement;
        if (agreement == null)
        {
            agreement = await _dbContext.RentalAgreements
                .Include(a => a.UnitAllocations)
                .FirstOrDefaultAsync(a => a.Id == transfer.AgreementId, ct);
        }

        if (agreement == null) return;

        var sourceFacilityId = transfer.FromUnit?.FacilityId ?? agreement.FacilityId;

        var targetUnit = transfer.ToUnit;
        if (targetUnit == null && transfer.ToUnitId.HasValue)
        {
            targetUnit = await _dbContext.StorageUnits.FirstOrDefaultAsync(u => u.Id == transfer.ToUnitId.Value, ct);
        }

        if (targetUnit == null)
        {
            targetUnit = await _dbContext.StorageUnits
                .FirstOrDefaultAsync(u => u.FacilityId == transfer.RequestedFacilityId
                                       && u.UnitTypeId == transfer.RequestedUnitTypeId
                                       && u.PhysicalStatus == StorageUnitStatusConstants.Available
                                       && u.Id != transfer.FromUnitId, ct);
            if (targetUnit != null)
            {
                transfer.ToUnitId = targetUnit.Id;
                transfer.ToUnit = targetUnit;
            }
        }

        if (targetUnit == null)
        {
            transfer.Status = TransferRequestStatusConstants.Paid;
            await _dbContext.SaveChangesAsync(ct);
            return;
        }

        // Cross-facility transfers MUST go through 2-stage physical Staff handover:
        // 1) Source Facility Staff verifies old unit condition & confirms move-out -> MovedOut_InTransit
        // 2) Destination Facility Staff inspects/hands over new unit & issues fresh 6-digit PIN -> Completed
        if (targetUnit.FacilityId != sourceFacilityId)
        {
            transfer.ToUnitId = targetUnit.Id;
            transfer.ToUnit = targetUnit;
            if (!string.Equals(targetUnit.PhysicalStatus, StorageUnitStatusConstants.Reserved, StringComparison.OrdinalIgnoreCase))
            {
                targetUnit.PhysicalStatus = StorageUnitStatusConstants.Reserved;
                targetUnit.UpdatedAt = now;
            }
            transfer.Status = TransferRequestStatusConstants.Paid;
            transfer.CompletedAt = null;
            await _dbContext.SaveChangesAsync(ct);

            await NotifyPaidTransferCompletedAsync(transfer, agreement, targetUnit, sourceFacilityId, ct);
            return;
        }

        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var activeAlloc = agreement.UnitAllocations
            .FirstOrDefault(ua => ua.Status == AllocationStatusConstants.Active);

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

        List<SupportTicket>? linkedTickets = null;
        if (agreement.FacilityId != targetUnit.FacilityId)
        {
            linkedTickets = await _dbContext.SupportTickets
                .Where(t => t.AgreementId == agreement.Id && t.FacilityId != targetUnit.FacilityId)
                .ToListAsync(ct);
            foreach (var ticket in linkedTickets)
            {
                ticket.AgreementId = null;
            }
        }

        if (activeAlloc != null || linkedTickets is { Count: > 0 })
        {
            await _dbContext.SaveChangesAsync(ct);
        }

        if (transfer.FromUnit != null)
        {
            transfer.FromUnit.PhysicalStatus = StorageUnitStatusConstants.Maintenance;
            transfer.FromUnit.UpdatedAt = now;
        }

        agreement.FacilityId = targetUnit.FacilityId;
        var effectiveRateDate = transfer.MoveOutDate != default ? transfer.MoveOutDate : today;
        var targetRate = await _dbContext.FacilityRates
            .AsNoTracking()
            .Where(r => r.FacilityId == targetUnit.FacilityId
                     && r.UnitTypeId == targetUnit.UnitTypeId
                     && r.ValidFrom <= effectiveRateDate
                     && (r.ValidTo == null || r.ValidTo >= effectiveRateDate))
            .OrderByDescending(r => r.ValidFrom)
            .FirstOrDefaultAsync(ct);

        if (targetRate != null && targetRate.MonthlyRate > 0)
        {
            agreement.MonthlyRateSnapshot = targetRate.MonthlyRate;
        }

        if (transfer.DiffDepositAmount > 0)
        {
            agreement.DepositSnapshot += transfer.DiffDepositAmount;
            agreement.DepositBalance += transfer.DiffDepositAmount;
        }

        agreement.UpdatedAt = now;
        await _dbContext.SaveChangesAsync(ct);

        targetUnit.PhysicalStatus = StorageUnitStatusConstants.Occupied;
        targetUnit.UpdatedAt = now;

        var allocStartDate = today < agreement.StartDate ? agreement.StartDate : today;
        var allocEndDate = agreement.EndDate > allocStartDate ? agreement.EndDate : allocStartDate.AddDays(1);

        _dbContext.UnitAllocations.Add(new UnitAllocation
        {
            AgreementId = agreement.Id,
            StorageUnitId = targetUnit.Id,
            AllocationKind = AllocationKindConstants.Rental,
            AllocationStartDate = allocStartDate,
            AllocationEndDate = allocEndDate,
            Status = AllocationStatusConstants.Active,
            CreatedAt = now
        });

        var randomPin = Random.Shared.Next(100000, 999999).ToString("D6");
        var pinCred = await _dbContext.AccessCredentials
            .Where(c => c.AgreementId == agreement.Id
                     && c.CredentialType == CredentialTypeConstants.Pin
                     && c.AuthorizedMemberId == null
                     && c.Status != CredentialStatusConstants.Revoked)
            .OrderByDescending(c => c.Status == CredentialStatusConstants.Active)
            .ThenByDescending(c => c.IssuedAt)
            .FirstOrDefaultAsync(ct);
        if (pinCred != null)
        {
            pinCred.SecretDigest = BCrypt.Net.BCrypt.HashPassword(randomPin);
            pinCred.DisplayHint = PinProtectionHelper.Encrypt(randomPin);
            pinCred.IssuedAt = now;
            if (pinCred.ExpiresAt.HasValue && pinCred.ExpiresAt.Value <= now)
            {
                pinCred.ExpiresAt = now.AddYears(1);
            }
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
                ExpiresAt = now.AddYears(1),
                Status = CredentialStatusConstants.Active,
                CreatedAt = now
            });
        }

        if (linkedTickets is { Count: > 0 } || transfer.SupportTicketId.HasValue)
        {
            // Persist new UnitAllocation and Transfer target before re-attaching tickets so trg_support_tickets_validate_scope sees the active allocation
            await _dbContext.SaveChangesAsync(ct);
        }

        if (linkedTickets is { Count: > 0 })
        {
            foreach (var ticket in linkedTickets)
            {
                ticket.AgreementId = agreement.Id;
                ticket.FacilityId = targetUnit.FacilityId;
                if (ticket.StorageUnitId != null)
                {
                    ticket.StorageUnitId = targetUnit.Id;
                }
                ticket.UpdatedAt = now;
            }
        }

        if (transfer.SupportTicketId.HasValue)
        {
            var transferTicket = linkedTickets?.FirstOrDefault(t => t.Id == transfer.SupportTicketId.Value)
                ?? await _dbContext.SupportTickets.FirstOrDefaultAsync(t => t.Id == transfer.SupportTicketId.Value, ct);
            if (transferTicket != null && transferTicket.Status is not (TicketStatusConstants.Resolved or TicketStatusConstants.Closed or TicketStatusConstants.Cancelled))
            {
                transferTicket.Status = TicketStatusConstants.Resolved;
                transferTicket.ResolvedAt = now;
                transferTicket.Resolution = $"Đã hoàn tất chuyển kho theo yêu cầu #{transfer.Id} sau khi Manager phê duyệt và xác nhận thanh toán.";
                transferTicket.UpdatedAt = now;
            }
        }

        transfer.Status = TransferRequestStatusConstants.Completed;
        transfer.CompletedAt = now;
        await _dbContext.SaveChangesAsync(ct);

        await NotifyPaidTransferCompletedAsync(transfer, agreement, targetUnit, sourceFacilityId, ct);
    }

    private async Task NotifyPaidTransferCompletedAsync(
        UnitTransferRequest transfer,
        RentalAgreement agreement,
        StorageUnit targetUnit,
        long sourceFacilityId,
        CancellationToken ct)
    {
        var isCrossFacility = targetUnit.FacilityId != sourceFacilityId;
        var facilityNames = await _dbContext.Facilities.AsNoTracking()
            .Where(f => f.Id == sourceFacilityId || f.Id == targetUnit.FacilityId)
            .ToDictionaryAsync(f => f.Id, f => f.Name, ct);

        var fromFacilityName = facilityNames.GetValueOrDefault(sourceFacilityId, sourceFacilityId.ToString());
        var targetFacilityName = facilityNames.GetValueOrDefault(targetUnit.FacilityId, targetUnit.FacilityId.ToString());
        var customerName = await _dbContext.CustomerProfiles.AsNoTracking()
            .Where(c => c.UserId == agreement.CustomerId)
            .Select(c => c.FullName)
            .FirstOrDefaultAsync(ct) ?? StaffConstants.DefaultCustomerName;

        var tokens = new Dictionary<string, string?>
        {
            ["TransferId"] = transfer.Id.ToString(),
            ["AgreementNo"] = agreement.AgreementNo,
            ["CustomerName"] = customerName,
            ["FromFacilityName"] = fromFacilityName,
            ["TargetFacilityName"] = targetFacilityName,
            ["TargetUnitCode"] = targetUnit.UnitCode,
            ["MoveInDate"] = transfer.MoveInDate.ToString(_notificationSettings.DateFormat)
        };

        var payloadData = new
        {
            transferRequestId = transfer.Id,
            agreementId = agreement.Id,
            agreementNo = agreement.AgreementNo,
            fromFacilityId = sourceFacilityId,
            targetFacilityId = targetUnit.FacilityId,
            targetUnitId = targetUnit.Id,
            targetUnitCode = targetUnit.UnitCode,
            moveInDate = transfer.MoveInDate,
            status = transfer.Status,
            isCrossFacility
        };

        if (isCrossFacility && _notificationService != null && _notificationSettings.NotifyDestinationFacilityOnCrossTransfer)
        {
            await _notificationService.DispatchToFacilityRolesAsync(
                new NotificationDispatchRequest(
                    TemplateCode: NotificationTemplateCodes.IncomingCrossFacilityTransferCompleted,
                    Tokens: tokens,
                    Data: payloadData,
                    DeduplicationKeyPrefix: $"xfer-in-paid-{transfer.Id}"),
                targetUnit.FacilityId,
                _notificationSettings.DestinationFacilityTransferRoles,
                ct);
        }

        if (_realtimeNotifier != null)
        {
            await _realtimeNotifier.SendTransferRequestUpdateAsync(targetUnit.FacilityId, payloadData);
            if (isCrossFacility)
                await _realtimeNotifier.SendTransferRequestUpdateAsync(sourceFacilityId, payloadData);
        }
    }

    private async Task<SePayWebhookResultDto> CompletePaymentWithResultAsync(
        Payment payment,
        string transactionNo,
        string externalEventId,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var invoice = payment.TargetInvoice;
        if (invoice == null && payment.TargetInvoiceId > 0)
        {
            invoice = await LoadInvoiceGraphAsync(i => i.Id == payment.TargetInvoiceId, cancellationToken);
            if (invoice != null) payment.TargetInvoice = invoice;
        }

        var customer = payment.Customer ?? invoice?.Customer;
        var reservation = invoice?.Reservation;

        UnitTransferRequest? linkedTransfer = null;
        if (invoice != null
            && !string.IsNullOrWhiteSpace(invoice.BillingPeriod)
            && invoice.BillingPeriod.StartsWith(TransferConstants.BillingPeriodPrefix, StringComparison.OrdinalIgnoreCase)
            && long.TryParse(invoice.BillingPeriod[TransferConstants.BillingPeriodPrefix.Length..], out var transferIdCheck))
        {
            linkedTransfer = await _dbContext.UnitTransferRequests
                .Include(t => t.Agreement)
                    .ThenInclude(a => a.UnitAllocations)
                .Include(t => t.FromUnit)
                .Include(t => t.ToUnit)
                .Include(t => t.SupportTicket)
                .FirstOrDefaultAsync(t => t.Id == transferIdCheck, cancellationToken);
        }

        var isBlockedTransferPayment = linkedTransfer != null && (
            !linkedTransfer.CustomerAcceptedAt.HasValue
            || !linkedTransfer.ReviewedAt.HasValue
            || linkedTransfer.Status is TransferRequestStatusConstants.Rejected
                or TransferRequestStatusConstants.Cancelled
                or TransferRequestStatusConstants.CancelledOverdueMoveOut);

        var isLatePayment = invoice?.Status == InvoiceStatusConstants.Voided ||
            (reservation != null && reservation.Status is ReservationStatusConstants.Expired or ReservationStatusConstants.Cancelled);

        if (isLatePayment || isBlockedTransferPayment)
        {
            var providerName = string.IsNullOrWhiteSpace(payment.Provider)
                ? PaymentConstants.ProviderSePay
                : payment.Provider;
            var integrationSource = ResolveIntegrationSource(providerName);

            _logger.LogWarning(PaymentLogMessages.LatePaymentState,
                reservation?.ReservationCode ?? invoice?.InvoiceNo, reservation?.Status ?? invoice?.Status);

            IDbContextTransaction? lateTx = _dbContext.Database.IsSqlServer()
                ? await _dbContext.Database.BeginTransactionAsync(cancellationToken)
                : null;

            try
            {
                payment.Status = PaymentConstants.StatusSucceeded;
                payment.PaidAt = now;
                payment.ProviderTransactionId = transactionNo;
                payment.Metadata = JsonSerializer.Serialize(new
                {
                    note = isBlockedTransferPayment
                        ? "Transfer payment received before customer fee acceptance and manager approval (or after rejection/cancellation). Manual reconciliation required."
                        : "Late payment received after invoice or reservation was closed. Manual reconciliation required.",
                    isLatePayment,
                    isBlockedTransferPayment,
                    requiresReconciliation = true,
                    invoiceStatus = invoice?.Status,
                    reservationStatus = reservation?.Status,
                    transferStatus = linkedTransfer?.Status
                });
                payment.UpdatedAt = now;
                await _dbContext.SaveChangesAsync(cancellationToken);

                if (payment.Amount > 0)
                {
                    _dbContext.Refunds.Add(new Refund
                    {
                        PaymentId = payment.Id,
                        AgreementId = null,
                        Amount = payment.Amount,
                        Currency = payment.Currency ?? PaymentConstants.CurrencyVnd,
                        Provider = providerName,
                        IdempotencyKey = isBlockedTransferPayment
                            ? $"REFUND-XFER-BLOCKED-{payment.Id}"
                            : $"REFUND-LATE-{payment.Id}",
                        Reason = isBlockedTransferPayment
                            ? "Transfer payment received without required customer fee acceptance and manager approval."
                            : "Late payment received after reservation hold expired or invoice voided.",
                        Status = RefundStatusConstants.Pending,
                        CreatedAt = now,
                        UpdatedAt = now
                    });
                }

                await RecordIntegrationEventAsync(
                    integrationSource,
                    externalEventId,
                    isBlockedTransferPayment ? "transfer_blocked_requires_reconciliation" : "late_payment",
                    invoice?.Id ?? 0,
                    payment.Amount,
                    IntegrationEventStatus.Processed,
                    cancellationToken,
                    save: false);
                await _dbContext.SaveChangesAsync(cancellationToken);

                if (lateTx != null) await lateTx.CommitAsync(cancellationToken);

                await NotifyLatePaymentAsync(payment, customer, reservation, cancellationToken);

                return new SePayWebhookResultDto
                {
                    Processed = true,
                    Action = isBlockedTransferPayment ? "transfer_blocked_requires_reconciliation" : "late_payment_flagged",
                    InvoiceId = invoice?.Id,
                    ReservationId = reservation?.Id,
                    PaymentId = payment.Id
                };
            }
            catch (Exception ex)
            {
                if (lateTx != null) await lateTx.RollbackAsync(cancellationToken);
                _logger.LogError(ex, PaymentLogMessages.LatePaymentFailed, payment.Id, ex.Message);
                throw;
            }
            finally
            {
                if (lateTx != null) await lateTx.DisposeAsync();
            }
        }

        IDbContextTransaction? transaction = _dbContext.Database.IsSqlServer()
            ? await _dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;

        try
        {
            var providerName = string.IsNullOrWhiteSpace(payment.Provider)
                ? PaymentConstants.ProviderSePay
                : payment.Provider;
            var integrationSource = ResolveIntegrationSource(providerName);

            payment.Status = PaymentConstants.StatusSucceeded;
            payment.PaidAt = now;
            payment.ProviderTransactionId = transactionNo;
            payment.UpdatedAt = now;
            await _dbContext.SaveChangesAsync(cancellationToken);

            var remainingBalance = invoice != null ? Math.Max(0m, invoice.TotalAmount - invoice.PaidAmount) : payment.Amount;
            var allocatedAmount = Math.Min(payment.Amount, remainingBalance);
            var overpaymentAmount = Math.Max(0m, payment.Amount - remainingBalance);

            var existingAllocation = await _dbContext.PaymentAllocations
                .FirstOrDefaultAsync(pa => pa.PaymentId == payment.Id && pa.InvoiceId == payment.TargetInvoiceId, cancellationToken);

            if (existingAllocation == null && allocatedAmount > 0)
            {
                _dbContext.PaymentAllocations.Add(new PaymentAllocation
                {
                    PaymentId = payment.Id,
                    InvoiceId = payment.TargetInvoiceId,
                    AllocatedAmount = allocatedAmount,
                    AllocatedAt = now
                });
                await _dbContext.SaveChangesAsync(cancellationToken);
            }

            string? transferAction = null;
            if (invoice != null)
            {
                invoice.PaidAmount += allocatedAmount;
                invoice.Status = invoice.PaidAmount >= invoice.TotalAmount
                    ? InvoiceStatusConstants.Paid
                    : (invoice.PaidAmount > 0 ? InvoiceStatusConstants.PartiallyPaid : invoice.Status);
                invoice.UpdatedAt = now;

                if (invoice.Status == InvoiceStatusConstants.Paid &&
                    !string.IsNullOrWhiteSpace(invoice.BillingPeriod) &&
                    invoice.BillingPeriod.StartsWith("TRANSFER:", StringComparison.OrdinalIgnoreCase) &&
                    long.TryParse(invoice.BillingPeriod["TRANSFER:".Length..], out var transferId))
                {
                    var transfer = await _dbContext.UnitTransferRequests
                        .Include(t => t.Agreement)
                            .ThenInclude(a => a.UnitAllocations)
                        .Include(t => t.FromUnit)
                        .Include(t => t.ToUnit)
                        .Include(t => t.SupportTicket)
                        .FirstOrDefaultAsync(t => t.Id == transferId, cancellationToken);
                    if (transfer != null)
                    {
                        if (transfer.CustomerAcceptedAt.HasValue &&
                            transfer.ReviewedAt.HasValue &&
                            (transfer.Status == TransferRequestStatusConstants.PendingPayment || transfer.Status == TransferRequestStatusConstants.Approved))
                        {
                            await ExecutePaidUnitTransferAsync(transfer, now, cancellationToken);
                            transferAction = transfer.Status == TransferRequestStatusConstants.Completed
                                ? "transfer_confirmed"
                                : transfer.Status == TransferRequestStatusConstants.Paid && transfer.ToUnitId.HasValue
                                    ? "transfer_paid_awaiting_handover"
                                    : "transfer_paid_pending_unit";
                        }
                    }
                }
                else if (invoice.Status == InvoiceStatusConstants.Paid &&
                    !string.IsNullOrWhiteSpace(invoice.BillingPeriod) &&
                    invoice.BillingPeriod.StartsWith(PaymentConstants.RenewalInvoicePrefix, StringComparison.OrdinalIgnoreCase) &&
                    long.TryParse(invoice.BillingPeriod[PaymentConstants.RenewalInvoicePrefix.Length..], out var paidRenewalId))
                {
                    var renewal = await _dbContext.RentalRenewals
                        .Include(r => r.Agreement)
                        .FirstOrDefaultAsync(r => r.Id == paidRenewalId, cancellationToken);
                    if (renewal != null)
                    {
                        await ApplyRenewalAndCureAgreementAsync(renewal, invoice.Id, now, cancellationToken);
                    }
                }
                else if (invoice.Status == InvoiceStatusConstants.Paid && invoice.AgreementId.HasValue)
                {
                    await TryCureOverdueAgreementOnInvoiceSettledAsync(invoice.AgreementId.Value, now, cancellationToken, invoice);
                }
            }

            if (overpaymentAmount > 0)
            {
                payment.Metadata = JsonSerializer.Serialize(new
                {
                    overpaymentAmount,
                    requiresReconciliation = true,
                    note = "Overpayment detected; excess amount queued for refund."
                });

                _dbContext.Refunds.Add(new Refund
                {
                    PaymentId = payment.Id,
                    AgreementId = invoice?.AgreementId,
                    Amount = overpaymentAmount,
                    Currency = payment.Currency ?? PaymentConstants.CurrencyVnd,
                    Provider = providerName,
                    IdempotencyKey = $"REFUND-OVERPAY-{payment.Id}",
                    Reason = $"Overpayment refund ({overpaymentAmount:N0} VND excess over invoice balance).",
                    Status = RefundStatusConstants.Pending,
                    CreatedAt = now,
                    UpdatedAt = now
                });
            }

            var otherPendingPayments = await _dbContext.Payments
                .Where(p => p.TargetInvoiceId == payment.TargetInvoiceId && p.Id != payment.Id && p.Status == PaymentConstants.StatusPending)
                .ToListAsync(cancellationToken);
            foreach (var opp in otherPendingPayments)
            {
                opp.Status = PaymentConstants.StatusCancelled;
                opp.FailureReason = "Superseded by completed transaction.";
                opp.UpdatedAt = now;
            }

            RentalAgreement? createdAgreement = null;
            if (reservation != null && reservation.Status != ReservationStatusConstants.Confirmed)
            {
                reservation.Status = ReservationStatusConstants.Confirmed;
                reservation.ConfirmedAt = now;
                reservation.UpdatedAt = now;

                var redemptions = await _dbContext.PromotionRedemptions
                    .Where(pr => pr.ReservationId == reservation.Id && pr.Status == PromotionRedemptionStatusConstants.Reserved)
                    .ToListAsync(cancellationToken);
                foreach (var red in redemptions)
                    red.Status = PromotionRedemptionStatusConstants.Applied;

                createdAgreement = await _dbContext.RentalAgreements
                    .FirstOrDefaultAsync(a => a.ReservationId == reservation.Id, cancellationToken);

                if (createdAgreement == null)
                {
                    var policyVersionId = await _dbContext.PolicyVersions
                        .Where(p => p.PolicyType == "rental_terms")
                        .OrderByDescending(p => p.ValidFrom)
                        .Select(p => p.Id)
                        .FirstOrDefaultAsync(cancellationToken);
                    if (policyVersionId <= 0)
                    {
                        policyVersionId = await _dbContext.PolicyVersions
                            .OrderByDescending(p => p.ValidFrom)
                            .Select(p => p.Id)
                            .FirstOrDefaultAsync(cancellationToken);
                    }
                    if (policyVersionId <= 0) policyVersionId = 1;

                    createdAgreement = new RentalAgreement
                    {
                        AgreementNo = $"AGR-HCM-{now:yyyyMMdd}-{reservation.Id:D4}",
                        ReservationId = reservation.Id,
                        CustomerId = reservation.CustomerId,
                        FacilityId = reservation.FacilityId,
                        PolicyVersionId = policyVersionId,
                        StartDate = reservation.StartDate,
                        EndDate = reservation.EndDate,
                        MonthlyRateSnapshot = reservation.MonthlyRateSnapshot,
                        DepositSnapshot = reservation.DepositSnapshot,
                        DepositBalance = reservation.DepositSnapshot,
                        Status = RentalAgreementStatusConstants.Draft,
                        CreatedAt = now,
                        UpdatedAt = now
                    };
                    _dbContext.RentalAgreements.Add(createdAgreement);
                    await _dbContext.SaveChangesAsync(cancellationToken);

                    if (invoice != null) invoice.AgreementId = createdAgreement.Id;
                }
            }

            await RecordIntegrationEventAsync(integrationSource, externalEventId, "payment_settled", invoice?.Id ?? 0, payment.Amount, IntegrationEventStatus.Processed, cancellationToken, save: false);

            await PersistConfirmedNotificationsAsync(payment, invoice, reservation, now, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);

            if (transaction != null) await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation(PaymentLogMessages.PaymentCompleted,
                payment.Id, payment.TargetInvoiceId, reservation?.ReservationCode ?? "N/A");

            await DispatchRealtimeAndEmailSuccessAsync(payment, invoice, reservation, customer, createdAgreement, cancellationToken);

            var action = overpaymentAmount > 0
                ? "overpayment_refund_created"
                : (transferAction ?? "confirmed_full");

            return new SePayWebhookResultDto
            {
                Processed = true,
                Action = action,
                InvoiceId = invoice?.Id,
                ReservationId = reservation?.Id,
                PaymentId = payment.Id
            };
        }
        catch (DbUpdateException ex)
        {
            if (transaction != null) await transaction.RollbackAsync(cancellationToken);
            _dbContext.ChangeTracker.Clear();
            var dupProvider = string.IsNullOrWhiteSpace(payment.Provider)
                ? PaymentConstants.ProviderSePay
                : payment.Provider;
            if (await IsDuplicateEventAsync(externalEventId, transactionNo, cancellationToken, dupProvider))
            {
                return new SePayWebhookResultDto
                {
                    Processed = true,
                    Action = "duplicate_ignored",
                    InvoiceId = invoice?.Id,
                    ReservationId = reservation?.Id,
                    PaymentId = payment.Id
                };
            }

            _logger.LogError(ex, PaymentLogMessages.PaymentCompletionError, payment.Id, ex.Message);
            throw;
        }
        catch (Exception ex)
        {
            if (transaction != null) await transaction.RollbackAsync(cancellationToken);
            _logger.LogError(ex, PaymentLogMessages.PaymentCompletionError, payment.Id, ex.Message);
            throw;
        }
        finally
        {
            if (transaction != null) await transaction.DisposeAsync();
        }
    }

    private async Task<bool> IsDuplicateEventAsync(
        string externalEventId,
        string transactionRef,
        CancellationToken ct,
        string provider = PaymentConstants.ProviderSePay)
    {
        var isPayOs = string.Equals(provider, PaymentConstants.ProviderPayOs, StringComparison.OrdinalIgnoreCase);
        if (await _dbContext.IntegrationEvents.AsNoTracking().AnyAsync(e =>
                (isPayOs
                    ? e.Source == PayOsConstants.IntegrationSource
                    : (e.Source == "sepay" || e.Source == "sepay_renewal")) &&
                e.ExternalEventId == externalEventId &&
                e.Status == "processed", ct))
        {
            return true;
        }

        return await _dbContext.Payments.AsNoTracking().AnyAsync(p =>
            p.Provider == provider &&
            p.ProviderTransactionId == transactionRef &&
            p.Status == PaymentConstants.StatusSucceeded, ct);
    }

    private async Task RecordIntegrationEventAsync(
        string source,
        string externalEventId,
        string eventType,
        long invoiceId,
        decimal amount,
        IntegrationEventStatus status,
        CancellationToken ct,
        bool save = true)
    {
        var exists = await _dbContext.IntegrationEvents.AnyAsync(e => e.Source == source && e.ExternalEventId == externalEventId, ct);
        if (exists) return;

        var now = DateTimeOffset.UtcNow;
        _dbContext.IntegrationEvents.Add(new IntegrationEvent
        {
            Source = source,
            ExternalEventId = externalEventId,
            EventType = eventType,
            Payload = JsonSerializer.Serialize(new { invoiceId, amount }),
            Status = status.ToDbValue(),
            ReceivedAt = now,
            ProcessedAt = now
        });

        if (save) await _dbContext.SaveChangesAsync(ct);
    }

    private async Task PersistConfirmedNotificationsAsync(
        Payment payment,
        Invoice? invoice,
        Reservation? reservation,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (reservation == null) return;

        var custUserExists = await _dbContext.Users.AsNoTracking().AnyAsync(u => u.Id == reservation.CustomerId, ct);
        if (custUserExists)
        {
            _dbContext.Notifications.Add(new Notification
            {
                UserId = reservation.CustomerId,
                Channel = NotificationChannel.InApp.ToDbValue(),
                TemplateCode = "reservation_confirmed",
                Subject = $"Reservation {reservation.ReservationCode} confirmed",
                Payload = JsonSerializer.Serialize(new { reservationId = reservation.Id, reservationCode = reservation.ReservationCode, paymentId = payment.Id, invoiceId = invoice?.Id }),
                Status = NotificationStatus.Sent.ToDbValue(),
                ScheduledAt = now,
                SentAt = now,
                Attempts = 1,
                DeduplicationKey = $"rsv-conf-cust-{reservation.Id}-{payment.Id}",
                CreatedAt = now
            });
        }

        var assignedStaffIds = await _dbContext.StaffFacilityAssignments
            .AsNoTracking()
            .Where(a => a.FacilityId == reservation.FacilityId && a.StartsAt <= now && (a.EndsAt == null || a.EndsAt > now))
            .Select(a => a.EmployeeId)
            .Distinct()
            .ToListAsync(ct);

        foreach (var staffId in assignedStaffIds)
        {
            _dbContext.Notifications.Add(new Notification
            {
                UserId = staffId,
                Channel = NotificationChannel.InApp.ToDbValue(),
                TemplateCode = "staff_new_confirmed_reservation",
                Subject = $"New confirmed booking {reservation.ReservationCode}",
                Payload = JsonSerializer.Serialize(new { reservationId = reservation.Id, reservationCode = reservation.ReservationCode, facilityId = reservation.FacilityId }),
                Status = NotificationStatus.Sent.ToDbValue(),
                ScheduledAt = now,
                SentAt = now,
                Attempts = 1,
                DeduplicationKey = $"rsv-conf-staff-{reservation.Id}-{staffId}",
                CreatedAt = now
            });
        }
    }

    private async Task DispatchRealtimeAndEmailSuccessAsync(
        Payment payment,
        Invoice? invoice,
        Reservation? reservation,
        CustomerProfile? customer,
        RentalAgreement? agreement,
        CancellationToken cancellationToken)
    {
        if (_realtimeNotifier != null)
        {
            var qrToken = reservation != null
                ? _qrTokenService?.IssueToken(QrTokenPurposeConstants.CheckIn, reservation.Id, agreement?.Id, reservation.CustomerId, reservation.FacilityId, TimeSpan.FromDays(Math.Max(1, _rentalSettings.CheckInQrTtlDays)))
                : null;

            await _realtimeNotifier.SendPaymentSucceededAsync(payment.CustomerId, new
            {
                paymentId = payment.Id,
                invoiceId = payment.TargetInvoiceId,
                reservationId = reservation?.Id,
                amount = payment.Amount,
                status = payment.Status,
                checkInQrToken = qrToken
            });

            if (reservation != null)
            {
                await _realtimeNotifier.SendReservationConfirmedAsync(reservation.CustomerId, reservation.FacilityId, new
                {
                    reservationId = reservation.Id,
                    reservationCode = reservation.ReservationCode,
                    facilityId = reservation.FacilityId,
                    status = reservation.Status,
                    checkInQrToken = qrToken
                });
            }
        }

        if (reservation != null)
        {
            var facilityName = reservation.Facility?.Name ?? string.Empty;
            var unitTypeName = reservation.UnitType?.Name ?? string.Empty;
            var amountDisplay = _notificationSettings.FormatCurrency(payment.Amount);
            var startDateDisplay = _notificationSettings.FormatDate(reservation.StartDate);

            await DispatchUserNotificationOrFallbackAsync(
                reservation.CustomerId,
                NotificationTemplateCodes.PaymentConfirmed,
                _notificationSettings.NotifyOnPaymentEvents,
                new Dictionary<string, string?>
                {
                    ["ReservationCode"] = reservation.ReservationCode,
                    ["FacilityName"] = facilityName,
                    ["UnitTypeName"] = unitTypeName,
                    ["Amount"] = amountDisplay,
                    ["StartDate"] = startDateDisplay
                },
                new { reservationId = reservation.Id, paymentId = payment.Id, facilityId = reservation.FacilityId },
                $"pay-confirmed-{payment.Id}",
                "Payment confirmed",
                $"Reservation {reservation.ReservationCode} has been confirmed.",
                cancellationToken);

            if (_notificationService != null && _notificationSettings.NotifyFacilityOnPaidReservation)
            {
                var customerName = customer?.FullName ?? StaffConstants.DefaultCustomerName;
                await _notificationService.DispatchToFacilityRolesAsync(
                    new NotificationDispatchRequest(
                        TemplateCode: NotificationTemplateCodes.FacilityReservationPaid,
                        Tokens: new Dictionary<string, string?>
                        {
                            ["ReservationCode"] = reservation.ReservationCode,
                            ["CustomerName"] = customerName,
                            ["FacilityName"] = facilityName,
                            ["UnitTypeName"] = unitTypeName,
                            ["Amount"] = amountDisplay,
                            ["StartDate"] = startDateDisplay
                        },
                        Data: new { reservationId = reservation.Id, paymentId = payment.Id, facilityId = reservation.FacilityId },
                        DeduplicationKeyPrefix: $"fac-rsv-paid-{reservation.Id}"),
                    reservation.FacilityId,
                    _notificationSettings.FacilityOperationsRoles,
                    cancellationToken);
            }
        }

        var customerEmail = customer?.User?.Email;
        if (reservation != null && !string.IsNullOrWhiteSpace(customerEmail))
        {
            try
            {
                var customerName = customer?.FullName ?? "Valued Customer";
                var subject = $"[{_brandingSettings.BrandName}] Reservation Confirmed - Code: {reservation.ReservationCode}";
                var body = $@"
                    <h3>Dear {customerName},</h3>
                    <p>Thank you for completing your payment for your storage unit reservation!</p>
                    <ul>
                        <li><strong>Reservation Code:</strong> {reservation.ReservationCode}</li>
                        <li><strong>Facility:</strong> {reservation.Facility?.Name}</li>
                        <li><strong>Address:</strong> {reservation.Facility?.AddressLine}</li>
                        <li><strong>Unit Type:</strong> {reservation.UnitType?.Name}</li>
                        <li><strong>Paid Amount:</strong> {payment.Amount:N0} VND</li>
                        <li><strong>Start Date:</strong> {reservation.StartDate:yyyy-MM-dd}</li>
                    </ul>
                    <p><strong>Check-In Instructions:</strong> Please present your national ID/Passport and your Reservation Code on your mobile app when visiting our facility for handover as per BR-RSV-04.</p>
                    <p>Best regards,<br/>{_brandingSettings.SupportTeamName}</p>";

                await _emailService.SendEmailAsync(customerEmail, subject, body, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, PaymentLogMessages.ConfirmationEmailFailed, customerEmail);
            }
        }
    }

    private async Task NotifyPartialPaymentAsync(Invoice invoice, Payment payment, CancellationToken ct)
    {
        var remaining = Math.Max(0m, invoice.TotalAmount - invoice.PaidAmount);
        if (_realtimeNotifier != null)
        {
            await _realtimeNotifier.SendPaymentPartialReceivedAsync(invoice.CustomerId, new
            {
                paymentId = payment.Id,
                invoiceId = invoice.Id,
                reservationId = invoice.ReservationId,
                paidAmount = invoice.PaidAmount,
                totalAmount = invoice.TotalAmount,
                remainingAmount = remaining
            });
        }

        await DispatchUserNotificationOrFallbackAsync(
            invoice.CustomerId,
            NotificationTemplateCodes.PaymentPartialReceived,
            _notificationSettings.NotifyOnPaymentEvents,
            new Dictionary<string, string?>
            {
                ["InvoiceNo"] = invoice.InvoiceNo,
                ["PaidAmount"] = _notificationSettings.FormatCurrency(payment.Amount),
                ["RemainingAmount"] = _notificationSettings.FormatCurrency(remaining)
            },
            new { paymentId = payment.Id, invoiceId = invoice.Id },
            $"pay-partial-{payment.Id}",
            "Partial payment received",
            $"Received {payment.Amount:N0} VND. Remaining balance: {remaining:N0} VND.",
            ct);
    }

    private async Task NotifyLatePaymentAsync(Payment payment, CustomerProfile? customer, Reservation? reservation, CancellationToken ct)
    {
        await DispatchUserNotificationOrFallbackAsync(
            payment.CustomerId,
            NotificationTemplateCodes.PaymentLateReconciliation,
            _notificationSettings.NotifyOnPaymentEvents,
            new Dictionary<string, string?>
            {
                ["Amount"] = _notificationSettings.FormatCurrency(payment.Amount),
                ["ReservationCode"] = reservation?.ReservationCode ?? payment.TargetInvoice?.InvoiceNo ?? payment.Id.ToString()
            },
            new { paymentId = payment.Id, reservationId = reservation?.Id, requiresReconciliation = true },
            $"pay-late-{payment.Id}",
            "Late payment queued for reconciliation",
            $"Payment of {payment.Amount:N0} VND was received after reservation hold expiry and queued for staff/manager reconciliation.",
            ct);

        var userEmail = customer?.User?.Email;
        if (reservation != null && !string.IsNullOrWhiteSpace(userEmail))
        {
            try
            {
                var customerName = customer?.FullName ?? "Valued Customer";
                var subject = $"[{_brandingSettings.BrandName}] Payment Recorded for Reservation {reservation.ReservationCode} (Action Required)";
                var body = $@"
                    <h3>Dear {customerName},</h3>
                    <p>We have successfully received your payment of <strong>{payment.Amount:N0} VND</strong> via {payment.Provider}.</p>
                    <p>However, the temporary hold period for reservation <strong>{reservation.ReservationCode}</strong> had expired before the transaction was confirmed, and the unit was released back to inventory per BR-RSV-01.</p>
                    <p>Our Customer Support team will reach out to you within 24 business hours to reassign an equivalent available storage unit or provide a full 100% refund.</p>
                    <p>Best regards,<br/>{_brandingSettings.SupportTeamName}</p>";

                await _emailService.SendEmailAsync(userEmail, subject, body, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, PaymentLogMessages.LatePaymentEmailFailed, userEmail);
            }
        }
    }

    private async Task DispatchUserNotificationOrFallbackAsync(
        long userId,
        string templateCode,
        bool settingEnabled,
        IReadOnlyDictionary<string, string?> tokens,
        object? data,
        string deduplicationKeyPrefix,
        string fallbackSubject,
        string fallbackBody,
        CancellationToken ct)
    {
        if (userId <= 0) return;

        if (_notificationService != null)
        {
            if (!settingEnabled) return;
            await _notificationService.DispatchToUsersAsync(
                new NotificationDispatchRequest(templateCode, tokens, data, deduplicationKeyPrefix),
                [userId],
                ct);
            return;
        }

        if (_realtimeNotifier != null)
        {
            await _realtimeNotifier.SendNotificationToUserAsync(userId, fallbackSubject, fallbackBody, data);
        }
    }

    private static string ResolveExternalEventId(SePayWebhookPayload payload) =>
        payload.Id > 0
            ? payload.Id.ToString(CultureInfo.InvariantCulture)
            : (!string.IsNullOrWhiteSpace(payload.ReferenceCode)
                ? payload.ReferenceCode.Trim()
                : $"{payload.TransactionDate}:{payload.TransferAmount}:{payload.Content.GetHashCode()}");

    private static SePayWebhookResultDto Unmatched() => new() { Processed = false, Action = "unmatched_ignored" };

    private static bool NeedsReconciliation(string? metadata)
    {
        if (string.IsNullOrWhiteSpace(metadata)) return false;
        try
        {
            using var document = JsonDocument.Parse(metadata);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object &&
                ((root.TryGetProperty("requiresReconciliation", out var review) && review.ValueKind == JsonValueKind.True) ||
                 (root.TryGetProperty("isLatePayment", out var late) && late.ValueKind == JsonValueKind.True));
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
