namespace ThreeKnightStorage.Domain.Constants;

public static class PaymentConstants
{
    public const string CurrencyVnd = "VND";

    public const string MethodBankTransfer = "bank_transfer";
    public const string MethodPayOs = "payos";
    public const string MethodCreditCard = "credit_card";
    public const string MethodCash = "cash";

    public const string ProviderSePay = "SePay";
    public const string ProviderPayOs = "PayOS";
    public const string ProviderVnPay = "VNPay";
    public const string ProviderManual = "manual";

    public const string RefundMoveOutPrefix = "REF-MOVEOUT-";
    public const string RenewalCheckoutPrefix = "RNW";
    public const string RenewalInvoicePrefix = "RNW-";

    public const string StatusPending = "pending";
    public const string StatusSucceeded = "succeeded";
    public const string StatusFailed = "failed";
    public const string StatusCancelled = "cancelled";
    public const string StatusExpired = "expired";
    public const string StatusPartiallyRefunded = "partially_refunded";
    public const string StatusRefunded = "refunded";
}

public static class SePayConstants
{
    public const string DefaultInvoicePrefix = "DH";
    public const string TransferTypeIn = "in";
    public const string TransferTypeOut = "out";
    public const string DefaultBankCode = "MBBank";
    public const string DefaultTemplate = "qronly";
    public const string DefaultBaseUrl = "https://vietqr.app/img";
}

public static class PayOsConstants
{
    public const string DefaultBaseUrl = "https://api-merchant.payos.vn";
    public const string DefaultInvoicePrefix = "DH";
    public const string DefaultQrImageBaseUrl = "https://img.vietqr.io/image";
    public const string DefaultQrImageTemplate = "vietqr_pro";
    public const int MaxDescriptionLength = 25;
    public const string SuccessCode = "00";
    public const string StatusPending = "PENDING";
    public const string StatusPaid = "PAID";
    public const string StatusCancelled = "CANCELLED";
    public const string StatusExpired = "EXPIRED";
    public const string IntegrationSource = "payos";
}

