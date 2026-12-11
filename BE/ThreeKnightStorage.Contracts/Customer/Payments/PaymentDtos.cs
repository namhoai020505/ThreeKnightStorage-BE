using System.ComponentModel.DataAnnotations;

namespace ThreeKnightStorage.Contracts.Customer.Payments;

public class CreateCheckoutRequest
{
    /// <summary>Reservation being paid for during the initial booking flow.</summary>
    public long? ReservationId { get; set; }

    /// <summary>
    /// Existing customer invoice to pay, for example a damage, cleaning or
    /// overdue-charge invoice. Exactly one payment target must be supplied.
    /// </summary>
    public long? InvoiceId { get; set; }

    /// <summary>Pending rental renewal to pay with a dynamically configured VietQR.</summary>
    public long? RenewalId { get; set; }

    /// <summary>
    /// Payment method: "bank_transfer", "sepay_vietqr", or "payos".
    /// </summary>
    public string PaymentMethod { get; set; } = "bank_transfer";
}

public class CheckoutResponse
{
    public long PaymentId { get; set; }
    public long ReservationId { get; set; }
    public long InvoiceId { get; set; }
    public string InvoiceNo { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "VND";
    public string Provider { get; set; } = "SePay";
    public string PaymentMethod { get; set; } = "bank_transfer";
    public int ExpiresInSeconds { get; set; }

    /// <summary>PayOS hosted checkout URL when Provider is PayOS.</summary>
    public string? CheckoutUrl { get; set; }

    /// <summary>Raw EMVCo VietQR payload string returned by PayOS.</summary>
    public string? QrCode { get; set; }

    /// <summary>Unique numeric PayOS orderCode.</summary>
    public long? OrderCode { get; set; }

    /// <summary>PayOS paymentLinkId.</summary>
    public string? PaymentLinkId { get; set; }

    /// <summary>
    /// Dynamic VietQR payment details processed via SePay or PayOS.
    /// </summary>
    public VietQrPaymentInfo? VietQr { get; set; }
}

public class VietQrPaymentInfo
{
    public string BankCode { get; set; } = string.Empty;
    public string AccountNo { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string TransferContent { get; set; } = string.Empty;
    public string QrImageUrl { get; set; } = string.Empty;
}

public class SePayWebhookPayload
{
    [System.Text.Json.Serialization.JsonPropertyName("id")]
    public long Id { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("gateway")]
    public string Gateway { get; set; } = string.Empty;

    [System.Text.Json.Serialization.JsonPropertyName("transactionDate")]
    public string TransactionDate { get; set; } = string.Empty;

    [System.Text.Json.Serialization.JsonPropertyName("accountNumber")]
    public string AccountNumber { get; set; } = string.Empty;

    [System.Text.Json.Serialization.JsonPropertyName("code")]
    public string? Code { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("content")]
    public string Content { get; set; } = string.Empty;

    [System.Text.Json.Serialization.JsonPropertyName("description")]
    public string? Description { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("transferType")]
    public string TransferType { get; set; } = string.Empty;

    [System.Text.Json.Serialization.JsonPropertyName("transfer_type")]
    public string? TransferTypeSnakeCase
    {
        set { if (!string.IsNullOrEmpty(value) && string.IsNullOrEmpty(TransferType)) TransferType = value; }
    }

    [System.Text.Json.Serialization.JsonPropertyName("transferAmount")]
    public decimal TransferAmount { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("transfer_amount")]
    public decimal? TransferAmountSnakeCase
    {
        set { if (value.HasValue && TransferAmount == 0) TransferAmount = value.Value; }
    }

    [System.Text.Json.Serialization.JsonPropertyName("accumulated")]
    public decimal Accumulated { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("referenceCode")]
    public string? ReferenceCode { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("reference_code")]
    public string? ReferenceCodeSnakeCase
    {
        set { if (!string.IsNullOrEmpty(value) && string.IsNullOrEmpty(ReferenceCode)) ReferenceCode = value; }
    }

    [System.Text.Json.Serialization.JsonPropertyName("subAccount")]
    public string? SubAccount { get; set; }
}

public class PaymentHistoryDto
{
    public bool RequiresReconciliation { get; set; }
    public bool CanCancelReservation { get; set; }
    public string? ReservationStatus { get; set; }
    public DateTimeOffset? HoldUntil { get; set; }
    public long PaymentId { get; set; }
    public long InvoiceId { get; set; }
    public string InvoiceNo { get; set; } = string.Empty;
    public long? ReservationId { get; set; }
    public string? ReservationCode { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "VND";
    public string Method { get; set; } = string.Empty;
    public string Provider { get; set; } = string.Empty;
    public string? ProviderTransactionId { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTimeOffset? PaidAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string? FailureReason { get; set; }
    public long? RenewalId { get; set; }
    public string? AgreementNo { get; set; }
}

public class UnpaidInvoiceDto
{
    public string? ReservationStatus { get; set; }
    public DateTimeOffset? HoldUntil { get; set; }
    public long InvoiceId { get; set; }
    public string InvoiceNo { get; set; } = string.Empty;
    public long? ReservationId { get; set; }
    public string? ReservationCode { get; set; }
    public string? AgreementNo { get; set; }
    public decimal AmountDue { get; set; }
    public string Currency { get; set; } = "VND";
    public string Status { get; set; } = string.Empty;
    public DateOnly DueDate { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class PaymentStatusDto
{
    public long PaymentId { get; set; }
    public long InvoiceId { get; set; }
    public string InvoiceStatus { get; set; } = string.Empty;
    public long? ReservationId { get; set; }
    public string? ReservationStatus { get; set; }
    public string PaymentStatus { get; set; } = string.Empty;
    public decimal PaidAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public bool RequiresReconciliation { get; set; }
    public string? CheckInQrToken { get; set; }
}

public class SePayWebhookResultDto
{
    public bool Processed { get; set; }
    public string Action { get; set; } = "unmatched_ignored";
    public long? InvoiceId { get; set; }
    public long? ReservationId { get; set; }
    public long? PaymentId { get; set; }
}

public class PayOsWebhookResultDto
{
    public bool Processed { get; set; }
    public string Action { get; set; } = "unmatched_ignored";
    public long? InvoiceId { get; set; }
    public long? ReservationId { get; set; }
    public long? PaymentId { get; set; }
    public long? OrderCode { get; set; }
}

public class PayOsWebhookPayload
{
    public string Code { get; set; } = "00";
    public string Desc { get; set; } = "success";
    public bool Success { get; set; } = true;
    public PayOsWebhookDataDto Data { get; set; } = new();
    public string Signature { get; set; } = string.Empty;
}

public class PayOsWebhookDataDto
{
    public long OrderCode { get; set; }
    public decimal Amount { get; set; }
    public string Description { get; set; } = string.Empty;
    public string AccountNumber { get; set; } = string.Empty;
    public string Reference { get; set; } = string.Empty;
    public string TransactionDateTime { get; set; } = string.Empty;
    public string Currency { get; set; } = "VND";
    public string PaymentLinkId { get; set; } = string.Empty;
    public string Code { get; set; } = "00";
    public string Desc { get; set; } = string.Empty;
    public string? CounterAccountBankId { get; set; }
    public string? CounterAccountBankName { get; set; }
    public string? CounterAccountName { get; set; }
    public string? CounterAccountNumber { get; set; }
    public string? VirtualAccountName { get; set; }
    public string? VirtualAccountNumber { get; set; }
}
