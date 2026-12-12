using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Settings;

public class PaymentSettings
{
    public const string SectionName = "PaymentSettings";

    public string DefaultProvider { get; set; } = "SePay";
    public VietQrConfig VietQr { get; set; } = new();
    public SePayConfig SePay { get; set; } = new();
    public PayOsConfig PayOs { get; set; } = new();
}

public class SePayConfig
{
    public string ApiKey { get; set; } = string.Empty;
    public string InvoicePrefix { get; set; } = "DH";
}

public class VietQrConfig
{
    public string BaseUrl { get; set; } = "https://vietqr.app/img";
    public string BankCode { get; set; } = string.Empty;
    public string AccountNo { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string Template { get; set; } = "qronly";
    public bool ShowInfo { get; set; } = false;
}

public class PayOsConfig
{
    public string ClientId { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string ChecksumKey { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = PayOsConstants.DefaultBaseUrl;
    public string ReturnUrl { get; set; } = "http://localhost:5174/checkout";
    public string CancelUrl { get; set; } = "http://localhost:5174/checkout";
    public string InvoicePrefix { get; set; } = PayOsConstants.DefaultInvoicePrefix;
    public string QrImageBaseUrl { get; set; } = PayOsConstants.DefaultQrImageBaseUrl;
    public string QrImageTemplate { get; set; } = PayOsConstants.DefaultQrImageTemplate;
    public int MaxDescriptionLength { get; set; } = PayOsConstants.MaxDescriptionLength;

    public bool IsConfigured =>
        IsRealSetting(ClientId) &&
        IsRealSetting(ApiKey) &&
        IsRealSetting(ChecksumKey);

    private static bool IsRealSetting(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        !value.StartsWith("__SET_", StringComparison.OrdinalIgnoreCase) &&
        !value.Contains("CHANGE_ME", StringComparison.OrdinalIgnoreCase);
}
