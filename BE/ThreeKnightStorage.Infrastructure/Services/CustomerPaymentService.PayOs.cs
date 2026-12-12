using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Contracts.Customer.Payments;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Enums;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;

namespace ThreeKnightStorage.Infrastructure.Services;

public partial class CustomerPaymentService
{
    private static readonly IReadOnlyDictionary<string, string> BankBinNames = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["970422"] = "MBBank",
        ["970436"] = "Vietcombank",
        ["970415"] = "VietinBank",
        ["970418"] = "BIDV",
        ["970407"] = "Techcombank",
        ["970416"] = "ACB",
        ["970432"] = "VPBank",
        ["970423"] = "TPBank",
        ["970403"] = "Sacombank",
        ["970437"] = "HDBank",
        ["970441"] = "VIB",
        ["970448"] = "OCB",
        ["970405"] = "Agribank",
        ["970426"] = "MSB",
        ["970443"] = "SHB",
        ["970454"] = "BVBank"
    };

    private bool ShouldUsePayOs(string? requestedMethod)
    {
        if (string.Equals(requestedMethod, PaymentConstants.MethodPayOs, StringComparison.OrdinalIgnoreCase))
            return true;

        if (string.Equals(requestedMethod, "sepay", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(requestedMethod, "sepay_vietqr", StringComparison.OrdinalIgnoreCase))
            return false;

        return string.Equals(_paymentSettings.DefaultProvider, PaymentConstants.ProviderPayOs, StringComparison.OrdinalIgnoreCase) &&
               _payOsConfig.IsConfigured &&
               _payOsGateway != null;
    }

    private async Task<CheckoutResponse> CreatePayOsCheckoutAsync(
        long customerId,
        Invoice invoice,
        Reservation? reservation,
        decimal amountToPay,
        int expiresInSeconds,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (!_payOsConfig.IsConfigured || _payOsGateway == null)
            throw AppException.FromError(PaymentErrors.PayOsNotConfigured);

        var payment = await _dbContext.Payments
            .FirstOrDefaultAsync(p => p.CustomerId == customerId
                                   && p.TargetInvoiceId == invoice.Id
                                   && p.Status == PaymentConstants.StatusPending
                                   && p.Provider == PaymentConstants.ProviderPayOs, cancellationToken);

        if (payment != null &&
            payment.Amount == amountToPay &&
            TryReadPayOsMetadata(payment.Metadata, out var cached) &&
            !string.IsNullOrWhiteSpace(cached.QrCode) &&
            !string.IsNullOrWhiteSpace(cached.CheckoutUrl))
        {
            return BuildPayOsCheckoutResponse(
                payment.Id,
                reservation?.Id ?? 0,
                invoice.Id,
                invoice.InvoiceNo,
                amountToPay,
                expiresInSeconds,
                cached);
        }

        if (payment != null &&
            TryReadPayOsMetadata(payment.Metadata, out var staleMeta) &&
            staleMeta.OrderCode > 0)
        {
            await _payOsGateway.CancelPaymentLinkAsync(staleMeta.OrderCode, "Amount updated", cancellationToken);
        }

        if (payment == null)
        {
            payment = new Payment
            {
                CustomerId = customerId,
                TargetInvoiceId = invoice.Id,
                TargetInvoice = invoice,
                Amount = amountToPay,
                Currency = PaymentConstants.CurrencyVnd,
                Method = PaymentConstants.MethodPayOs,
                Provider = PaymentConstants.ProviderPayOs,
                IdempotencyKey = Guid.NewGuid().ToString("N"),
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
            payment.Amount = amountToPay;
            payment.Method = PaymentConstants.MethodPayOs;
            payment.UpdatedAt = now;
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        var orderCode = GeneratePayOsOrderCode(payment.Id);
        var prefix = !string.IsNullOrWhiteSpace(_payOsConfig.InvoicePrefix)
            ? _payOsConfig.InvoicePrefix.Trim()
            : PayOsConstants.DefaultInvoicePrefix;
        var description = BuildPayOsDescription(prefix, invoice.Id);

        var returnUrl = AppendQueryParam(_payOsConfig.ReturnUrl, "paymentId", payment.Id.ToString(CultureInfo.InvariantCulture));
        var cancelUrl = AppendQueryParam(
            AppendQueryParam(_payOsConfig.CancelUrl, "paymentId", payment.Id.ToString(CultureInfo.InvariantCulture)),
            "cancel",
            "true");

        var integerAmount = Math.Max(1L, (long)Math.Round(amountToPay, 0, MidpointRounding.AwayFromZero));
        long? expiredAt = expiresInSeconds >= 60
            ? now.AddSeconds(expiresInSeconds).ToUnixTimeSeconds()
            : null;

        var customer = await _dbContext.CustomerProfiles
            .AsNoTracking()
            .Include(c => c.User)
            .FirstOrDefaultAsync(c => c.UserId == customerId, cancellationToken);

        var linkResult = await _payOsGateway.CreatePaymentLinkAsync(
            new PayOsCreatePaymentRequest(
                OrderCode: orderCode,
                Amount: integerAmount,
                Description: description,
                ReturnUrl: returnUrl,
                CancelUrl: cancelUrl,
                ExpiredAt: expiredAt,
                BuyerName: customer?.FullName,
                BuyerEmail: customer?.User?.Email,
                BuyerPhone: customer?.User?.PhoneNumber),
            cancellationToken);

        var meta = new PayOsMetadata(
            OrderCode: linkResult.OrderCode,
            PaymentLinkId: linkResult.PaymentLinkId,
            CheckoutUrl: linkResult.CheckoutUrl,
            QrCode: linkResult.QrCode,
            Bin: linkResult.Bin,
            AccountNumber: linkResult.AccountNumber,
            AccountName: linkResult.AccountName,
            Description: linkResult.Description);

        payment.Metadata = JsonSerializer.Serialize(meta);
        payment.UpdatedAt = DateTimeOffset.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);

        return BuildPayOsCheckoutResponse(
            payment.Id,
            reservation?.Id ?? 0,
            invoice.Id,
            invoice.InvoiceNo,
            amountToPay,
            expiresInSeconds,
            meta);
    }

    public async Task<PayOsWebhookResultDto> ProcessPayOsWebhookAsync(
        JsonElement payload,
        CancellationToken cancellationToken = default)
    {
        if (!_payOsConfig.IsConfigured || _payOsGateway == null)
            throw AppException.FromError(PaymentErrors.PayOsNotConfigured);

        if (payload.ValueKind != JsonValueKind.Object ||
            !payload.TryGetProperty("data", out var dataEl) ||
            dataEl.ValueKind != JsonValueKind.Object)
        {
            return new PayOsWebhookResultDto { Processed = false, Action = "unmatched_ignored" };
        }

        var signature = dataEl.ValueKind == JsonValueKind.Object && payload.TryGetProperty("signature", out var sigEl) && sigEl.ValueKind == JsonValueKind.String
            ? sigEl.GetString() ?? string.Empty
            : string.Empty;

        if (!_payOsGateway.VerifyWebhookSignature(dataEl, signature))
        {
            return new PayOsWebhookResultDto { Processed = false, Action = "invalid_signature" };
        }

        var rootCode = GetJsonString(payload, "code");
        var dataCode = GetJsonString(dataEl, "code");
        var success = !payload.TryGetProperty("success", out var successEl) || successEl.ValueKind != JsonValueKind.False;
        var orderCode = GetJsonInt64(dataEl, "orderCode");

        if (!success ||
            !string.Equals(rootCode, PayOsConstants.SuccessCode, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrEmpty(dataCode) && !string.Equals(dataCode, PayOsConstants.SuccessCode, StringComparison.OrdinalIgnoreCase)) ||
            orderCode <= 0)
        {
            return new PayOsWebhookResultDto
            {
                Processed = false,
                Action = "ignored_non_success",
                OrderCode = orderCode > 0 ? orderCode : null
            };
        }

        var amount = GetJsonDecimal(dataEl, "amount");
        var reference = GetJsonString(dataEl, "reference");
        var paymentLinkId = GetJsonString(dataEl, "paymentLinkId");
        var transactionRef = !string.IsNullOrWhiteSpace(reference)
            ? reference.Trim()
            : (!string.IsNullOrWhiteSpace(paymentLinkId) ? paymentLinkId.Trim() : $"PAYOS-{orderCode}");
        var externalEventId = $"payos-{orderCode}-{transactionRef}";

        var payment = await FindPayOsPaymentByOrderCodeAsync(orderCode, cancellationToken);
        if (payment == null)
        {
            _logger.LogInformation("PayOS webhook orderCode {OrderCode} did not match any local payment (test ping or unknown order).", orderCode);
            return new PayOsWebhookResultDto
            {
                Processed = false,
                Action = "unmatched_ignored",
                OrderCode = orderCode
            };
        }

        var result = await SettlePayOsAmountAsync(payment, amount, transactionRef, externalEventId, cancellationToken);
        return new PayOsWebhookResultDto
        {
            Processed = result.Processed,
            Action = result.Action,
            InvoiceId = result.InvoiceId,
            ReservationId = result.ReservationId,
            PaymentId = result.PaymentId,
            OrderCode = orderCode
        };
    }

    private async Task<bool> TrySyncPayOsPendingPaymentAsync(long paymentId, CancellationToken cancellationToken)
    {
        if (_payOsGateway == null || !_payOsConfig.IsConfigured) return false;

        var payment = await _dbContext.Payments
            .Include(p => p.TargetInvoice)
                .ThenInclude(i => i.Reservation)
                    .ThenInclude(r => r!.Facility)
            .Include(p => p.TargetInvoice)
                .ThenInclude(i => i.Reservation)
                    .ThenInclude(r => r!.UnitType)
            .Include(p => p.Customer)
                .ThenInclude(c => c.User)
            .FirstOrDefaultAsync(p => p.Id == paymentId, cancellationToken);

        if (payment == null ||
            payment.Status != PaymentConstants.StatusPending ||
            !TryReadPayOsMetadata(payment.Metadata, out var meta) ||
            meta.OrderCode <= 0)
        {
            return false;
        }

        var info = await _payOsGateway.GetPaymentLinkInfoAsync(meta.OrderCode, cancellationToken);
        if (info == null) return false;

        if (!string.Equals(info.Status, PayOsConstants.StatusPaid, StringComparison.OrdinalIgnoreCase) &&
            info.AmountPaid <= 0)
        {
            return false;
        }

        var tx = info.Transactions.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t.Reference));
        var transactionRef = tx?.Reference ?? (!string.IsNullOrWhiteSpace(info.PaymentLinkId) ? info.PaymentLinkId : $"PAYOS-{info.OrderCode}");
        var externalEventId = $"payos-{info.OrderCode}-{transactionRef}";
        var paidAmount = info.AmountPaid > 0 ? (decimal)info.AmountPaid : (decimal)info.Amount;

        if (paidAmount <= 0) return false;

        var settled = await SettlePayOsAmountAsync(payment, paidAmount, transactionRef, externalEventId, cancellationToken);
        return settled.Processed;
    }

    private async Task<SePayWebhookResultDto> SettlePayOsAmountAsync(
        Payment payment,
        decimal amount,
        string transactionRef,
        string externalEventId,
        CancellationToken cancellationToken)
    {
        if (await IsDuplicateEventAsync(externalEventId, transactionRef, cancellationToken, PaymentConstants.ProviderPayOs))
        {
            return new SePayWebhookResultDto
            {
                Processed = true,
                Action = "duplicate_ignored",
                InvoiceId = payment.TargetInvoiceId,
                ReservationId = payment.TargetInvoice?.ReservationId,
                PaymentId = payment.Id
            };
        }

        var invoice = payment.TargetInvoice ?? await LoadInvoiceGraphAsync(i => i.Id == payment.TargetInvoiceId, cancellationToken);
        if (invoice == null)
            return Unmatched();

        payment.TargetInvoice = invoice;
        payment.Customer ??= invoice.Customer;

        if (invoice.Status == InvoiceStatusConstants.Paid)
        {
            await RecordIntegrationEventAsync(PayOsConstants.IntegrationSource, externalEventId, "payos", invoice.Id, amount, IntegrationEventStatus.Ignored, cancellationToken);
            return new SePayWebhookResultDto
            {
                Processed = true,
                Action = "duplicate_ignored",
                InvoiceId = invoice.Id,
                ReservationId = invoice.ReservationId,
                PaymentId = payment.Id
            };
        }

        var remainingBalance = Math.Max(0m, invoice.TotalAmount - invoice.PaidAmount);
        var requiresReconciliation = invoice.Status == InvoiceStatusConstants.Voided ||
            invoice.Reservation?.Status is ReservationStatusConstants.Cancelled or ReservationStatusConstants.Expired;

        if (!requiresReconciliation && amount > 0 && amount < remainingBalance)
        {
            return await RecordPartialPaymentAsync(
                invoice,
                amount,
                PaymentConstants.MethodPayOs,
                PaymentConstants.ProviderPayOs,
                transactionRef,
                externalEventId,
                cancellationToken);
        }

        payment.Amount = amount > 0 ? amount : payment.Amount;
        payment.ProviderTransactionId = transactionRef;
        payment.UpdatedAt = DateTimeOffset.UtcNow;

        return await CompletePaymentWithResultAsync(payment, transactionRef, externalEventId, cancellationToken);
    }

    private async Task<SePayWebhookResultDto> RecordPartialPaymentAsync(
        Invoice invoice,
        decimal receivedAmount,
        string method,
        string provider,
        string transactionRef,
        string externalEventId,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var remainingBalance = Math.Max(0m, invoice.TotalAmount - invoice.PaidAmount);
        var integrationSource = ResolveIntegrationSource(provider);

        _logger.LogWarning(PaymentLogMessages.PartialPayment, receivedAmount, remainingBalance, invoice.Id);

        IDbContextTransaction? partialTx = _dbContext.Database.IsSqlServer()
            ? await _dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;
        try
        {
            var partialPayment = new Payment
            {
                CustomerId = invoice.CustomerId,
                TargetInvoiceId = invoice.Id,
                TargetInvoice = invoice,
                Customer = invoice.Customer,
                Amount = receivedAmount,
                Currency = PaymentConstants.CurrencyVnd,
                Method = method,
                Provider = provider,
                ProviderTransactionId = transactionRef,
                IdempotencyKey = $"{provider.ToUpperInvariant()}-{externalEventId}-{Guid.NewGuid():N}",
                Status = PaymentConstants.StatusSucceeded,
                PaidAt = now,
                Metadata = "{\"note\": \"Partial payment received - reservation status kept pending until fully paid.\"}",
                CreatedAt = now,
                UpdatedAt = now
            };

            _dbContext.Payments.Add(partialPayment);
            await _dbContext.SaveChangesAsync(cancellationToken);

            _dbContext.PaymentAllocations.Add(new PaymentAllocation
            {
                PaymentId = partialPayment.Id,
                InvoiceId = invoice.Id,
                AllocatedAmount = receivedAmount,
                AllocatedAt = now
            });

            invoice.PaidAmount += receivedAmount;
            invoice.Status = InvoiceStatusConstants.PartiallyPaid;
            invoice.UpdatedAt = now;

            await RecordIntegrationEventAsync(integrationSource, externalEventId, "partial_payment", invoice.Id, receivedAmount, IntegrationEventStatus.Processed, cancellationToken, save: false);
            await _dbContext.SaveChangesAsync(cancellationToken);

            if (partialTx != null) await partialTx.CommitAsync(cancellationToken);

            await NotifyPartialPaymentAsync(invoice, partialPayment, cancellationToken);

            return new SePayWebhookResultDto
            {
                Processed = true,
                Action = "partial_recorded",
                InvoiceId = invoice.Id,
                ReservationId = invoice.ReservationId,
                PaymentId = partialPayment.Id
            };
        }
        catch (DbUpdateException)
        {
            if (partialTx != null) await partialTx.RollbackAsync(cancellationToken);
            _dbContext.ChangeTracker.Clear();
            if (await IsDuplicateEventAsync(externalEventId, transactionRef, cancellationToken, provider))
            {
                return new SePayWebhookResultDto { Processed = true, Action = "duplicate_ignored", InvoiceId = invoice.Id, ReservationId = invoice.ReservationId };
            }
            throw;
        }
        catch
        {
            if (partialTx != null) await partialTx.RollbackAsync(cancellationToken);
            throw;
        }
        finally
        {
            if (partialTx != null) await partialTx.DisposeAsync();
        }
    }

    private async Task<Payment?> FindPayOsPaymentByOrderCodeAsync(long orderCode, CancellationToken cancellationToken)
    {
        var orderCodeText = orderCode.ToString(CultureInfo.InvariantCulture);
        var candidates = await _dbContext.Payments
            .Include(p => p.TargetInvoice)
                .ThenInclude(i => i.Reservation)
                    .ThenInclude(r => r!.Facility)
            .Include(p => p.TargetInvoice)
                .ThenInclude(i => i.Reservation)
                    .ThenInclude(r => r!.UnitType)
            .Include(p => p.Customer)
                .ThenInclude(c => c.User)
            .Where(p => p.Provider == PaymentConstants.ProviderPayOs && p.Metadata.Contains(orderCodeText))
            .OrderByDescending(p => p.Id)
            .ToListAsync(cancellationToken);

        return candidates.FirstOrDefault(p => TryReadPayOsMetadata(p.Metadata, out var meta) && meta.OrderCode == orderCode);
    }

    private CheckoutResponse BuildPayOsCheckoutResponse(
        long paymentId,
        long reservationId,
        long invoiceId,
        string invoiceNo,
        decimal amount,
        int expiresInSeconds,
        PayOsMetadata meta)
    {
        var bankLabel = BankBinNames.TryGetValue(meta.Bin ?? string.Empty, out var name)
            ? name
            : (meta.Bin ?? string.Empty);

        var qrImageUrl = BuildVietQrImgFallback(meta.Bin, meta.AccountNumber, meta.AccountName, amount, meta.Description);

        return new CheckoutResponse
        {
            PaymentId = paymentId,
            ReservationId = reservationId,
            InvoiceId = invoiceId,
            InvoiceNo = invoiceNo,
            Amount = amount,
            Currency = PaymentConstants.CurrencyVnd,
            Provider = PaymentConstants.ProviderPayOs,
            PaymentMethod = PaymentConstants.MethodPayOs,
            ExpiresInSeconds = expiresInSeconds,
            CheckoutUrl = meta.CheckoutUrl,
            QrCode = meta.QrCode,
            OrderCode = meta.OrderCode,
            PaymentLinkId = meta.PaymentLinkId,
            VietQr = new VietQrPaymentInfo
            {
                BankCode = bankLabel,
                AccountNo = meta.AccountNumber ?? string.Empty,
                AccountName = meta.AccountName ?? string.Empty,
                Amount = amount,
                TransferContent = meta.Description ?? string.Empty,
                QrImageUrl = qrImageUrl
            }
        };
    }

    private string BuildVietQrImgFallback(string? bin, string? accountNumber, string? accountName, decimal amount, string? description)
    {
        if (string.IsNullOrWhiteSpace(bin) || string.IsNullOrWhiteSpace(accountNumber))
            return string.Empty;

        var baseUrl = string.IsNullOrWhiteSpace(_payOsConfig.QrImageBaseUrl)
            ? PayOsConstants.DefaultQrImageBaseUrl
            : _payOsConfig.QrImageBaseUrl.TrimEnd('/');
        var template = string.IsNullOrWhiteSpace(_payOsConfig.QrImageTemplate)
            ? PayOsConstants.DefaultQrImageTemplate
            : _payOsConfig.QrImageTemplate.Trim();

        var url = $"{baseUrl}/{Uri.EscapeDataString(bin)}-{Uri.EscapeDataString(accountNumber)}-{Uri.EscapeDataString(template)}.png?amount={((long)amount).ToString(CultureInfo.InvariantCulture)}";
        if (!string.IsNullOrWhiteSpace(description))
            url += $"&addInfo={Uri.EscapeDataString(description)}";
        if (!string.IsNullOrWhiteSpace(accountName))
            url += $"&accountName={Uri.EscapeDataString(accountName)}";
        return url;
    }

    private static string ResolveIntegrationSource(string? provider) =>
        string.Equals(provider, PaymentConstants.ProviderPayOs, StringComparison.OrdinalIgnoreCase)
            ? PayOsConstants.IntegrationSource
            : "sepay";

    private static long GeneratePayOsOrderCode(long paymentId)
    {
        var msPart = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() % 10_000_000_000L;
        return msPart * 10000L + (Math.Abs(paymentId) % 10000L);
    }

    private static string BuildPayOsDescription(string prefix, long invoiceId)
    {
        var desc = $"{prefix}{invoiceId}";
        return desc.Length <= 25 ? desc : desc[..25];
    }

    private static string AppendQueryParam(string baseUrl, string key, string value)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
            return baseUrl;
        var sep = baseUrl.Contains('?', StringComparison.Ordinal) ? "&" : "?";
        return $"{baseUrl}{sep}{Uri.EscapeDataString(key)}={Uri.EscapeDataString(value)}";
    }

    private static bool TryReadPayOsMetadata(string? metadata, out PayOsMetadata result)
    {
        result = default!;
        if (string.IsNullOrWhiteSpace(metadata)) return false;
        try
        {
            var parsed = JsonSerializer.Deserialize<PayOsMetadata>(metadata);
            if (parsed == null || parsed.OrderCode <= 0) return false;
            result = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string GetJsonString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString() ?? string.Empty
            : string.Empty;

    private static long GetJsonInt64(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var el)) return 0;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var val)) return val;
        if (el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(), CultureInfo.InvariantCulture, out var parsed)) return parsed;
        return 0;
    }

    private static decimal GetJsonDecimal(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var el)) return 0m;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out var val)) return val;
        if (el.ValueKind == JsonValueKind.String && decimal.TryParse(el.GetString(), CultureInfo.InvariantCulture, out var parsed)) return parsed;
        return 0m;
    }

    private sealed record PayOsMetadata(
        long OrderCode,
        string? PaymentLinkId,
        string? CheckoutUrl,
        string? QrCode,
        string? Bin,
        string? AccountNumber,
        string? AccountName,
        string? Description);
}
