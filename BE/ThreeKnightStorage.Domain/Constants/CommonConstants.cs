namespace ThreeKnightStorage.Domain.Constants;

public static class FacilityStatusConstants
{
    public const string Draft = "draft";
    public const string Active = "active";
    public const string Inactive = "inactive";
    public const string Maintenance = "maintenance";
    public const string SuspendedNewBookings = "suspended_new_bookings";
    public const string TemporarilyClosed = "temporarily_closed";
    public const string Closed = "closed";
}

public static class AuthConstants
{
    public const string BearerTokenType = "Bearer";
    public const int DefaultAccessTokenMinutes = 60;
    public const int DefaultRefreshTokenDays = 7;
    public const int DefaultRememberMeRefreshTokenDays = 30;
    public const string TokenUseClaimType = "token_use";
    public const string AccessTokenUseClaimValue = "access";
    public const string RefreshTokenUseClaimValue = "refresh";
    public const string SecurityStampClaimType = "sec_stamp";
    public const string RememberMeClaimType = "rem";
    public const string RefreshAudienceSuffix = ":refresh";
    public const string RevokedRefreshCacheKeyPrefix = "AUTH_RT_REVOKED:";
}

public static class DbSequenceConstants
{
    public const string ReservationCodeSeqQuery = "SELECT NEXT VALUE FOR core.reservation_code_seq";
    public const string InvoiceNoSeqQuery = "SELECT NEXT VALUE FOR core.invoice_no_seq";
}

public static class ReservationDisplayStatusConstants
{
    public const string Confirmed = "Confirmed";
    public const string Expired = "Expired";
    public const string Cancelled = "Cancelled";
    public const string PendingPayment = "Pending Payment";
}

public static class DefaultMessageConstants
{
    public const string CheckInInstructions = "Please present your national ID/Passport and your reservation code upon check-in at the facility.";
    public const string DefaultCancellationReason = "Cancelled by customer";
}

public static class TimezoneConstants
{
    public const string DefaultVietnam = "Asia/Ho_Chi_Minh";
    public const string WindowsVietnam = "SE Asia Standard Time";
    public const int VietnamUtcOffsetHours = 7;
}

public static class FeeRuleTypeConstants
{
    public const string LateFee = "late_fee";
    public const string DamageFee = "damage_fee";
    public const string LostKeyFee = "lost_key_fee";
    public const string MaintenanceFee = "maintenance_fee";
    public const string Booking = "booking";
    public const string BookingFee = "booking_fee";
    public const string Tax = "tax";
    public const string VatTax = "vat_tax";
    public const string TransferProcessingFee = "transfer_processing_fee";
    public const string CleaningFee = "cleaning_fee";
    public const string Other = "other";
}

public static class SecurityConstants
{
    public const int MinSigningKeyLength = 32;
    public const string PinProtectionKeyEnvVar = "PIN_PROTECTION_KEY";
    public const string PlaceholderSecretValue = "__SET_VIA_ENVIRONMENT_OR_SECRETS__";
    public const string DefaultFallbackIpAddress = "127.0.0.1";
    public const int AuthRsaKeySizeBits = 2048;
    public const int DefaultAuthPayloadMaxAgeSeconds = 300;
    public const string EncryptedPasswordPrefix = "enc:v1:";
    public const string EncryptedPasswordV2Prefix = "enc:v2:";
    public const string AuthPublicKeyAlgorithm = "RSA-OAEP-256";
    public const string AuthPublicKeyV2Algorithm = "ECDH-P256-AES-256-GCM";
    public const string AuthHkdfInfoV2 = "threeknight.auth.v2";
    public const int IdentityNumberVisibleSuffixLength = 4;
}

public static class PaginationConstants
{
    public const int DefaultPageNumber = 1;
    public const int DefaultPageSize = 20;
    public const int MinPageSize = 1;
    public const int MaxPageSize = 100;
}

public static class BillingConstants
{
    public const decimal DaysPerBillingMonth = 30m;
}

public static class InfrastructureConstants
{
    public const string DefaultWebRootFolder = "wwwroot";
    public const string NotificationHubPath = "/hubs/notifications";
    public const string SwaggerEndpointPath = "/swagger/v1/swagger.json";
    public const string DefaultSwaggerDocumentName = "v1";
    public const string DefaultApiTitle = "Three Knight Storage API";
    public const string DefaultApiDescription = "Three Knight Storage Backend API (Clean Architecture)";
    public const string DefaultApiVersionLabel = "Three Knight Storage API v1";
}

public static class AccessPointStatusConstants
{
    public const string Active = "active";
    public const string Inactive = "inactive";
}
