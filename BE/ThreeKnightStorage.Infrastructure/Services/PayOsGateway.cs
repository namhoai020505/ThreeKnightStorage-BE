using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;

namespace ThreeKnightStorage.Infrastructure.Services;

public sealed class PayOsGateway : IPayOsGateway
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _httpClient;
    private readonly PayOsConfig _config;
    private readonly ILogger<PayOsGateway> _logger;

    public PayOsGateway(
        HttpClient httpClient,
        IOptions<PaymentSettings> paymentOptions,
        ILogger<PayOsGateway> logger)
    {
        _httpClient = httpClient;
        _config = paymentOptions.Value.PayOs;
        _logger = logger;
    }

    public async Task<PayOsCreatePaymentResult> CreatePaymentLinkAsync(
        PayOsCreatePaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_config.IsConfigured)
            throw AppException.FromError(PaymentErrors.PayOsNotConfigured);

        var description = NormalizeDescription(request.Description);
        var signature = ComputePaymentRequestSignature(
            request.Amount,
            request.CancelUrl,
            description,
            request.OrderCode,
            request.ReturnUrl);

        var body = new PayOsCreateApiBody(
            OrderCode: request.OrderCode,
            Amount: request.Amount,
            Description: description,
            ReturnUrl: request.ReturnUrl,
            CancelUrl: request.CancelUrl,
            Signature: signature,
            ExpiredAt: request.ExpiredAt,
            BuyerName: string.IsNullOrWhiteSpace(request.BuyerName) ? null : request.BuyerName.Trim(),
            BuyerEmail: string.IsNullOrWhiteSpace(request.BuyerEmail) ? null : request.BuyerEmail.Trim(),
            BuyerPhone: string.IsNullOrWhiteSpace(request.BuyerPhone) ? null : request.BuyerPhone.Trim());

        var endpoint = $"{ResolveBaseUrl()}/v2/payment-requests";
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(body, options: JsonOptions)
        };
        AddAuthHeaders(httpRequest);

        using var response = await _httpClient.SendAsync(httpRequest, cancellationToken);
        var rawBody = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("PayOS create payment link HTTP {StatusCode}: {Body}", (int)response.StatusCode, rawBody);
            throw AppException.FromError(PaymentErrors.PayOsGatewayFailed);
        }

        using var doc = JsonDocument.Parse(rawBody);
        var root = doc.RootElement;
        var code = GetString(root, "code");
        var desc = GetString(root, "desc");
        if (!string.Equals(code, PayOsConstants.SuccessCode, StringComparison.OrdinalIgnoreCase) ||
            !root.TryGetProperty("data", out var data) ||
            data.ValueKind != JsonValueKind.Object)
        {
            _logger.LogWarning("PayOS create payment link failed. Code={Code}, Desc={Desc}, Raw={Raw}", code, desc, rawBody);
            throw AppException.FromError(PaymentErrors.PayOsGatewayFailed);
        }

        return new PayOsCreatePaymentResult(
            OrderCode: GetInt64(data, "orderCode", request.OrderCode),
            PaymentLinkId: GetString(data, "paymentLinkId"),
            CheckoutUrl: GetString(data, "checkoutUrl"),
            QrCode: GetString(data, "qrCode"),
            Bin: GetString(data, "bin"),
            AccountNumber: GetString(data, "accountNumber"),
            AccountName: GetString(data, "accountName"),
            Amount: GetInt64(data, "amount", request.Amount),
            Description: GetString(data, "description", description),
            Status: GetString(data, "status", PayOsConstants.StatusPending));
    }

    public async Task<PayOsPaymentLinkInfo?> GetPaymentLinkInfoAsync(
        long orderCode,
        CancellationToken cancellationToken = default)
    {
        if (!_config.IsConfigured || orderCode <= 0)
            return null;

        var endpoint = $"{ResolveBaseUrl()}/v2/payment-requests/{orderCode.ToString(CultureInfo.InvariantCulture)}";
        using var httpRequest = new HttpRequestMessage(HttpMethod.Get, endpoint);
        AddAuthHeaders(httpRequest);

        try
        {
            using var response = await _httpClient.SendAsync(httpRequest, cancellationToken);
            var rawBody = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogDebug("PayOS get payment link {OrderCode} returned HTTP {StatusCode}", orderCode, (int)response.StatusCode);
                return null;
            }

            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            if (!string.Equals(GetString(root, "code"), PayOsConstants.SuccessCode, StringComparison.OrdinalIgnoreCase) ||
                !root.TryGetProperty("data", out var data) ||
                data.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var transactions = new List<PayOsTransactionInfo>();
            if (data.TryGetProperty("transactions", out var txArray) && txArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var tx in txArray.EnumerateArray())
                {
                    if (tx.ValueKind != JsonValueKind.Object) continue;
                    transactions.Add(new PayOsTransactionInfo(
                        Reference: GetString(tx, "reference"),
                        Amount: GetInt64(tx, "amount", 0),
                        AccountNumber: GetString(tx, "accountNumber"),
                        Description: GetString(tx, "description"),
                        TransactionDateTime: GetString(tx, "transactionDateTime")));
                }
            }

            return new PayOsPaymentLinkInfo(
                OrderCode: GetInt64(data, "orderCode", orderCode),
                PaymentLinkId: GetString(data, "id", GetString(data, "paymentLinkId")),
                Amount: GetInt64(data, "amount", 0),
                AmountPaid: GetInt64(data, "amountPaid", 0),
                AmountRemaining: GetInt64(data, "amountRemaining", 0),
                Status: GetString(data, "status"),
                Transactions: transactions);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _logger.LogWarning(ex, "Failed to query PayOS payment link {OrderCode}", orderCode);
            return null;
        }
    }

    public async Task CancelPaymentLinkAsync(
        long orderCode,
        string? cancellationReason = null,
        CancellationToken cancellationToken = default)
    {
        if (!_config.IsConfigured || orderCode <= 0)
            return;

        var endpoint = $"{ResolveBaseUrl()}/v2/payment-requests/{orderCode.ToString(CultureInfo.InvariantCulture)}/cancel";
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(new { cancellationReason = cancellationReason ?? "Cancelled by customer" }, options: JsonOptions)
        };
        AddAuthHeaders(httpRequest);

        try
        {
            using var response = await _httpClient.SendAsync(httpRequest, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogDebug("PayOS cancel link {OrderCode} returned HTTP {StatusCode}", orderCode, (int)response.StatusCode);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "Failed to cancel PayOS payment link {OrderCode}", orderCode);
        }
    }

    public string ComputePaymentRequestSignature(
        long amount,
        string cancelUrl,
        string description,
        long orderCode,
        string returnUrl)
    {
        var dataStr = string.Create(
            CultureInfo.InvariantCulture,
            $"amount={amount}&cancelUrl={cancelUrl}&description={description}&orderCode={orderCode}&returnUrl={returnUrl}");
        return ComputeHmacSha256Hex(dataStr, _config.ChecksumKey.Trim());
    }

    public bool VerifyWebhookSignature(JsonElement dataElement, string signature)
    {
        if (!_config.IsConfigured ||
            dataElement.ValueKind != JsonValueKind.Object ||
            string.IsNullOrWhiteSpace(signature))
        {
            return false;
        }

        var sortedProps = dataElement.EnumerateObject()
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => $"{p.Name}={FormatSignatureValue(p.Value)}");

        var queryString = string.Join("&", sortedProps);
        var expectedHex = ComputeHmacSha256Hex(queryString, _config.ChecksumKey.Trim());
        var actualHex = signature.Trim().ToLowerInvariant();

        var expectedBytes = Encoding.UTF8.GetBytes(expectedHex);
        var actualBytes = Encoding.UTF8.GetBytes(actualHex);

        return actualBytes.Length == expectedBytes.Length &&
               CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes);
    }

    private void AddAuthHeaders(HttpRequestMessage request)
    {
        request.Headers.Add("x-client-id", _config.ClientId.Trim());
        request.Headers.Add("x-api-key", _config.ApiKey.Trim());
    }

    private string ResolveBaseUrl() =>
        string.IsNullOrWhiteSpace(_config.BaseUrl)
            ? PayOsConstants.DefaultBaseUrl
            : _config.BaseUrl.Trim().TrimEnd('/');

    private string NormalizeDescription(string description)
    {
        var maxLen = Math.Max(1, _config.MaxDescriptionLength > 0 ? _config.MaxDescriptionLength : PayOsConstants.MaxDescriptionLength);
        var trimmed = string.IsNullOrWhiteSpace(description) ? "Thanh toan" : description.Trim();
        return trimmed.Length <= maxLen ? trimmed : trimmed[..maxLen];
    }

    private static string ComputeHmacSha256Hex(string data, string secretKey)
    {
        var keyBytes = Encoding.UTF8.GetBytes(secretKey);
        var dataBytes = Encoding.UTF8.GetBytes(data);
        using var hmac = new HMACSHA256(keyBytes);
        var hash = hmac.ComputeHash(dataBytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string FormatSignatureValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => string.Empty,
        JsonValueKind.String => value.GetString() ?? string.Empty,
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Array => JsonSerializer.Serialize(
            value.EnumerateArray().Select(NormalizeElementForJson).ToList()),
        JsonValueKind.Object => JsonSerializer.Serialize(
            value.EnumerateObject()
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .ToDictionary(p => p.Name, p => NormalizeElementForJson(p.Value))),
        _ => value.GetRawText()
    };

    private static object? NormalizeElementForJson(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.TryGetInt64(out var l) ? l : element.GetDecimal(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Array => element.EnumerateArray().Select(NormalizeElementForJson).ToList(),
        JsonValueKind.Object => element.EnumerateObject()
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .ToDictionary(p => p.Name, p => NormalizeElementForJson(p.Value)),
        _ => element.GetRawText()
    };

    private static string GetString(JsonElement obj, string prop, string fallback = "") =>
        obj.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.String
            ? val.GetString() ?? fallback
            : fallback;

    private static long GetInt64(JsonElement obj, string prop, long fallback)
    {
        if (!obj.TryGetProperty(prop, out var val)) return fallback;
        if (val.ValueKind == JsonValueKind.Number && val.TryGetInt64(out var num)) return num;
        if (val.ValueKind == JsonValueKind.String && long.TryParse(val.GetString(), CultureInfo.InvariantCulture, out var parsed)) return parsed;
        return fallback;
    }

    private sealed record PayOsCreateApiBody(
        [property: JsonPropertyName("orderCode")] long OrderCode,
        [property: JsonPropertyName("amount")] long Amount,
        [property: JsonPropertyName("description")] string Description,
        [property: JsonPropertyName("returnUrl")] string ReturnUrl,
        [property: JsonPropertyName("cancelUrl")] string CancelUrl,
        [property: JsonPropertyName("signature")] string Signature,
        [property: JsonPropertyName("expiredAt")] long? ExpiredAt = null,
        [property: JsonPropertyName("buyerName")] string? BuyerName = null,
        [property: JsonPropertyName("buyerEmail")] string? BuyerEmail = null,
        [property: JsonPropertyName("buyerPhone")] string? BuyerPhone = null);
}
