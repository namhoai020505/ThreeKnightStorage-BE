using System.Text.Json;

namespace ThreeKnightStorage.Application.Interfaces;

public sealed record PayOsCreatePaymentRequest(
    long OrderCode,
    long Amount,
    string Description,
    string ReturnUrl,
    string CancelUrl,
    long? ExpiredAt = null,
    string? BuyerName = null,
    string? BuyerEmail = null,
    string? BuyerPhone = null);

public sealed record PayOsCreatePaymentResult(
    long OrderCode,
    string PaymentLinkId,
    string CheckoutUrl,
    string QrCode,
    string Bin,
    string AccountNumber,
    string AccountName,
    long Amount,
    string Description,
    string Status);

public sealed record PayOsTransactionInfo(
    string Reference,
    long Amount,
    string AccountNumber,
    string Description,
    string TransactionDateTime);

public sealed record PayOsPaymentLinkInfo(
    long OrderCode,
    string PaymentLinkId,
    long Amount,
    long AmountPaid,
    long AmountRemaining,
    string Status,
    IReadOnlyList<PayOsTransactionInfo> Transactions);

public interface IPayOsGateway
{
    Task<PayOsCreatePaymentResult> CreatePaymentLinkAsync(
        PayOsCreatePaymentRequest request,
        CancellationToken cancellationToken = default);

    Task<PayOsPaymentLinkInfo?> GetPaymentLinkInfoAsync(
        long orderCode,
        CancellationToken cancellationToken = default);

    Task CancelPaymentLinkAsync(
        long orderCode,
        string? cancellationReason = null,
        CancellationToken cancellationToken = default);

    bool VerifyWebhookSignature(JsonElement dataElement, string signature);

    string ComputePaymentRequestSignature(
        long amount,
        string cancelUrl,
        string description,
        long orderCode,
        string returnUrl);
}
