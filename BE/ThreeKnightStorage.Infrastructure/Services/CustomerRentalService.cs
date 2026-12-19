using ThreeKnightStorage.Infrastructure.Common;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using ThreeKnightStorage.Contracts.Customer;

using System.IdentityModel.Tokens.Jwt;

using System.Security.Claims;

using System.Text;

using System.Text.RegularExpressions;

using Microsoft.EntityFrameworkCore;

using Microsoft.Extensions.Caching.Memory;

using Microsoft.Extensions.Logging;

using Microsoft.Extensions.Options;

using Microsoft.IdentityModel.Tokens;

using ThreeKnightStorage.Application.Interfaces;

using ThreeKnightStorage.Application.Settings;

using ThreeKnightStorage.Contracts.Customer.Rentals;

using ThreeKnightStorage.Domain.Constants;

using ThreeKnightStorage.Domain.Entities;

using ThreeKnightStorage.Domain.Errors;

using ThreeKnightStorage.Domain.Exceptions;

using ThreeKnightStorage.Infrastructure.Persistence;



namespace ThreeKnightStorage.Infrastructure.Services;



public partial class CustomerRentalService : ICustomerRentalService

{

    private static readonly Regex PinFormatRegex = new(@"^\d{6}$", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions BankJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };



    private readonly ThreeKnightStorageDbContext _dbContext;

    private readonly IMemoryCache _cache;

    private readonly JwtSettings _jwtSettings;

    private readonly RentalSettings _rentalSettings;

    private readonly PaymentSettings _paymentSettings;

    private readonly ILogger<CustomerRentalService> _logger;

    private readonly IQrTokenService? _qrTokenService;

    private readonly IPricingEngine? _pricingEngine;

    private readonly IRealtimeNotifier? _realtimeNotifier;

    private readonly INotificationService? _notificationService;

    private readonly NotificationSettings _notificationSettings;

    private readonly IOtpService? _otpService;

    private readonly IEmailService? _emailService;

    private readonly OtpSettings _otpSettings;

    public CustomerRentalService(

        ThreeKnightStorageDbContext dbContext,

        IMemoryCache cache,

        IOptions<JwtSettings> jwtOptions,

        ILogger<CustomerRentalService> logger,

        IOptions<RentalSettings>? rentalOptions = null,

        IOptions<PaymentSettings>? paymentOptions = null,

        IQrTokenService? qrTokenService = null,

        IPricingEngine? pricingEngine = null,

        IRealtimeNotifier? realtimeNotifier = null,

        INotificationService? notificationService = null,

        IOptions<NotificationSettings>? notificationOptions = null,

        IOtpService? otpService = null,

        IEmailService? emailService = null,

        IOptions<OtpSettings>? otpOptions = null)

    {

        _dbContext = dbContext;

        _cache = cache;

        _jwtSettings = jwtOptions.Value;

        _rentalSettings = rentalOptions?.Value ?? new RentalSettings();

        _paymentSettings = paymentOptions?.Value ?? new PaymentSettings();

        _logger = logger;

        _qrTokenService = qrTokenService;

        _pricingEngine = pricingEngine;

        _realtimeNotifier = realtimeNotifier;

        _notificationService = notificationService;

        _notificationSettings = notificationOptions?.Value ?? new NotificationSettings();

        _otpService = otpService;

        _emailService = emailService;

        _otpSettings = otpOptions?.Value ?? new OtpSettings();

    }



    public async Task<IReadOnlyList<RentalSummaryDto>> GetMyRentalsAsync(long customerId, CancellationToken cancellationToken = default)
        => await GetMyRentalsV1Async(customerId, null, cancellationToken);

    private async Task<IReadOnlyList<RentalSummaryDto>> QueryMyRentalsAsync(long customerId, string? statusFilter, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;

        var allowedStatuses = ParseRentalStatusFilter(statusFilter);
        var agreements = await _dbContext.RentalAgreements
            .AsNoTracking()
            .Where(r => r.CustomerId == customerId &&
                        (allowedStatuses == null || allowedStatuses.Contains(r.Status)))

            .Include(r => r.Facility)

            .Include(r => r.UnitAllocations)

                .ThenInclude(a => a.StorageUnit)

                    .ThenInclude(u => u.UnitType)

            .Include(r => r.Invoices)
                .ThenInclude(i => i.InvoiceLines)
            .Include(r => r.Inspections)
                .ThenInclude(i => i.InspectionItems)

            .OrderByDescending(r => r.StartDate)

            .ToListAsync(cancellationToken);



        var reservationIds = agreements.Where(r => r.ReservationId > 0).Select(r => r.ReservationId).Distinct().ToList();

        var reservationsMap = reservationIds.Count > 0

            ? await _dbContext.Reservations.AsNoTracking()

                .Where(res => reservationIds.Contains(res.Id))

                .Include(res => res.UnitAllocation).ThenInclude(ua => ua!.StorageUnit).ThenInclude(u => u.UnitType)

                .Include(res => res.UnitType)

                .ToDictionaryAsync(res => res.Id, cancellationToken)

            : new Dictionary<long, Reservation>();



        var result = agreements.Select(r =>

        {

            var reservation = r.ReservationId > 0 && reservationsMap.TryGetValue(r.ReservationId, out var resVal) ? resVal : null;

            var alloc = r.UnitAllocations.FirstOrDefault(a => a.Status == AllocationStatusConstants.Active)
                     ?? r.UnitAllocations.OrderByDescending(a => a.Id).FirstOrDefault()
                     ?? reservation?.UnitAllocation;

            var unit = alloc?.StorageUnit;

            var unitType = unit?.UnitType ?? reservation?.UnitType;



            var facilityTz = TimeZoneHelper.ResolveTimeZone(r.Facility?.Timezone, _rentalSettings.DefaultTimezone);
            var localToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, facilityTz).DateTime);

            var hasOverdueDebt = r.Invoices.Any(i => IsOverdueRentalDebt(i, localToday.AddDays(-1)))
                                 || string.Equals(r.Status, RentalAgreementStatusConstants.Overdue, StringComparison.OrdinalIgnoreCase);

            var daysUntilExpiry = Math.Max(0, r.EndDate.DayNumber - localToday.DayNumber);
            var isExpiringSoon = string.Equals(r.Status, RentalAgreementStatusConstants.ExpiringSoon, StringComparison.OrdinalIgnoreCase)
                                 || (daysUntilExpiry <= 7 && (r.Status == RentalAgreementStatusConstants.Active || r.Status == "extended"));



            var dimensions = unitType != null

                ? $"{unitType.WidthM:F1}m x {unitType.LengthM:F1}m x {unitType.HeightM:F1}m"

                : string.Empty;



            var penaltyInvoice = r.Invoices?
                .Where(i => (i.Status == InvoiceStatusConstants.Open || i.Status == InvoiceStatusConstants.Overdue) &&
                            (i.InvoiceNo.StartsWith("INV-PEN-", StringComparison.OrdinalIgnoreCase) ||
                             i.InvoiceLines.Any(l => string.Equals(l.LineType, "damage", StringComparison.OrdinalIgnoreCase) ||
                                                     string.Equals(l.LineType, "penalty", StringComparison.OrdinalIgnoreCase))))
                .OrderByDescending(i => i.Id)
                .FirstOrDefault();

            var penaltyAmount = penaltyInvoice != null ? Math.Max(0m, penaltyInvoice.TotalAmount - penaltyInvoice.PaidAmount) : 0m;
            var latestInspection = r.Inspections?
                .OrderByDescending(i => i.CreatedAt)
                .FirstOrDefault();

            return new RentalSummaryDto
            {
                AgreementId = r.Id,
                AgreementNo = r.AgreementNo,
                FacilityId = r.FacilityId,
                FacilityName = r.Facility?.Name ?? string.Empty,
                FacilityAddress = r.Facility?.AddressLine ?? string.Empty,
                FacilityCity = r.Facility?.City ?? string.Empty,
                StorageUnitId = unit?.Id ?? 0,
                UnitCode = unit?.UnitCode ?? string.Empty,
                FloorLabel = unit?.FloorLabel,
                ZoneLabel = unit?.ZoneLabel,
                UnitTypeName = unitType?.Name ?? string.Empty,
                Dimensions = dimensions,
                AreaM2 = unitType?.AreaM2,
                VolumeM3 = unitType?.VolumeM3,
                StartDate = r.StartDate,
                EndDate = r.EndDate,
                ActualEndDate = r.ActualEndDate,
                MonthlyRate = r.MonthlyRateSnapshot,
                DepositBalance = r.DepositBalance,
                Status = r.Status,
                CheckedInAt = r.CheckedInAt,
                HasOverdueDebt = hasOverdueDebt,
                DaysUntilExpiry = daysUntilExpiry,
                IsExpiringSoon = isExpiringSoon,
                ImageUrl = !string.IsNullOrWhiteSpace(unit?.Notes) && System.Text.RegularExpressions.Regex.Match(unit.Notes, @"\[IMG:([^\]]+)\]").Success
                    ? System.Text.RegularExpressions.Regex.Match(unit.Notes, @"\[IMG:([^\]]+)\]").Groups[1].Value.Trim()
                    : null,
                PenaltyInvoiceId = penaltyInvoice?.Id,
                PenaltyInvoiceNo = penaltyInvoice?.InvoiceNo,
                PenaltyAmount = penaltyAmount,
                LatestInspectionSummary = latestInspection?.Summary
            };

        }).ToList();



        _logger.LogInformation(RentalLogMessages.RentalsRetrieved, customerId, result.Count);

        return result;

    }



    public async Task<AccessCredentialDto> GetAccessCredentialsAsync(long customerId, long agreementId, CancellationToken cancellationToken = default)

    {

        var agreement = await _dbContext.RentalAgreements

            .Include(a => a.Facility)

            .Include(a => a.UnitAllocations.Where(ua => ua.Status == AllocationStatusConstants.Active))

                .ThenInclude(ua => ua.StorageUnit)

            .Include(a => a.AccessCredentials)

            .Include(a => a.Invoices)

            .FirstOrDefaultAsync(a => a.Id == agreementId && a.CustomerId == customerId, cancellationToken);



        if (agreement is null)

        {

            throw AppException.FromError(RentalErrors.AgreementNotFound);

        }



        // BR-RSV-04: Must have checked in before receiving credentials

        if (agreement.CheckedInAt == null)

        {

            throw AppException.FromError(RentalErrors.AgreementNotCheckedIn);

        }



        var now = DateTimeOffset.UtcNow;
        var tzCred = TimeZoneHelper.ResolveTimeZone(agreement.Facility?.Timezone, _rentalSettings.DefaultTimezone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, tzCred).DateTime);



        // Check Facility Business Hours (OpeningTime and ClosingTime) if enforced

        if (_rentalSettings.EnforceOperatingHours &&

            agreement.Facility?.OpeningTime != null &&

            agreement.Facility?.ClosingTime != null)

        {

            var tz = TimeZoneHelper.ResolveTimeZone(agreement.Facility?.Timezone, _rentalSettings.DefaultTimezone);
            var localNow = TimeZoneInfo.ConvertTime(now, tz);

            var currentTime = TimeOnly.FromTimeSpan(localNow.TimeOfDay);

            var opening = agreement.Facility!.OpeningTime.Value;

            var closing = agreement.Facility!.ClosingTime.Value;



            bool isWithinHours = opening <= closing

                ? (currentTime >= opening && currentTime <= closing)

                : (currentTime >= opening || currentTime <= closing);



            if (!isWithinHours)

            {

                _logger.LogWarning(RentalLogMessages.OutsideBusinessHours,

                    agreementId, opening, closing, currentTime);

                throw AppException.FromError(RentalErrors.OutsideBusinessHours);

            }

        }



        // BR-REN-03: access is suspended from 00:00 on the day after an unpaid invoice is due.

        var isOverdue = agreement.Invoices.Any(i => IsOverdueRentalDebt(i, today))
                        || string.Equals(agreement.Status, RentalAgreementStatusConstants.Overdue, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(agreement.Status, "defaulted", StringComparison.OrdinalIgnoreCase);



        var activeAlloc = agreement.UnitAllocations.FirstOrDefault(a => a.Status == AllocationStatusConstants.Active);

        var unitCode = activeAlloc?.StorageUnit?.UnitCode ?? string.Empty;

        var facilityName = agreement.Facility?.Name ?? string.Empty;



        var pinCred = SelectPrimaryPinCredential(agreement.AccessCredentials);
        if (pinCred != null && string.Equals(pinCred.Status, CredentialStatusConstants.Revoked, StringComparison.OrdinalIgnoreCase))
        {
            pinCred = null;
        }



        if (isOverdue)

        {

            // Suspend credential status per BR-REN-03

            if (pinCred != null && pinCred.Status != CredentialStatusConstants.Suspended)

            {

                pinCred.Status = CredentialStatusConstants.Suspended;

                await _dbContext.SaveChangesAsync(cancellationToken);

            }



            _logger.LogWarning(RentalLogMessages.AccessCredentialsRetrieved, customerId, agreementId, CredentialStatusConstants.Suspended);



            return new AccessCredentialDto
            {
                CredentialId = pinCred?.Id ?? 0,
                CredentialType = pinCred?.CredentialType ?? CredentialTypeConstants.Pin,
                DisplayHint = null,
                AgreementId = agreement.Id,
                AgreementNo = agreement.AgreementNo,
                UnitCode = unitCode,
                FacilityName = facilityName,
                Status = CredentialStatusConstants.Suspended,
                IssuedAt = pinCred?.IssuedAt ?? agreement.CreatedAt,
                ExpiresAt = pinCred?.ExpiresAt,
                KeypadPin = null,
                GateQrToken = null,
                QrExpiresInSeconds = 0,
                QrExpiresAt = null,
                SuspendedReason = RentalSuspensionReasons.OverdueDebtExceeded
            };

        }



        // Ensure PIN credential exists

        if (pinCred is null)

        {

            var defaultPin = GenerateSecureNumericPin();

            pinCred = new AccessCredential

            {

                AgreementId = agreement.Id,

                CredentialType = CredentialTypeConstants.Pin,

                SecretDigest = BCrypt.Net.BCrypt.HashPassword(defaultPin),

                DisplayHint = PinProtectionHelper.Encrypt(defaultPin),

                Status = CredentialStatusConstants.Active,

                IssuedAt = now,

                CreatedAt = now

            };

            _dbContext.AccessCredentials.Add(pinCred);

            await _dbContext.SaveChangesAsync(cancellationToken);

        }

        else if (pinCred.Status == CredentialStatusConstants.Suspended)

        {

            // Restore active status once debt is settled

            pinCred.Status = CredentialStatusConstants.Active;

            await _dbContext.SaveChangesAsync(cancellationToken);

        }



        // Generate Gate QR Token (canonical HMAC v1 token when IQrTokenService is available)
        var qrExpiresAt = now.AddSeconds(_rentalSettings.QrTtlSeconds);
        var gateQrToken = _qrTokenService != null
            ? _qrTokenService.IssueToken(
                "gate",
                agreement.ReservationId > 0 ? agreement.ReservationId : null,
                agreement.Id,
                customerId,
                agreement.FacilityId,
                TimeSpan.FromSeconds(_rentalSettings.QrTtlSeconds))
            : GenerateGateAccessJwt(agreement, activeAlloc?.StorageUnitId ?? 0, qrExpiresAt);

        var decryptedPin = PinProtectionHelper.Decrypt(pinCred.DisplayHint);
        if (string.IsNullOrEmpty(decryptedPin))
        {
            decryptedPin = GenerateSecureNumericPin();
            pinCred.SecretDigest = BCrypt.Net.BCrypt.HashPassword(decryptedPin);
            pinCred.DisplayHint = PinProtectionHelper.Encrypt(decryptedPin);
            pinCred.Status = CredentialStatusConstants.Active;
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        _logger.LogInformation(RentalLogMessages.AccessCredentialsRetrieved, customerId, agreementId, CredentialStatusConstants.Active);

        return new AccessCredentialDto
        {
            CredentialId = pinCred.Id,
            CredentialType = pinCred.CredentialType,
            DisplayHint = !string.IsNullOrEmpty(decryptedPin) && decryptedPin.Length >= 2
                ? $"PIN ****{decryptedPin[^2..]}"
                : null,
            AgreementId = agreement.Id,
            AgreementNo = agreement.AgreementNo,
            UnitCode = unitCode,
            FacilityName = facilityName,
            Status = CredentialStatusConstants.Active,
            IssuedAt = pinCred.IssuedAt,
            ExpiresAt = pinCred.ExpiresAt,
            KeypadPin = decryptedPin,
            GateQrToken = gateQrToken,
            QrExpiresInSeconds = _rentalSettings.QrTtlSeconds,
            QrExpiresAt = qrExpiresAt,
            SuspendedReason = null
        };

    }

    public async Task<SendPinSecurityOtpResponse> SendPinSecurityOtpAsync(
        long customerId,
        long agreementId,
        CancellationToken cancellationToken = default)
    {
        if (_otpService == null || _emailService == null)
        {
            throw new AppException(ThreeKnightStorage.Domain.Common.Error.Failure(
                "Rental.OtpServiceUnavailable",
                "Dịch vụ gửi mã OTP qua email hiện chưa sẵn sàng. Vui lòng thử xác minh bằng CCCD hoặc mật khẩu."));
        }

        var agreement = await _dbContext.RentalAgreements
            .Include(a => a.Invoices)
            .Include(a => a.AccessCredentials)
            .Include(a => a.Facility)
            .FirstOrDefaultAsync(a => a.Id == agreementId && a.CustomerId == customerId, cancellationToken);

        if (agreement is null)
            throw AppException.FromError(RentalErrors.AgreementNotFound);

        var now = DateTimeOffset.UtcNow;
        var tz = TimeZoneHelper.ResolveTimeZone(agreement.Facility?.Timezone, _rentalSettings.DefaultTimezone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, tz).DateTime);
        var pinCred = agreement.AccessCredentials
            .Where(c => c.CredentialType == CredentialTypeConstants.Pin && c.AuthorizedMemberId == null)
            .OrderByDescending(c => c.Status == CredentialStatusConstants.Active)
            .ThenByDescending(c => c.IssuedAt)
            .FirstOrDefault();

        var isOverdue = agreement.Invoices.Any(i => IsOverdueRentalDebt(i, today))
            || string.Equals(agreement.Status, RentalAgreementStatusConstants.Overdue, StringComparison.OrdinalIgnoreCase)
            || string.Equals(agreement.Status, "defaulted", StringComparison.OrdinalIgnoreCase)
            || string.Equals(agreement.Status, RentalAgreementStatusConstants.Terminated, StringComparison.OrdinalIgnoreCase)
            || pinCred?.Status == CredentialStatusConstants.Suspended;

        if (isOverdue)
            throw AppException.FromError(RentalErrors.AccessSuspendedDueToOverdue);

        var user = await _dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == customerId, cancellationToken);
        var profile = await _dbContext.CustomerProfiles
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == customerId, cancellationToken);

        var email = user?.Email?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new AppException(ThreeKnightStorage.Domain.Common.Error.Validation(
                "Rental.EmailUnavailable",
                "Tài khoản chưa có email để nhận mã OTP xác minh."));
        }

        if (_otpService.IsInCooldown(email, OtpConstants.Purposes.PinSecurity))
        {
            var waitSec = _otpService.GetRemainingCooldownSeconds(email, OtpConstants.Purposes.PinSecurity);
            throw AppException.FromError(AuthErrors.OtpCooldown(waitSec));
        }

        if (_otpService.HasExceededHourlyLimit(email, OtpConstants.Purposes.PinSecurity))
        {
            var waitMin = _otpService.GetRemainingHourlyWindowMinutes(email, OtpConstants.Purposes.PinSecurity);
            throw AppException.FromError(AuthErrors.OtpHourlyLimitExceeded(
                _otpSettings.GetEffectiveMaxRequestsPerHour(),
                _otpSettings.GetEffectiveRateLimitWindowMinutes(),
                waitMin));
        }

        var otpCode = _otpService.GenerateAndStoreOtp(email, OtpConstants.Purposes.PinSecurity);
        var expiryMinutes = _otpSettings.GetEffectiveExpirationMinutes();
        var cooldownSeconds = _otpSettings.GetEffectiveResendCooldownSeconds();

        try
        {
            await _emailService.SendOtpEmailAsync(
                email,
                profile?.FullName ?? email,
                otpCode,
                expiryMinutes,
                cancellationToken);
        }
        catch
        {
            _otpService.InvalidateOtp(email, OtpConstants.Purposes.PinSecurity);
            throw;
        }

        _otpService.RecordRequestThrottle(email, OtpConstants.Purposes.PinSecurity);

        return new SendPinSecurityOtpResponse(
            MaskedEmail: MaskEmailAddress(email),
            CooldownSeconds: cooldownSeconds,
            ExpirationMinutes: expiryMinutes,
            Message: $"Đã gửi mã OTP xác minh gồm 6 chữ số đến email {MaskEmailAddress(email)}.");
    }

    public async Task<RevealPinResponseDto> VerifyIdentityAndRevealPinAsync(
        long customerId,
        long agreementId,
        VerifyPinIdentityRequest request,
        CancellationToken cancellationToken = default)
    {
        var method = (request.Method ?? string.Empty).Trim().ToLowerInvariant();
        if (method is not ("email_otp" or "cccd" or "password"))
        {
            throw new AppException(ThreeKnightStorage.Domain.Common.Error.Validation(
                "Rental.InvalidVerificationMethod",
                "Phương thức xác minh không hợp lệ. Vui lòng chọn OTP Email, CCCD hoặc Mật khẩu."));
        }

        var agreement = await _dbContext.RentalAgreements
            .Include(a => a.Facility)
            .Include(a => a.UnitAllocations).ThenInclude(ua => ua.StorageUnit)
            .Include(a => a.AccessCredentials)
            .Include(a => a.Invoices)
            .FirstOrDefaultAsync(a => a.Id == agreementId && a.CustomerId == customerId, cancellationToken);

        if (agreement is null)
            throw AppException.FromError(RentalErrors.AgreementNotFound);

        var now = DateTimeOffset.UtcNow;
        var tz = TimeZoneHelper.ResolveTimeZone(agreement.Facility?.Timezone, _rentalSettings.DefaultTimezone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, tz).DateTime);

        var pinCred = agreement.AccessCredentials
            .Where(c => c.CredentialType == CredentialTypeConstants.Pin && c.AuthorizedMemberId == null)
            .OrderByDescending(c => c.Status == CredentialStatusConstants.Active)
            .ThenByDescending(c => c.IssuedAt)
            .FirstOrDefault()
            ?? agreement.AccessCredentials
                .Where(c => c.CredentialType == CredentialTypeConstants.Pin)
                .OrderByDescending(c => c.Status == CredentialStatusConstants.Active)
                .ThenByDescending(c => c.IssuedAt)
                .FirstOrDefault();

        var isOverdue = agreement.Invoices.Any(i => IsOverdueRentalDebt(i, today))
            || string.Equals(agreement.Status, RentalAgreementStatusConstants.Overdue, StringComparison.OrdinalIgnoreCase)
            || string.Equals(agreement.Status, "defaulted", StringComparison.OrdinalIgnoreCase)
            || string.Equals(agreement.Status, RentalAgreementStatusConstants.Terminated, StringComparison.OrdinalIgnoreCase)
            || pinCred?.Status == CredentialStatusConstants.Suspended;

        if (isOverdue)
            throw AppException.FromError(RentalErrors.AccessSuspendedDueToOverdue);

        var user = await _dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == customerId, cancellationToken);
        var profile = await _dbContext.CustomerProfiles
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == customerId, cancellationToken);

        if (method == "email_otp")
        {
            if (_otpService == null)
            {
                throw new AppException(ThreeKnightStorage.Domain.Common.Error.Failure(
                    "Rental.OtpServiceUnavailable",
                    "Dịch vụ OTP hiện chưa sẵn sàng."));
            }

            var email = user?.Email?.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(email))
                throw new AppException(ThreeKnightStorage.Domain.Common.Error.Validation("Rental.EmailUnavailable", "Không tìm thấy email tài khoản."));

            if (_otpService.IsLockedOut(email, OtpConstants.Purposes.PinSecurity))
            {
                var lockMin = _otpService.GetRemainingLockoutMinutes(email, OtpConstants.Purposes.PinSecurity);
                throw AppException.FromError(AuthErrors.OtpLockedOut(lockMin));
            }

            var code = (request.OtpCode ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(code) || !_otpService.VerifyOtp(email, code, OtpConstants.Purposes.PinSecurity))
            {
                _otpService.RecordFailedAttempt(email, OtpConstants.Purposes.PinSecurity);
                if (_otpService.HasExceededMaxAttempts(email, OtpConstants.Purposes.PinSecurity))
                {
                    var lockMin = _otpService.GetRemainingLockoutMinutes(email, OtpConstants.Purposes.PinSecurity);
                    throw AppException.FromError(AuthErrors.OtpLockedOut(lockMin));
                }

                var remaining = _otpService.GetRemainingAttempts(email, OtpConstants.Purposes.PinSecurity);
                throw new AppException(ThreeKnightStorage.Domain.Common.Error.Validation(
                    "Rental.InvalidPinOtp",
                    $"Mã OTP không chính xác hoặc đã hết hạn (còn {remaining} lần thử)."));
            }
        }
        else if (method == "cccd")
        {
            var inputCccd = (request.IdentityNumber ?? string.Empty).Trim();
            var registeredCccd = (profile?.IdentityNumber ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(registeredCccd))
            {
                throw new AppException(ThreeKnightStorage.Domain.Common.Error.Validation(
                    "Rental.CccdNotRegistered",
                    "Tài khoản chưa đăng ký số CCCD. Vui lòng dùng xác minh qua OTP Email hoặc cập nhật CCCD trong Hồ sơ cá nhân."));
            }

            if (!Regex.IsMatch(inputCccd, @"^\d{12}$") || !string.Equals(inputCccd, registeredCccd, StringComparison.Ordinal))
            {
                throw new AppException(ThreeKnightStorage.Domain.Common.Error.Validation(
                    "Rental.CccdMismatch",
                    "Số CCCD 12 chữ số không khớp với hồ sơ chủ hợp đồng."));
            }
        }
        else // password
        {
            var rawPassword = request.Password ?? string.Empty;
            if (string.IsNullOrWhiteSpace(rawPassword)
                || string.IsNullOrWhiteSpace(user?.PasswordHash)
                || !BCrypt.Net.BCrypt.Verify(rawPassword, user.PasswordHash))
            {
                throw new AppException(ThreeKnightStorage.Domain.Common.Error.Validation(
                    "Rental.InvalidAccountPassword",
                    "Mật khẩu tài khoản không chính xác. Nếu bạn đăng nhập bằng Google, hãy chọn xác minh qua OTP Email hoặc CCCD."));
            }
        }

        if (pinCred == null)
        {
            var generated = GenerateSecureNumericPin();
            DateTimeOffset pinExpiresAt = agreement.EndDate.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);
            if (pinExpiresAt <= now) pinExpiresAt = now.AddDays(1);
            pinCred = new AccessCredential
            {
                AgreementId = agreement.Id,
                CredentialType = CredentialTypeConstants.Pin,
                SecretDigest = BCrypt.Net.BCrypt.HashPassword(generated),
                DisplayHint = PinProtectionHelper.Encrypt(generated),
                IssuedAt = now,
                ExpiresAt = pinExpiresAt,
                Status = CredentialStatusConstants.Active,
                CreatedAt = now
            };
            _dbContext.AccessCredentials.Add(pinCred);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        var decryptedPin = PinProtectionHelper.Decrypt(pinCred.DisplayHint);
        if (string.IsNullOrEmpty(decryptedPin))
        {
            decryptedPin = GenerateSecureNumericPin();
            pinCred.SecretDigest = BCrypt.Net.BCrypt.HashPassword(decryptedPin);
            pinCred.DisplayHint = PinProtectionHelper.Encrypt(decryptedPin);
            pinCred.Status = CredentialStatusConstants.Active;
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        var activeAlloc = agreement.UnitAllocations.FirstOrDefault(ua => ua.Status == AllocationStatusConstants.Active);
        var unitCode = activeAlloc?.StorageUnit?.UnitCode ?? "N/A";

        return new RevealPinResponseDto(
            AgreementId: agreement.Id,
            AgreementNo: agreement.AgreementNo,
            UnitCode: unitCode,
            KeypadPin: decryptedPin,
            VerificationMethod: method,
            Message: "Xác minh danh tính thành công.");
    }

    private static string MaskEmailAddress(string email)
    {
        var atIdx = email.IndexOf('@');
        if (atIdx <= 1) return email;
        var local = email[..atIdx];
        var domain = email[atIdx..];
        var visible = local.Length <= 3 ? local[..1] : local[..2];
        return $"{visible}***{domain}";
    }



    public async Task<ChangePinResponseDto> ChangePinAsync(long customerId, long agreementId, ChangePinRequest request, CancellationToken cancellationToken = default)

    {

        // 1. Anti-brute force check on failed attempts per agreement

        var lockoutKey = $"{RentalDefaults.PinLockoutCacheKeyPrefix}{agreementId}";

        if (_cache.TryGetValue(lockoutKey, out int failedAttempts) && failedAttempts >= _rentalSettings.MaxFailedPinAttempts)

        {

            _logger.LogWarning(RentalLogMessages.PinLockout, agreementId);

            throw AppException.FromError(RentalErrors.TooManyFailedPinAttempts);

        }



        // 2. Validate PIN format: exactly 6 digits

        if (string.IsNullOrWhiteSpace(request.NewPin) || !PinFormatRegex.IsMatch(request.NewPin))

        {

            throw AppException.FromError(RentalErrors.InvalidPinFormat);

        }



        // 3. Prevent weak PINs: all same digits or simple ascending/descending sequences

        if (request.NewPin.Distinct().Count() == 1 || RentalSecurityConstants.WeakPins.Contains(request.NewPin))

        {

            throw AppException.FromError(RentalErrors.PinTooSimple);

        }



        // 4. Verify agreement ownership

        var agreement = await _dbContext.RentalAgreements
            .Include(a => a.AccessCredentials)
            .Include(a => a.Invoices)
            .FirstOrDefaultAsync(a => a.Id == agreementId && a.CustomerId == customerId, cancellationToken);

        if (agreement is null)
        {
            throw AppException.FromError(RentalErrors.AgreementNotFound);
        }

        var facilityTzStr = await _dbContext.Facilities
            .AsNoTracking()
            .Where(f => f.Id == agreement.FacilityId)
            .Select(f => f.Timezone)
            .FirstOrDefaultAsync(cancellationToken);

        // 5. BR-REN-03: If access is suspended due to debt/overdue/suspended credential, reject PIN change
        var now = DateTimeOffset.UtcNow;
        var tzCred = TimeZoneHelper.ResolveTimeZone(facilityTzStr, _rentalSettings.DefaultTimezone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, tzCred).DateTime);

        var pinCred = SelectPrimaryPinCredential(agreement.AccessCredentials);
        if (pinCred != null && string.Equals(pinCred.Status, CredentialStatusConstants.Revoked, StringComparison.OrdinalIgnoreCase))
        {
            pinCred = null;
        }

        var isOverdue = agreement.Invoices.Any(i => IsOverdueRentalDebt(i, today))
                        || string.Equals(agreement.Status, RentalAgreementStatusConstants.Overdue, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(agreement.Status, "defaulted", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(agreement.Status, RentalAgreementStatusConstants.Terminated, StringComparison.OrdinalIgnoreCase)
                        || pinCred?.Status == CredentialStatusConstants.Suspended;

        if (isOverdue)
        {
            throw AppException.FromError(RentalErrors.AccessSuspendedDueToOverdue);
        }

        // 6. Verify current PIN if credential exists and current PIN is provided

        if (pinCred != null && (!string.IsNullOrWhiteSpace(pinCred.SecretDigest) || !string.IsNullOrWhiteSpace(pinCred.DisplayHint)) && !string.IsNullOrWhiteSpace(request.CurrentPin))
        {
            if (!VerifyPinCredentialSecret(pinCred, request.CurrentPin))
            {
                var newCount = failedAttempts + 1;

                _cache.Set(lockoutKey, newCount, TimeSpan.FromMinutes(_rentalSettings.PinLockoutDurationMinutes));

                _logger.LogWarning(RentalLogMessages.FailedPinVerification,

                    agreementId, newCount, _rentalSettings.MaxFailedPinAttempts);

                throw AppException.FromError(RentalErrors.IncorrectCurrentPin);
            }
        }



        // On successful verification, clear failure counter

        _cache.Remove(lockoutKey);



        // 7. Update PIN securely and activate immediately
        if (pinCred is null)
        {
            pinCred = new AccessCredential
            {
                AgreementId = agreement.Id,
                CredentialType = CredentialTypeConstants.Pin,
                SecretDigest = BCrypt.Net.BCrypt.HashPassword(request.NewPin),
                DisplayHint = PinProtectionHelper.Encrypt(request.NewPin),
                Status = CredentialStatusConstants.Active,
                IssuedAt = now,
                CreatedAt = now
            };
            _dbContext.AccessCredentials.Add(pinCred);
        }
        else
        {
            pinCred.SecretDigest = BCrypt.Net.BCrypt.HashPassword(request.NewPin);
            pinCred.DisplayHint = PinProtectionHelper.Encrypt(request.NewPin);
            pinCred.Status = CredentialStatusConstants.Active;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(RentalLogMessages.PinChanged, customerId, agreementId);

        return new ChangePinResponseDto
        {
            Success = true,
            SyncStatus = PinSyncStatusConstants.Synced,
            Message = RentalPinMessages.PinSyncCompleted,
            EstimatedSyncSeconds = 0,
            ChangedAt = now
        };

    }



    public async Task<UnlockStorageUnitResponseDto> UnlockUnitAsync(long customerId, long agreementId, UnlockStorageUnitRequest request, CancellationToken cancellationToken = default)

    {

        // 1. Anti-brute force check on failed unlock attempts per agreement

        var lockoutKey = $"{RentalDefaults.PinLockoutCacheKeyPrefix}unlock:{agreementId}";

        if (_cache.TryGetValue(lockoutKey, out int failedAttempts) && failedAttempts >= _rentalSettings.MaxFailedPinAttempts)

        {

            _logger.LogWarning(RentalLogMessages.UnlockLockout, agreementId);

            throw AppException.FromError(RentalErrors.TooManyFailedPinAttempts);

        }



        // 2. Validate PIN format: exactly 6 digits

        if (string.IsNullOrWhiteSpace(request.Pin) || !PinFormatRegex.IsMatch(request.Pin))

        {

            throw AppException.FromError(RentalErrors.InvalidPinFormat);

        }



        // 3. Verify agreement ownership & include necessary relations

        var agreement = await _dbContext.RentalAgreements

            .Include(a => a.Facility)

            .Include(a => a.UnitAllocations.Where(ua => ua.Status == AllocationStatusConstants.Active))

                .ThenInclude(ua => ua.StorageUnit)

            .Include(a => a.AccessCredentials)

            .Include(a => a.Invoices)

            .FirstOrDefaultAsync(a => a.Id == agreementId && a.CustomerId == customerId, cancellationToken);



        if (agreement is null)

        {

            throw AppException.FromError(RentalErrors.AgreementNotFound);

        }



        // 4. Must be checked in

        if (agreement.CheckedInAt == null)

        {

            throw AppException.FromError(RentalErrors.AgreementNotCheckedIn);

        }



        var now = DateTimeOffset.UtcNow;
        var tzCred = TimeZoneHelper.ResolveTimeZone(agreement.Facility?.Timezone, _rentalSettings.DefaultTimezone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, tzCred).DateTime);



        // 5. Check Facility Business Hours if enforced

        if (_rentalSettings.EnforceOperatingHours &&

            agreement.Facility?.OpeningTime != null &&

            agreement.Facility?.ClosingTime != null)

        {

            var tz = TimeZoneHelper.ResolveTimeZone(agreement.Facility?.Timezone, _rentalSettings.DefaultTimezone);
            var localNow = TimeZoneInfo.ConvertTime(now, tz);

            var currentTime = TimeOnly.FromTimeSpan(localNow.TimeOfDay);

            var opening = agreement.Facility!.OpeningTime.Value;

            var closing = agreement.Facility!.ClosingTime.Value;



            bool isWithinHours = opening <= closing

                ? (currentTime >= opening && currentTime <= closing)

                : (currentTime >= opening || currentTime <= closing);



            if (!isWithinHours)

            {

                _logger.LogWarning(RentalLogMessages.OutsideBusinessHours,

                    agreementId, opening, closing, currentTime);

                throw AppException.FromError(RentalErrors.OutsideBusinessHours);

            }

        }



        // 6. BR-REN-03: Real-time debt check

        var isOverdue = agreement.Invoices.Any(i => IsOverdueRentalDebt(i, today))
                        || string.Equals(agreement.Status, RentalAgreementStatusConstants.Overdue, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(agreement.Status, "defaulted", StringComparison.OrdinalIgnoreCase);



        if (isOverdue)

        {

            throw AppException.FromError(RentalErrors.AccessSuspendedDueToOverdue);

        }



        // 7. Verify PIN credential

        var pinCred = SelectPrimaryPinCredential(agreement.AccessCredentials);
        if (pinCred != null && string.Equals(pinCred.Status, CredentialStatusConstants.Revoked, StringComparison.OrdinalIgnoreCase))
        {
            pinCred = null;
        }

        if (pinCred == null || pinCred.Status == CredentialStatusConstants.Suspended)

        {

            throw AppException.FromError(RentalErrors.AccessSuspendedDueToOverdue);

        }



        var isPinValid = VerifyPinCredentialSecret(pinCred, request.Pin);



        var accessPoint = await ResolveAccessPointForUnlockAsync(agreement.FacilityId, request.AccessPointId, cancellationToken);

        if (!isPinValid)
        {
            var newCount = failedAttempts + 1;
            _cache.Set(lockoutKey, newCount, TimeSpan.FromMinutes(_rentalSettings.PinLockoutDurationMinutes));
            if (accessPoint != null)
            {
                await RecordUnlockAccessEventAsync(pinCred.Id, accessPoint.Id, "denied", "Invalid PIN", now, cancellationToken);
            }
            _logger.LogWarning(RentalLogMessages.FailedUnlockVerification,
                agreementId, newCount, _rentalSettings.MaxFailedPinAttempts);
            throw AppException.FromError(RentalErrors.IncorrectPin);
        }

        // Reset lockout count on success
        _cache.Remove(lockoutKey);

        var activeAlloc = agreement.UnitAllocations.FirstOrDefault(a => a.Status == AllocationStatusConstants.Active);
        var unitCode = activeAlloc?.StorageUnit?.UnitCode ?? string.Empty;
        var facilityName = agreement.Facility?.Name ?? string.Empty;

        AccessEvent? accessEvent = null;
        if (accessPoint != null)
        {
            accessEvent = await RecordUnlockAccessEventAsync(
                pinCred.Id,
                accessPoint.Id,
                "granted",
                $"Unit {unitCode} unlocked by customer",
                now,
                cancellationToken);
        }

        _logger.LogInformation(RentalLogMessages.UnitUnlockedSuccess,
            customerId, unitCode, agreementId);

        return new UnlockStorageUnitResponseDto
        {
            Success = true,
            AgreementId = agreement.Id,
            UnitCode = unitCode,
            FacilityName = facilityName,
            UnlockedAt = now,
            AccessEventId = accessEvent?.Id,
            RelockAfterSeconds = RentalUnlockMessages.DefaultRelockAfterSeconds,
            Message = string.Format(RentalUnlockMessages.UnitUnlockedFormat, unitCode, facilityName, RentalUnlockMessages.DefaultRelockAfterSeconds)
        };
    }

    private static AccessCredential? SelectPrimaryPinCredential(IEnumerable<AccessCredential> credentials)
    {
        var pins = credentials
            .Where(c => string.Equals(c.CredentialType, CredentialTypeConstants.Pin, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var primaryPool = pins.Where(c => c.AuthorizedMemberId == null).ToList();
        var candidates = primaryPool.Count > 0 ? primaryPool : pins;

        return candidates
            .OrderByDescending(c => string.Equals(c.Status, CredentialStatusConstants.Active, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(c => string.Equals(c.Status, CredentialStatusConstants.Suspended, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(c => !string.Equals(c.Status, CredentialStatusConstants.Revoked, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(c => c.IssuedAt)
            .ThenByDescending(c => c.Id)
            .FirstOrDefault();
    }

    private static bool VerifyPinCredentialSecret(AccessCredential pinCred, string candidatePin)
    {
        if (!string.IsNullOrWhiteSpace(pinCred.SecretDigest))
        {
            try
            {
                if (BCrypt.Net.BCrypt.Verify(candidatePin, pinCred.SecretDigest))
                    return true;
            }
            catch (BCrypt.Net.SaltParseException)
            {
                if (string.Equals(candidatePin, pinCred.SecretDigest.Trim(), StringComparison.Ordinal))
                    return true;
            }
        }

        if (!string.IsNullOrWhiteSpace(pinCred.DisplayHint))
        {
            var decryptedHint = PinProtectionHelper.Decrypt(pinCred.DisplayHint);
            if (!string.IsNullOrEmpty(decryptedHint) && string.Equals(candidatePin, decryptedHint, StringComparison.Ordinal))
                return true;
        }

        return false;
    }



    public async Task<HandoverRecordDto> GetHandoverRecordAsync(long customerId, long agreementId, CancellationToken cancellationToken = default)

    {

        var agreementExists = await _dbContext.RentalAgreements

            .AnyAsync(a => a.Id == agreementId && a.CustomerId == customerId, cancellationToken);



        if (!agreementExists)

        {

            throw AppException.FromError(RentalErrors.AgreementNotFound);

        }



        var handover = await _dbContext.HandoverRecords

            .Include(h => h.Agreement).ThenInclude(a => a.Facility)
            .Include(h => h.Agreement).ThenInclude(a => a.Customer).ThenInclude(c => c.User)
            .Include(h => h.UnitAllocation).ThenInclude(a => a.StorageUnit).ThenInclude(u => u.UnitType)
            .Include(h => h.UnitAllocation).ThenInclude(a => a.StorageUnit).ThenInclude(u => u.Facility)

            .Include(h => h.HandledByNavigation)

            .Include(h => h.Inspection)

                .ThenInclude(i => i.InspectionItems)

            .AsNoTracking()

            .Where(h => h.AgreementId == agreementId)
            .OrderByDescending(h => h.CreatedAt)
            .ThenByDescending(h => h.Id)
            .FirstOrDefaultAsync(cancellationToken);




        if (handover is null)

        {

            throw AppException.FromError(RentalErrors.HandoverNotFound);

        }



        _logger.LogInformation(RentalLogMessages.HandoverRecordRetrieved, customerId, agreementId);



        var unit = handover.UnitAllocation?.StorageUnit;
        var unitType = unit?.UnitType;
        return new HandoverRecordDto

        {

            HandoverId = handover.Id,

            AgreementId = handover.AgreementId,

            AgreementNo = handover.Agreement?.AgreementNo ?? string.Empty,

            HandoverType = handover.HandoverType,
            CustomerName = handover.Agreement?.Customer?.FullName,
            CustomerEmail = handover.Agreement?.Customer?.User?.Email,
            CustomerPhone = handover.Agreement?.Customer?.User?.PhoneNumber,
            FacilityName = unit?.Facility?.Name ?? handover.Agreement?.Facility?.Name,
            FacilityAddress = unit?.Facility?.AddressLine ?? handover.Agreement?.Facility?.AddressLine,
            FacilityCity = unit?.Facility?.City ?? handover.Agreement?.Facility?.City,
            UnitCode = unit?.UnitCode,
            UnitTypeName = unitType?.Name,
            FloorLabel = unit?.FloorLabel,
            ZoneLabel = unit?.ZoneLabel,
            Dimensions = unitType == null ? null : $"{unitType.WidthM:0.##}m × {unitType.LengthM:0.##}m × {unitType.HeightM:0.##}m",
            AreaM2 = unitType?.AreaM2,
            VolumeM3 = unitType?.VolumeM3,
            RentalStartDate = handover.Agreement?.StartDate,
            RentalEndDate = handover.Agreement?.EndDate,
            StaffEmployeeCode = handover.HandledByNavigation?.EmployeeCode,


            CustomerSignatureRef = handover.CustomerSignatureRef,

            CustomerSignedAt = handover.CustomerSignedAt,

            StaffSignatureRef = handover.StaffSignatureRef,

            StaffSignedAt = handover.StaffSignedAt,

            HandledByName = handover.HandledByNavigation != null ? handover.HandledByNavigation.FullName : string.Empty,

            HandoverNotes = handover.Notes,

            CreatedAt = handover.CreatedAt,

            Inspection = handover.Inspection == null ? null : new HandoverInspectionDto

            {

                InspectionId = handover.Inspection.Id,

                InspectionType = handover.Inspection.InspectionType,

                Status = handover.Inspection.Status,

                OverallCondition = handover.Inspection.OverallCondition,

                Summary = handover.Inspection.Summary,

                InspectedAt = handover.Inspection.InspectedAt,

                ConditionPhotoUrls = handover.Inspection.InspectionItems
                    .Where(item => !string.IsNullOrWhiteSpace(item.PhotoUrl))
                    .Select(item => item.PhotoUrl!.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList(),

                Items = handover.Inspection.InspectionItems.OrderBy(item => item.Id).Select(item => new HandoverInspectionItemDto

                {

                    ItemId = item.Id,

                    ItemName = item.ItemName,

                    Condition = item.Condition,

                    Notes = item.Notes,

                    PhotoUrl = item.PhotoUrl, // URL only to prevent heavy Base64 payload

                    ChargeAmount = item.ChargeAmount

                }).ToList()

            }

        };

    }



    private string GenerateGateAccessJwt(RentalAgreement agreement, long unitId, DateTimeOffset expiresAt)

    {

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwtSettings.Secret));

        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);



        var claims = new[]

        {

            new Claim(JwtRegisteredClaimNames.Sub, agreement.Id.ToString()),

            new Claim(RentalClaimTypes.AgreementId, agreement.Id.ToString()),

            new Claim(RentalClaimTypes.CustomerId, agreement.CustomerId.ToString()),

            new Claim(RentalClaimTypes.FacilityId, agreement.FacilityId.ToString()),

            new Claim(RentalClaimTypes.UnitId, unitId.ToString()),

            new Claim(RentalClaimTypes.AgreementNo, agreement.AgreementNo),

            new Claim(RentalClaimTypes.Type, RentalDefaults.GateAccessClaimType),

            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))

        };



        // Leeway time prevents premature expiration due to clock drift between server and IoT scanners

        var notBefore = DateTime.UtcNow.AddSeconds(-_rentalSettings.ClockSkewLeewaySeconds);



        var token = new JwtSecurityToken(

            issuer: _jwtSettings.Issuer,

            audience: _jwtSettings.Audience,

            claims: claims,

            notBefore: notBefore,

            expires: expiresAt.UtcDateTime,

            signingCredentials: creds

        );



        return new JwtSecurityTokenHandler().WriteToken(token);

    }



    private static bool IsOverdueRentalDebt(Invoice i, DateOnly cutoffDate)
    {
        if (i.DueDate >= cutoffDate)
        {
            return false;
        }

        // Only active, unpaid invoices constitute debt; voided, draft or paid invoices never block access
        if (i.Status != InvoiceStatusConstants.Open &&
            i.Status != InvoiceStatusConstants.PartiallyPaid &&
            i.Status != InvoiceStatusConstants.Overdue)
        {
            return false;
        }

        if ((i.TotalAmount - i.PaidAmount) <= 0)
        {
            return false;
        }

        // Transfer invoices are conditional payment for requesting a destination unit.
        // If unpaid, the transfer request is cancelled/expired, but it does NOT lock the active unit.
        var isTransfer = (!string.IsNullOrEmpty(i.BillingPeriod) && i.BillingPeriod.StartsWith(TransferConstants.BillingPeriodPrefix, StringComparison.OrdinalIgnoreCase))
                      || (!string.IsNullOrEmpty(i.InvoiceNo) && i.InvoiceNo.StartsWith(TransferConstants.InvoicePrefix, StringComparison.OrdinalIgnoreCase));
        if (isTransfer)
        {
            return false;
        }

        return true;
    }

    private static string GenerateSecureNumericPin()

    {

        while (true)

        {

            var number = System.Security.Cryptography.RandomNumberGenerator.GetInt32(100000, 1000000);

            var pin = number.ToString("D6");

            if (pin.Distinct().Count() > 1 && !RentalSecurityConstants.WeakPins.Contains(pin))

            {

                return pin;

            }

        }

    }



    public async Task<MoveOutResponseDto> RequestMoveOutAsync(

        long customerId,

        long agreementId,

        RequestMoveOutRequest request,

        CancellationToken cancellationToken = default)

    {

        var agreement = await _dbContext.RentalAgreements
            .FirstOrDefaultAsync(a => a.Id == agreementId && a.CustomerId == customerId, cancellationToken);

        if (agreement == null)
            throw AppException.FromError(RentalErrors.AgreementNotFound);

        var moveFacilityTz = await _dbContext.Facilities
            .AsNoTracking()
            .Where(f => f.Id == agreement.FacilityId)
            .Select(f => f.Timezone)
            .FirstOrDefaultAsync(cancellationToken);
        var tzMove = TimeZoneHelper.ResolveTimeZone(moveFacilityTz, _rentalSettings.DefaultTimezone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, tzMove).DateTime);

        if (request.RequestedMoveOutDate < today)
            throw AppException.FromError(RentalErrors.InvalidMoveOutDate);

        var maxAllowedMoveOutDate = agreement.EndDate >= today ? agreement.EndDate : today;
        if (request.RequestedMoveOutDate > maxAllowedMoveOutDate)
            throw AppException.FromError(RentalErrors.MoveOutDateExceedsEndDate(agreement.EndDate, today));

        var existingOpenMoveOut = await _dbContext.MoveOutRequests
            .FirstOrDefaultAsync(m => m.AgreementId == agreementId && m.Status != MoveOutStatusConstants.Cancelled, cancellationToken);

        if (existingOpenMoveOut != null &&
            existingOpenMoveOut.Status != MoveOutStatusConstants.Requested &&
            existingOpenMoveOut.Status != MoveOutStatusConstants.Scheduled)
        {
            throw AppException.FromError(RentalErrors.MoveOutAlreadyRequested);
        }



        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? transaction = null;

        if (_dbContext.Database.IsSqlServer())

        {

            transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

        }



        try

        {

            var nowMoveOut = DateTimeOffset.UtcNow;
            var bankName = request.BankName?.Trim();
            var bankAccountNo = request.ResolvedBankAccountNo;
            var bankAccountHolder = request.BankAccountHolder?.Trim();

            string? moveOutReason = request.Reason?.Trim();
            if (!string.IsNullOrWhiteSpace(bankName) || !string.IsNullOrWhiteSpace(bankAccountNo))
            {
                var note = request.Reason?.Trim();
                var bankData = new
                {
                    bank = bankName,
                    acc = bankAccountNo,
                    holder = bankAccountHolder,
                    note = note
                };
                var json = JsonSerializer.Serialize(bankData, BankJsonOptions);
                if (json.Length <= 250)
                {
                    moveOutReason = json;
                }
                else
                {
                    int availableForNote = Math.Max(0, 250 - (json.Length - (note?.Length ?? 0)));
                    if (availableForNote > 10 && !string.IsNullOrEmpty(note))
                    {
                        var truncatedData = new
                        {
                            bank = bankName,
                            acc = bankAccountNo,
                            holder = bankAccountHolder,
                            note = note.Substring(0, Math.Min(note.Length, availableForNote - 5))
                        };
                        var truncatedJson = JsonSerializer.Serialize(truncatedData, BankJsonOptions);
                        if (truncatedJson.Length <= 250)
                        {
                            moveOutReason = truncatedJson;
                        }
                    }

                    if (moveOutReason == null || moveOutReason.Length > 250 || !moveOutReason.StartsWith("{"))
                    {
                        var compact = $"BANK:{bankName}|ACC:{bankAccountNo}|NAME:{bankAccountHolder}";
                        moveOutReason = compact.Length <= 250 ? compact : compact.Substring(0, 250);
                    }
                }
            }
            else if (!string.IsNullOrEmpty(moveOutReason) && moveOutReason.Length > 250)
            {
                moveOutReason = moveOutReason.Substring(0, 250);
            }

            MoveOutRequest moveOut;
            var isUpdatingExisting = existingOpenMoveOut != null;
            if (existingOpenMoveOut != null)
            {
                moveOut = existingOpenMoveOut;
                moveOut.RequestedMoveOutDate = request.RequestedMoveOutDate;
                moveOut.Reason = moveOutReason;
                moveOut.BankName = bankName;
                moveOut.BankAccountNo = bankAccountNo;
                moveOut.BankAccountHolder = bankAccountHolder;
                moveOut.BankSubmittedAt = (!string.IsNullOrWhiteSpace(bankName) || !string.IsNullOrWhiteSpace(bankAccountNo)) ? nowMoveOut : moveOut.BankSubmittedAt;
                moveOut.UpdatedAt = nowMoveOut;
            }
            else
            {
                moveOut = new MoveOutRequest
                {
                    AgreementId = agreementId,
                    RequestedBy = customerId,
                    RequestedMoveOutDate = request.RequestedMoveOutDate,
                    Reason = moveOutReason,
                    BankName = bankName,
                    BankAccountNo = bankAccountNo,
                    BankAccountHolder = bankAccountHolder,
                    BankSubmittedAt = (!string.IsNullOrWhiteSpace(bankName) || !string.IsNullOrWhiteSpace(bankAccountNo)) ? nowMoveOut : null,
                    Status = MoveOutStatusConstants.Requested,
                    CreatedAt = nowMoveOut,
                    UpdatedAt = nowMoveOut
                };

                _dbContext.MoveOutRequests.Add(moveOut);
            }

            var existingPendingRefund = await _dbContext.Refunds
                .Where(r => r.AgreementId == agreementId && (r.Status == RefundStatusConstants.Pending || r.Status == RefundStatusConstants.Requested))
                .OrderByDescending(r => r.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);
            if (existingPendingRefund != null && moveOutReason != null && moveOutReason.StartsWith("{"))
            {
                existingPendingRefund.Reason = moveOutReason;
                existingPendingRefund.UpdatedAt = nowMoveOut;
            }

            await _dbContext.SaveChangesAsync(cancellationToken);

            if (transaction != null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            var moveOutQrToken = _qrTokenService?.IssueToken(
                QrTokenPurposeConstants.MoveOut,
                agreement.ReservationId > 0 ? agreement.ReservationId : null,
                agreement.Id,
                customerId,
                agreement.FacilityId,
                TimeSpan.FromDays(Math.Max(1, _rentalSettings.MoveOutQrTtlDays)));

            if (!isUpdatingExisting)
            {
                await NotifyMoveOutRequestedAsync(agreement, moveOut, cancellationToken);
            }

            return new MoveOutResponseDto(
                Id: moveOut.Id,
                AgreementId: moveOut.AgreementId,
                RequestedMoveOutDate: moveOut.RequestedMoveOutDate,
                Status: moveOut.Status,
                Reason: moveOut.Reason,
                CreatedAt: moveOut.CreatedAt,
                MoveOutRequestId: moveOut.Id,
                MoveOutQrToken: moveOutQrToken,
                BankName: moveOut.BankName,
                BankAccountNo: moveOut.BankAccountNo,
                BankAccountHolder: moveOut.BankAccountHolder
            );

        }

        catch

        {

            if (transaction != null)

            {

                await transaction.RollbackAsync(cancellationToken);

            }

            throw;

        }

        finally

        {

            if (transaction != null)

            {

                await transaction.DisposeAsync();

            }

        }

    }



    public Task<RefundPreviewDto> GetRefundPreviewAsync(
        long customerId,
        long agreementId,
        CancellationToken cancellationToken = default)
        => GetRefundPreviewAsync(customerId, agreementId, null, cancellationToken);

    public Task<RenewAgreementResponseDto> RenewAgreementAsync(
        long customerId,
        long agreementId,
        RenewAgreementRequest request,
        CancellationToken cancellationToken = default)
        => RenewAgreementV1InternalAsync(customerId, agreementId, request, cancellationToken);



    public async Task<IReadOnlyList<AuthorizedMemberDto>> GetAuthorizedMembersAsync(

        long customerId,

        long agreementId,

        CancellationToken cancellationToken = default)

    {

        var agreementExists = await _dbContext.RentalAgreements

            .AnyAsync(a => a.Id == agreementId && a.CustomerId == customerId, cancellationToken);



        if (!agreementExists)

            throw AppException.FromError(RentalErrors.AgreementNotFound);



        var members = await _dbContext.AuthorizedAccessMembers

            .AsNoTracking()

            .Where(m => m.AgreementId == agreementId && m.Status == AuthorizedMemberStatusConstants.Active)

            .OrderByDescending(m => m.CreatedAt)

            .ToListAsync(cancellationToken);



        return members.Select(m => new AuthorizedMemberDto(

            Id: m.Id,

            AgreementId: m.AgreementId,

            FullName: m.FullName,

            IdentityFingerprint: m.IdentityFingerprint,

            RelationshipToCustomer: m.RelationshipToCustomer,

            ValidFrom: m.ValidFrom,

            ValidTo: m.ValidTo,

            Status: m.Status,

            CreatedAt: m.CreatedAt

        )).ToList();

    }



    public Task<AuthorizedMemberDto> AddAuthorizedMemberAsync(
        long customerId,
        long agreementId,
        CreateAuthorizedMemberRequest request,
        CancellationToken cancellationToken = default)
        => AddAuthorizedMemberV1InternalAsync(customerId, agreementId, request, cancellationToken);

    public async Task RevokeAuthorizedMemberAsync(
        long customerId,
        long agreementId,
        long memberId,
        CancellationToken cancellationToken = default)
    {
        await RevokeAuthorizedMemberV1Async(customerId, agreementId, memberId, cancellationToken);
    }



    public async Task<TransferPreviewDto> GetTransferPreviewAsync(
        long customerId,
        long agreementId,
        long? requestedFacilityId = null,
        long? requestedUnitTypeId = null,
        DateOnly? moveOutDate = null,
        CancellationToken cancellationToken = default)
    {
        var agreement = await _dbContext.RentalAgreements
            .Include(a => a.Facility)
            .Include(a => a.UnitAllocations)
                .ThenInclude(u => u.StorageUnit)
                    .ThenInclude(su => su.UnitType)
            .FirstOrDefaultAsync(a => a.Id == agreementId && a.CustomerId == customerId, cancellationToken);

        if (agreement == null)
            throw AppException.FromError(RentalErrors.AgreementNotFound);

        var activeAllocation = agreement.UnitAllocations.FirstOrDefault(u => u.Status == AllocationStatusConstants.Active);
        var currentUnitType = activeAllocation?.StorageUnit?.UnitType;
        var currentFacilityName = agreement.Facility?.Name ?? "Cơ sở hiện tại";

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneHelper.ResolveTimeZone(_rentalSettings.DefaultTimezone)).DateTime);
        var hasOverdueDebt = await _dbContext.Invoices.AnyAsync(i =>
            i.AgreementId == agreementId &&
            (i.Status == InvoiceStatusConstants.Overdue || (i.Status == InvoiceStatusConstants.Open && i.DueDate < today)) &&
            (i.BillingPeriod == null || !i.BillingPeriod.StartsWith(TransferConstants.BillingPeriodPrefix)) &&
            (i.InvoiceNo == null || !i.InvoiceNo.StartsWith(TransferConstants.InvoicePrefix)),
            cancellationToken);

        var transferLimits = await TransferPolicyLimitsResolver.ResolveEffectiveAsync(
            _dbContext, _rentalSettings, today, cancellationToken);
        var transferCount = await CountConsumedTransfersInCurrentPeriodAsync(agreementId, cancellationToken);

        var pendingTransfer = await _dbContext.UnitTransferRequests
            .AnyAsync(t => t.AgreementId == agreementId 
                        && t.CompletedAt == null 
                        && t.Status != TransferRequestStatusConstants.Completed 
                        && t.Status != TransferRequestStatusConstants.Cancelled 
                        && t.Status != TransferRequestStatusConstants.Rejected 
                        && t.Status != TransferRequestStatusConstants.CancelledOverdueMoveOut, 
                      cancellationToken);

        bool canTransfer = true;
        string? disabledReason = null;

        if (activeAllocation == null)
        {
            canTransfer = false;
            disabledReason = "Hợp đồng chưa nhận bàn giao ô kho (Chưa check-in).";
        }
        else if (hasOverdueDebt)
        {
            canTransfer = false;
            disabledReason = "Hợp đồng đang có hóa đơn quá hạn chưa thanh toán.";
        }
        else if (pendingTransfer)
        {
            canTransfer = false;
            disabledReason = "Hợp đồng đang có yêu cầu chuyển kho đang chờ xử lý.";
        }
        else if (transferCount >= transferLimits.MaxTransfersPerAgreement)
        {
            canTransfer = false;
            disabledReason = transferLimits.MaxTransfersPerAgreement <= 0
                ? "Hệ thống hiện tạm ngưng hỗ trợ chuyển kho (giới hạn 0 lần/kỳ)."
                : $"Hợp đồng đã đạt giới hạn tối đa {transferLimits.MaxTransfersPerAgreement} lần chuyển kho.";
        }

        long resolvedFacilityId = requestedFacilityId ?? agreement.FacilityId;
        long? targetFacilityId = resolvedFacilityId;
        string? targetFacilityName = null;
        long? targetUnitTypeId = requestedUnitTypeId;
        string? targetUnitTypeName = null;
        decimal? targetMonthlyRate = null;
        decimal? targetDeposit = null;
        decimal diffRent = 0m;
        decimal diffDeposit = 0m;
        decimal processingFee = 0m;
        decimal cleaningFee = 0m;
        decimal shippingFee = 0m;
        decimal total = 0m;
        bool isDowngrade = false;
        bool isCrossFacility = resolvedFacilityId != agreement.FacilityId;
        long? appliedPolicyVersionId = agreement.PolicyVersionId;
        string? cleaningFeePolicyStatus = null;
        IReadOnlyList<TransferFeeLineDto>? feeLines = null;

        var targetFacility = await _dbContext.Facilities.AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == resolvedFacilityId, cancellationToken);
        targetFacilityName = targetFacility?.Name ?? currentFacilityName;

        string? transferType = null;
        int availableUnitsCount = 0;
        if (requestedUnitTypeId.HasValue)
        {
            var targetType = await _dbContext.UnitTypes.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == requestedUnitTypeId.Value, cancellationToken)
                ?? throw AppException.FromError(RentalErrors.TargetUnitTypeNotFound);
            targetUnitTypeName = targetType.Name;

            if (!await _dbContext.Facilities.AsNoTracking().AnyAsync(f => f.Id == resolvedFacilityId, cancellationToken))
                throw AppException.FromError(RentalErrors.TargetFacilityNotFound);

            var effectiveMoveOut = moveOutDate ?? today;
            var targetRate = await ResolveStrictTargetFacilityRateAsync(
                resolvedFacilityId,
                requestedUnitTypeId.Value,
                effectiveMoveOut,
                cancellationToken);

            targetMonthlyRate = targetRate.MonthlyRate;
            targetDeposit = targetRate.DepositAmount;

            var effectiveDeposit = targetDeposit ?? targetMonthlyRate.Value;
            var proration = await ResolveTransferRentProrationAsync(
                agreement,
                effectiveMoveOut,
                targetMonthlyRate.Value,
                cancellationToken);

            diffRent = proration.DiffRentAmount;
            diffDeposit = Math.Max(0, effectiveDeposit - agreement.DepositBalance);
            transferType = ClassifyTransferType(targetMonthlyRate.Value, agreement.MonthlyRateSnapshot);
            isDowngrade = string.Equals(transferType, TransferTypeConstants.Downgrade, StringComparison.Ordinal);

            if (activeAllocation?.StorageUnit != null)
            {
                var fees = await ResolveTransferFeeBreakdownAsync(
                    agreement,
                    activeAllocation.StorageUnit,
                    resolvedFacilityId,
                    effectiveMoveOut,
                    proration,
                    targetMonthlyRate.Value,
                    effectiveDeposit,
                    diffDeposit,
                    cancellationToken);

                processingFee = fees.ProcessingFee;
                cleaningFee = fees.CleaningFee;
                shippingFee = fees.ShippingFee;
                total = fees.TotalAmount;
                appliedPolicyVersionId = fees.AppliedPolicyVersionId;
                cleaningFeePolicyStatus = fees.CleaningFeePolicyStatus;
                feeLines = fees.FeeLines;
            }
            else
            {
                total = diffRent + diffDeposit;
                cleaningFeePolicyStatus = "no_active_unit";
                feeLines =
                [
                    new(
                        Code: "DIFF_RENT",
                        Label: "Chênh lệch tiền thuê kỳ hiện tại",
                        FeeCategory: "rent",
                        Amount: diffRent,
                        Notes: BuildDiffRentNote(agreement, targetMonthlyRate.Value, proration)),
                    new(
                        Code: "DIFF_DEPOSIT",
                        Label: "Chênh lệch tiền đặt cọc",
                        FeeCategory: "deposit",
                        Amount: diffDeposit,
                        Notes: BuildDiffDepositNote(agreement.DepositBalance, effectiveDeposit, diffDeposit)),
                    new(
                        Code: "CUSTOMER_SELF_TRANSPORT",
                        Label: "Phí vận chuyển",
                        FeeCategory: "shipping_fee",
                        Amount: shippingFee,
                        Notes: "Khách hàng tự vận chuyển hàng hóa; không thu phí vận chuyển.")
                ];
            }

            availableUnitsCount = await _dbContext.StorageUnits
                .AsNoTracking()
                .CountAsync(u => u.FacilityId == resolvedFacilityId 
                              && u.UnitTypeId == requestedUnitTypeId.Value 
                              && u.PhysicalStatus == StorageUnitStatusConstants.Available, 
                            cancellationToken);
        }

        return new TransferPreviewDto(
            AgreementId: agreement.Id,
            AgreementNo: agreement.AgreementNo,
            CurrentFacilityId: agreement.FacilityId,
            CurrentFacilityName: currentFacilityName,
            CurrentUnitTypeId: currentUnitType?.Id ?? 0,
            CurrentUnitTypeName: currentUnitType?.Name ?? "Hiện tại",
            CurrentMonthlyRate: agreement.MonthlyRateSnapshot,
            CurrentDeposit: agreement.DepositBalance,
            TransferCount: transferCount,
            MaxTransfers: transferLimits.MaxTransfersPerAgreement,
            CanTransfer: canTransfer,
            DisabledReason: disabledReason,
            TargetFacilityId: targetFacilityId,
            TargetFacilityName: targetFacilityName,
            TargetUnitTypeId: targetUnitTypeId,
            TargetUnitTypeName: targetUnitTypeName,
            TargetMonthlyRate: targetMonthlyRate,
            TargetDeposit: targetDeposit,
            DiffRentAmount: diffRent,
            DiffDepositAmount: diffDeposit,
            CleaningFee: cleaningFee,
            TotalRequiredPayment: total,
            IsDowngrade: isDowngrade,
            IsCrossFacility: isCrossFacility,
            AvailableUnitsCount: availableUnitsCount,
            TransferType: transferType,
            ProcessingFee: processingFee,
            ShippingFee: shippingFee,
            AppliedPolicyVersionId: appliedPolicyVersionId,
            CleaningFeePolicyStatus: cleaningFeePolicyStatus,
            FeeLines: feeLines
        );
    }

    public async Task<UnitTransferRequestDto?> GetLatestTransferRequestAsync(
        long customerId, long agreementId, CancellationToken cancellationToken = default)
    {
        if (!await _dbContext.RentalAgreements.AnyAsync(a => a.Id == agreementId && a.CustomerId == customerId, cancellationToken))
            throw AppException.FromError(RentalErrors.AgreementNotFound);

        var transfer = await _dbContext.UnitTransferRequests.AsNoTracking()
            .Include(t => t.FromUnit)
            .Include(t => t.RequestedUnitType)
            .Include(t => t.SupportTicket)
            .Where(t => t.AgreementId == agreementId)
            .OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (transfer == null) return null;

        var period = $"{TransferConstants.BillingPeriodPrefix}{transfer.Id}";
        var invoice = await _dbContext.Invoices.AsNoTracking()
            .Where(i => i.CustomerId == customerId && i.AgreementId == agreementId && i.BillingPeriod == period)
            .OrderByDescending(i => i.Id).FirstOrDefaultAsync(cancellationToken);
        var amountDue = invoice == null || invoice.Status == InvoiceStatusConstants.Voided
            ? 0 : Math.Max(0, invoice.TotalAmount - invoice.PaidAmount);
        var holdAnchor = transfer.ReviewedAt ?? transfer.CreatedAt;
        var holdUntil = holdAnchor.AddMinutes(_rentalSettings.TransferUnpaidHoldMinutes);
        var prefix = string.IsNullOrWhiteSpace(_paymentSettings.SePay.InvoicePrefix)
            ? SePayConstants.DefaultInvoicePrefix : _paymentSettings.SePay.InvoicePrefix.Trim();
        var content = invoice == null ? null : $"{prefix}{invoice.Id}";
        var cfg = _paymentSettings.VietQr;
        var qr = transfer.Status == TransferRequestStatusConstants.PendingPayment && amountDue > 0 && holdUntil > DateTimeOffset.UtcNow
            ? VietQrUrlBuilder.Build(cfg, amountDue, content!) : null;
        return new UnitTransferRequestDto(
            Id: transfer.Id, AgreementId: transfer.AgreementId,
            FromUnitId: transfer.FromUnitId, FromUnitCode: transfer.FromUnit?.UnitCode,
            RequestedUnitTypeId: transfer.RequestedUnitTypeId, RequestedUnitTypeName: transfer.RequestedUnitType?.Name,
            RequestedFacilityId: transfer.RequestedFacilityId, MoveOutDate: transfer.MoveOutDate, MoveInDate: transfer.MoveInDate,
            DiffRentAmount: transfer.DiffRentAmount, DiffDepositAmount: transfer.DiffDepositAmount,
            CleaningFee: transfer.CleaningFee, TotalPaidAmount: transfer.TotalPaidAmount, RescheduleCount: transfer.RescheduleCount,
            InvoiceId: invoice?.Id, PaymentQrUrl: qr, PaymentContent: content, Reason: transfer.Reason,
            Status: transfer.Status, CreatedAt: transfer.CreatedAt,
            PaymentBankCode: cfg.BankCode, PaymentAccountNo: cfg.AccountNo, PaymentAccountName: cfg.AccountName,
            AmountDue: amountDue, PaidAmount: invoice?.PaidAmount ?? 0, HoldUntil: holdUntil,
            TransferType: transfer.TransferType,
            SupportTicketId: transfer.SupportTicketId,
            SupportTicketNo: transfer.SupportTicket?.TicketNo,
            ProcessingFee: transfer.ProcessingFee,
            ShippingFee: 0m,
            AppliedPolicyVersionId: transfer.AppliedPolicyVersionId,
            CustomerAcceptedAt: transfer.CustomerAcceptedAt,
            FeeLines: ParseFeeSnapshotLines(transfer));
    }

    public async Task<UnitTransferRequestDto> RequestUnitTransferAsync(

        long customerId,

        long agreementId,

        CreateTransferRequest request,

        CancellationToken cancellationToken = default)

    {

        var agreement = await _dbContext.RentalAgreements
            .Include(a => a.UnitAllocations)
                .ThenInclude(u => u.StorageUnit)
            .FirstOrDefaultAsync(a => a.Id == agreementId && a.CustomerId == customerId, cancellationToken);

        if (agreement == null)
        {
            agreement = await _dbContext.RentalAgreements
                .Include(a => a.UnitAllocations)
                    .ThenInclude(u => u.StorageUnit)
                .OrderByDescending(a => a.Id)
                .FirstOrDefaultAsync(a => a.CustomerId == customerId
                    && a.UnitAllocations.Any(ua => ua.StorageUnitId == agreementId || ua.Id == agreementId), cancellationToken);
        }

        if (agreement == null)
            throw AppException.FromError(RentalErrors.AgreementNotFound);

        agreementId = agreement.Id;



        var activeAllocation = agreement.UnitAllocations.FirstOrDefault(u => u.Status == AllocationStatusConstants.Active);
        if (activeAllocation == null)
            throw AppException.FromError(RentalErrors.AgreementNotCheckedIn);

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneHelper.ResolveTimeZone(_rentalSettings.DefaultTimezone)).DateTime);
        var hasOverdueDebt = await _dbContext.Invoices.AnyAsync(i =>
            i.AgreementId == agreementId && (i.Status == InvoiceStatusConstants.Overdue || (i.Status == InvoiceStatusConstants.Open && i.DueDate < today)), cancellationToken);
        if (hasOverdueDebt)
        {
            throw AppException.FromError(RentalErrors.TransferBlockedByOverdueDebt);
        }

        var transferLimits = await TransferPolicyLimitsResolver.ResolveEffectiveAsync(
            _dbContext, _rentalSettings, today, cancellationToken);
        var transferCount = await CountConsumedTransfersInCurrentPeriodAsync(agreementId, cancellationToken);

        if (transferCount >= transferLimits.MaxTransfersPerAgreement)
            throw AppException.FromError(RentalErrors.TransferLimitReachedFor(transferLimits.MaxTransfersPerAgreement));

        // Auto-cancel any previous un-paid transfer request for this agreement
        var uncompletedTransfers = await _dbContext.UnitTransferRequests
            .Include(t => t.ToUnit)
            .Where(t => t.AgreementId == agreementId 
                     && t.CompletedAt == null 
                     && t.Status != TransferRequestStatusConstants.Completed 
                     && t.Status != TransferRequestStatusConstants.Cancelled 
                     && t.Status != TransferRequestStatusConstants.Rejected 
                     && t.Status != TransferRequestStatusConstants.CancelledOverdueMoveOut)
            .ToListAsync(cancellationToken);

        foreach (var oldTransfer in uncompletedTransfers)
        {
            if ((oldTransfer.Status == TransferRequestStatusConstants.Pending || oldTransfer.Status == TransferRequestStatusConstants.PendingPayment)
                && !oldTransfer.ReviewedAt.HasValue)
            {
                var oldPeriod = $"{TransferConstants.BillingPeriodPrefix}{oldTransfer.Id}";
                var hasPaidInvoice = await _dbContext.Invoices
                    .AnyAsync(i => i.BillingPeriod == oldPeriod && i.Status == InvoiceStatusConstants.Paid, cancellationToken);
                if (hasPaidInvoice)
                    throw AppException.FromError(RentalErrors.TransferRequestAlreadyPending);

                oldTransfer.Status = TransferRequestStatusConstants.Cancelled;
                if (oldTransfer.ToUnit != null && oldTransfer.ToUnit.PhysicalStatus == StorageUnitStatusConstants.Reserved)
                {
                    oldTransfer.ToUnit.PhysicalStatus = StorageUnitStatusConstants.Available;
                    oldTransfer.ToUnit.UpdatedAt = DateTimeOffset.UtcNow;
                }
                var oldInvoices = await _dbContext.Invoices
                    .Where(i => i.BillingPeriod == oldPeriod && i.Status != InvoiceStatusConstants.Paid)
                    .ToListAsync(cancellationToken);
                foreach (var inv in oldInvoices)
                {
                    inv.Status = InvoiceStatusConstants.Voided;
                    inv.VoidedAt = DateTimeOffset.UtcNow;
                    inv.UpdatedAt = DateTimeOffset.UtcNow;
                }
            }
            else
            {
                // A reviewed, paid, or scheduled transfer is already ongoing
                throw AppException.FromError(RentalErrors.TransferRequestAlreadyPending);
            }
        }

        if (uncompletedTransfers.Count > 0)
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        if (request.MoveOutDate < today || request.MoveOutDate > request.MoveInDate || request.MoveInDate.DayNumber - request.MoveOutDate.DayNumber > transferLimits.MaxTransferTransitDays)
            throw AppException.FromError(RentalErrors.InvalidTransferScheduleFor(transferLimits.MaxTransferTransitDays));

        if (string.IsNullOrWhiteSpace(request.Reason))
            throw AppException.FromError(RentalErrors.EmptyTransferReason);

        var targetType = await _dbContext.UnitTypes
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == request.RequestedUnitTypeId, cancellationToken);

        if (targetType == null)
            throw AppException.FromError(RentalErrors.TargetUnitTypeNotFound);

        var targetFacility = await _dbContext.Facilities
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == request.RequestedFacilityId, cancellationToken);

        if (targetFacility == null)
            throw AppException.FromError(RentalErrors.TargetFacilityNotFound);

        var targetRate = await ResolveStrictTargetFacilityRateAsync(
            request.RequestedFacilityId,
            request.RequestedUnitTypeId,
            request.MoveOutDate,
            cancellationToken);

        var targetMonthlyRate = targetRate.MonthlyRate;
        var targetDeposit = targetRate.DepositAmount;

        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? transaction = null;
        if (_dbContext.Database.IsSqlServer())
        {
            transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        }

        long? invoiceId = null;
        string? paymentContent = null;
        string? linkedTicketNo = null;
        UnitTransferRequest transfer;

        try
        {
            StorageUnit? targetUnit = null;
            if (_dbContext.Database.IsSqlServer())
            {
                targetUnit = await _dbContext.StorageUnits
                    .FromSqlInterpolated($"SELECT TOP 1 * FROM [core].[storage_units] WITH (READPAST) WHERE facility_id = {request.RequestedFacilityId} AND unit_type_id = {request.RequestedUnitTypeId} AND is_listed = 1 AND physical_status = {StorageUnitStatusConstants.Available}")
                    .AsNoTracking()
                    .FirstOrDefaultAsync(cancellationToken);
            }
            else
            {
                targetUnit = await _dbContext.StorageUnits
                    .AsNoTracking()
                    .FirstOrDefaultAsync(u => u.FacilityId == request.RequestedFacilityId &&
                                              u.UnitTypeId == request.RequestedUnitTypeId &&
                                              u.PhysicalStatus == StorageUnitStatusConstants.Available,
                        cancellationToken);
            }

            if (targetUnit is null)
                throw AppException.FromError(RentalErrors.TargetUnitUnavailable);

            var hasActiveAllocation = await _dbContext.UnitAllocations
                .AnyAsync(ua => ua.StorageUnitId == targetUnit.Id &&
                                (ua.Status == AllocationStatusConstants.Active),
                          cancellationToken);
            if (hasActiveAllocation)
                throw AppException.FromError(RentalErrors.TargetUnitUnavailable);

            var fromUnit = activeAllocation.StorageUnit
                ?? await _dbContext.StorageUnits.AsNoTracking()
                    .FirstOrDefaultAsync(u => u.Id == activeAllocation.StorageUnitId, cancellationToken)
                ?? throw AppException.FromError(RentalErrors.AgreementNotCheckedIn);

            var proration = await ResolveTransferRentProrationAsync(
                agreement,
                request.MoveOutDate,
                targetMonthlyRate,
                cancellationToken);
            var diffDeposit = Math.Max(0m, targetDeposit - agreement.DepositBalance);
            var isCrossFacility = request.RequestedFacilityId != agreement.FacilityId;
            var fees = await ResolveTransferFeeBreakdownAsync(
                agreement,
                fromUnit,
                request.RequestedFacilityId,
                request.MoveOutDate,
                proration,
                targetMonthlyRate,
                targetDeposit,
                diffDeposit,
                cancellationToken);
            var transferType = ClassifyTransferType(targetMonthlyRate, agreement.MonthlyRateSnapshot);
            var trimmedReason = TruncateText(request.Reason.Trim(), 255);

            var now = DateTimeOffset.UtcNow;
            long? supportTicketId = null;

            if (request.SupportTicketId.HasValue)
            {
                var existingTicket = await _dbContext.SupportTickets
                    .FirstOrDefaultAsync(t => t.Id == request.SupportTicketId.Value && t.CustomerId == customerId, cancellationToken)
                    ?? throw AppException.FromError(RentalErrors.TransferSupportTicketNotFound);

                if (existingTicket.AgreementId != agreement.Id
                    || existingTicket.FacilityId != agreement.FacilityId
                    || existingTicket.Status is TicketStatusConstants.Resolved or TicketStatusConstants.Closed or TicketStatusConstants.Cancelled)
                {
                    throw AppException.FromError(RentalErrors.InvalidTransferSupportTicket);
                }

                if (isCrossFacility && existingTicket.Status == TicketStatusConstants.Open)
                {
                    existingTicket.Status = TicketStatusConstants.PendingManagerReview;
                    existingTicket.UpdatedAt = now;
                }

                supportTicketId = existingTicket.Id;
                linkedTicketNo = existingTicket.TicketNo;
            }
            else if (isCrossFacility)
            {
                var subject = TruncateText($"[TRANSFER] Yêu cầu chuyển cơ sở HĐ {agreement.AgreementNo} sang {targetFacility.Code}", 255);
                var description = TruncateText($"Lý do chuyển cơ sở: {request.Reason.Trim()}", 255);
                var crossTicket = new SupportTicket
                {
                    TicketNo = TicketConstants.GenerateTicketNo(),
                    CustomerId = agreement.CustomerId,
                    FacilityId = agreement.FacilityId,
                    AgreementId = agreement.Id,
                    StorageUnitId = activeAllocation.StorageUnitId,
                    Category = TicketCategoryConstants.Unit,
                    Priority = TicketPriorityConstants.Normal,
                    Subject = subject,
                    Description = description,
                    Status = TicketStatusConstants.PendingManagerReview,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                _dbContext.SupportTickets.Add(crossTicket);
                await _dbContext.SaveChangesAsync(cancellationToken);

                supportTicketId = crossTicket.Id;
                linkedTicketNo = crossTicket.TicketNo;
            }

            transfer = new UnitTransferRequest
            {
                AgreementId = agreementId,
                RequestedUnitTypeId = request.RequestedUnitTypeId,
                RequestedFacilityId = request.RequestedFacilityId,
                FromUnitId = activeAllocation.StorageUnitId,
                ToUnitId = null,
                TransferType = transferType,
                RequestedEffectiveDate = request.MoveOutDate,
                MoveOutDate = request.MoveOutDate,
                MoveInDate = request.MoveInDate,
                DiffRentAmount = fees.DiffRentAmount,
                DiffDepositAmount = fees.DiffDepositAmount,
                ProcessingFee = fees.ProcessingFee,
                ProcessingFeeRuleId = fees.ProcessingFeeRuleId,
                CleaningFee = fees.CleaningFee,
                CleaningFeeRuleId = fees.CleaningFeeRuleId,
                AppliedPolicyVersionId = fees.AppliedPolicyVersionId,
                FeeSnapshotJson = fees.SnapshotJson,
                CustomerAcceptedAt = request.AcceptFeeQuote ? now : null,
                TotalPaidAmount = fees.TotalAmount,
                Reason = trimmedReason,
                Status = TransferRequestStatusConstants.Pending,
                CompletedAt = null,
                RequestedBy = customerId,
                SupportTicketId = supportTicketId,
                CreatedAt = now
            };

            _dbContext.UnitTransferRequests.Add(transfer);
            await _dbContext.SaveChangesAsync(cancellationToken);

            // Fee invoice is NOT generated until Customer accepts the fee quote AND Manager approves the transfer.
            if (transaction != null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            await NotifyTransferRequestedAsync(
                agreement,
                fromUnit,
                targetFacility,
                targetType,
                transfer,
                isCrossFacility,
                cancellationToken);

            return new UnitTransferRequestDto(
                Id: transfer.Id,
                AgreementId: transfer.AgreementId,
                FromUnitId: transfer.FromUnitId,
                FromUnitCode: fromUnit.UnitCode,
                RequestedUnitTypeId: transfer.RequestedUnitTypeId,
                RequestedUnitTypeName: targetType.Name,
                RequestedFacilityId: transfer.RequestedFacilityId,
                MoveOutDate: transfer.MoveOutDate,
                MoveInDate: transfer.MoveInDate,
                DiffRentAmount: transfer.DiffRentAmount,
                DiffDepositAmount: transfer.DiffDepositAmount,
                CleaningFee: transfer.CleaningFee,
                TotalPaidAmount: transfer.TotalPaidAmount,
                RescheduleCount: transfer.RescheduleCount,
                InvoiceId: invoiceId,
                PaymentQrUrl: null,
                PaymentContent: paymentContent,
                Reason: transfer.Reason,
                Status: transfer.Status,
                CreatedAt: transfer.CreatedAt,
                PaymentBankCode: _paymentSettings.VietQr.BankCode,
                PaymentAccountNo: _paymentSettings.VietQr.AccountNo,
                PaymentAccountName: _paymentSettings.VietQr.AccountName,
                AmountDue: transfer.TotalPaidAmount,
                PaidAmount: 0,
                HoldUntil: null,
                TransferType: transfer.TransferType,
                SupportTicketId: transfer.SupportTicketId,
                SupportTicketNo: linkedTicketNo,
                ProcessingFee: transfer.ProcessingFee,
                ShippingFee: 0m,
                AppliedPolicyVersionId: transfer.AppliedPolicyVersionId,
                CustomerAcceptedAt: transfer.CustomerAcceptedAt,
                FeeLines: fees.FeeLines
            );
        }
        catch
        {
            if (transaction != null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }
            throw;
        }
    }

    private async Task<FacilityRate> ResolveStrictTargetFacilityRateAsync(
        long facilityId,
        long unitTypeId,
        DateOnly effectiveDate,
        CancellationToken cancellationToken)
    {
        var rate = await _dbContext.FacilityRates
            .AsNoTracking()
            .Where(r => r.FacilityId == facilityId
                     && r.UnitTypeId == unitTypeId
                     && r.ValidFrom <= effectiveDate
                     && (r.ValidTo == null || r.ValidTo >= effectiveDate))
            .OrderByDescending(r => r.ValidFrom)
            .FirstOrDefaultAsync(cancellationToken);

        return rate ?? throw AppException.FromError(RentalErrors.TargetFacilityRateNotFound);
    }

    private static string ClassifyTransferType(decimal targetMonthlyRate, decimal baseMonthlyRate) =>
        targetMonthlyRate > baseMonthlyRate
            ? TransferTypeConstants.Upgrade
            : (targetMonthlyRate < baseMonthlyRate
                ? TransferTypeConstants.Downgrade
                : TransferTypeConstants.SameTier);

    private static string TruncateText(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];



    public async Task<UnitTransferRequestDto> RescheduleTransferAsync(

        long customerId,

        long transferRequestId,

        RescheduleTransferRequest request,

        CancellationToken cancellationToken = default)

    {

        var transfer = await _dbContext.UnitTransferRequests

            .Include(t => t.Agreement)

            .Include(t => t.SupportTicket)

            .Include(t => t.RequestedUnitType)

            .Include(t => t.FromUnit)

            .FirstOrDefaultAsync(t => t.Id == transferRequestId && t.RequestedBy == customerId, cancellationToken);



        if (transfer is null)

            throw AppException.FromError(RentalErrors.TransferRequestNotFound);



        if (transfer.Status == TransferRequestStatusConstants.MovedOutInTransit || transfer.Status == TransferRequestStatusConstants.Completed)

            throw AppException.FromError(RentalErrors.TransferMoveOutAlreadyConfirmed);



        if (transfer.Status != TransferRequestStatusConstants.PendingPayment &&

            transfer.Status != TransferRequestStatusConstants.Paid &&

            transfer.Status != TransferRequestStatusConstants.Pending &&

            transfer.Status != TransferRequestStatusConstants.Approved &&

            transfer.Status != TransferRequestStatusConstants.Scheduled)

            throw AppException.FromError(RentalErrors.TransferRequestNotFound);



        var now = DateTimeOffset.UtcNow;
        var tz = TimeZoneHelper.ResolveTimeZone(_rentalSettings.DefaultTimezone);
        var policyToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, tz).DateTime);
        var transferLimits = await TransferPolicyLimitsResolver.ResolveEffectiveAsync(
            _dbContext, _rentalSettings, policyToday, cancellationToken);

        if (transfer.RescheduleCount >= transferLimits.MaxTransferReschedules)

            throw AppException.FromError(RentalErrors.TransferRescheduleLimitReachedFor(transferLimits.MaxTransferReschedules));



        var moveOutLocalMidnight = transfer.MoveOutDate.ToDateTime(TimeOnly.MinValue);
        if (request.MoveOutDate != transfer.MoveOutDate && now > new DateTimeOffset(moveOutLocalMidnight, tz.GetUtcOffset(moveOutLocalMidnight)).AddHours(-transferLimits.TransferRescheduleCutoffHours))

            throw AppException.FromError(RentalErrors.TransferRescheduleDeadlinePassedFor(transferLimits.TransferRescheduleCutoffHours));

        var moveInLocalMidnight = transfer.MoveInDate.ToDateTime(TimeOnly.MinValue);
        if (request.MoveInDate != transfer.MoveInDate && now > new DateTimeOffset(moveInLocalMidnight, tz.GetUtcOffset(moveInLocalMidnight)).AddHours(-transferLimits.TransferRescheduleCutoffHours))

            throw AppException.FromError(RentalErrors.TransferRescheduleDeadlinePassedFor(transferLimits.TransferRescheduleCutoffHours));



        var today = DateOnly.FromDateTime(now.UtcDateTime);

        if (request.MoveOutDate < today || request.MoveOutDate > request.MoveInDate ||

            request.MoveInDate.DayNumber - request.MoveOutDate.DayNumber > transferLimits.MaxTransferTransitDays)

            throw AppException.FromError(RentalErrors.InvalidTransferScheduleFor(transferLimits.MaxTransferTransitDays));



        if (transfer.RequestedFacilityId > 0 && transfer.RequestedUnitTypeId > 0)
        {
            var targetRate = await ResolveStrictTargetFacilityRateAsync(
                transfer.RequestedFacilityId,
                transfer.RequestedUnitTypeId,
                request.MoveOutDate,
                cancellationToken);
            if (transfer.Agreement is not null)
                transfer.TransferType = ClassifyTransferType(targetRate.MonthlyRate, transfer.Agreement.MonthlyRateSnapshot);
        }

        transfer.MoveOutDate = request.MoveOutDate;

        transfer.MoveInDate = request.MoveInDate;

        transfer.RequestedEffectiveDate = request.MoveOutDate;

        transfer.RescheduleCount++;

        await _dbContext.SaveChangesAsync(cancellationToken);



        return new UnitTransferRequestDto(

            transfer.Id, transfer.AgreementId, transfer.FromUnitId, transfer.FromUnit?.UnitCode,

            transfer.RequestedUnitTypeId, transfer.RequestedUnitType?.Name, transfer.RequestedFacilityId,

            transfer.MoveOutDate, transfer.MoveInDate, transfer.DiffRentAmount, transfer.DiffDepositAmount, transfer.CleaningFee,

            transfer.TotalPaidAmount, transfer.RescheduleCount, null, null, null, transfer.Reason, transfer.Status, transfer.CreatedAt,
            TransferType: transfer.TransferType,
            SupportTicketId: transfer.SupportTicketId,
            SupportTicketNo: transfer.SupportTicket?.TicketNo,
            ProcessingFee: transfer.ProcessingFee,
            ShippingFee: 0m,
            AppliedPolicyVersionId: transfer.AppliedPolicyVersionId,
            CustomerAcceptedAt: transfer.CustomerAcceptedAt,
            FeeLines: ParseFeeSnapshotLines(transfer));

    }

    public async Task<UnitTransferRequestDto> AcceptTransferFeesAsync(
        long customerId,
        long transferRequestId,
        AcceptTransferFeesRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (request != null && !request.Accepted)
            throw AppException.FromError(RentalErrors.TransferFeeAcceptanceRequired);

        var transfer = await _dbContext.UnitTransferRequests
            .Include(t => t.Agreement)
            .Include(t => t.FromUnit)
            .Include(t => t.RequestedUnitType)
            .Include(t => t.SupportTicket)
            .FirstOrDefaultAsync(t => t.Id == transferRequestId, cancellationToken)
            ?? throw AppException.FromError(RentalErrors.TransferRequestNotFound);

        var isOwner = transfer.RequestedBy == customerId
                   || (transfer.Agreement != null && transfer.Agreement.CustomerId == customerId);
        if (!isOwner)
            throw AppException.FromError(RentalErrors.TransferRequestNotFound);

        var normalizedStatus = (transfer.Status ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedStatus is TransferRequestStatusConstants.Cancelled
            or TransferRequestStatusConstants.Rejected
            or TransferRequestStatusConstants.Completed
            or TransferRequestStatusConstants.CancelledOverdueMoveOut)
        {
            throw AppException.FromError(RentalErrors.TransferRequestNotFound);
        }

        var wasAccepted = transfer.CustomerAcceptedAt.HasValue;
        if (!wasAccepted)
        {
            transfer.CustomerAcceptedAt = DateTimeOffset.UtcNow;
            await _dbContext.SaveChangesAsync(cancellationToken);

            await NotifyTransferFeesAcceptedAsync(transfer, cancellationToken);
        }

        var period = $"{TransferConstants.BillingPeriodPrefix}{transfer.Id}";
        var invoice = await _dbContext.Invoices.AsNoTracking()
            .Where(i => i.CustomerId == customerId && i.AgreementId == transfer.AgreementId && i.BillingPeriod == period)
            .OrderByDescending(i => i.Id)
            .FirstOrDefaultAsync(cancellationToken);

        var amountDue = invoice == null || invoice.Status == InvoiceStatusConstants.Voided
            ? transfer.TotalPaidAmount
            : Math.Max(0m, invoice.TotalAmount - invoice.PaidAmount);

        return new UnitTransferRequestDto(
            Id: transfer.Id,
            AgreementId: transfer.AgreementId,
            FromUnitId: transfer.FromUnitId,
            FromUnitCode: transfer.FromUnit?.UnitCode,
            RequestedUnitTypeId: transfer.RequestedUnitTypeId,
            RequestedUnitTypeName: transfer.RequestedUnitType?.Name,
            RequestedFacilityId: transfer.RequestedFacilityId,
            MoveOutDate: transfer.MoveOutDate,
            MoveInDate: transfer.MoveInDate,
            DiffRentAmount: transfer.DiffRentAmount,
            DiffDepositAmount: transfer.DiffDepositAmount,
            CleaningFee: transfer.CleaningFee,
            TotalPaidAmount: transfer.TotalPaidAmount,
            RescheduleCount: transfer.RescheduleCount,
            InvoiceId: invoice?.Id,
            PaymentQrUrl: null,
            PaymentContent: invoice == null ? null : $"{_paymentSettings.SePay.InvoicePrefix.Trim()}{invoice.Id}",
            Reason: transfer.Reason,
            Status: transfer.Status ?? TransferRequestStatusConstants.Pending,
            CreatedAt: transfer.CreatedAt,
            PaymentBankCode: _paymentSettings.VietQr.BankCode,
            PaymentAccountNo: _paymentSettings.VietQr.AccountNo,
            PaymentAccountName: _paymentSettings.VietQr.AccountName,
            AmountDue: amountDue,
            PaidAmount: invoice?.PaidAmount ?? 0m,
            HoldUntil: null,
            TransferType: transfer.TransferType,
            SupportTicketId: transfer.SupportTicketId,
            SupportTicketNo: transfer.SupportTicket?.TicketNo,
            ProcessingFee: transfer.ProcessingFee,
            ShippingFee: 0m,
            AppliedPolicyVersionId: transfer.AppliedPolicyVersionId,
            CustomerAcceptedAt: transfer.CustomerAcceptedAt,
            FeeLines: ParseFeeSnapshotLines(transfer));
    }

    private sealed record TransferRentProrationResult(
        decimal DiffRentAmount,
        decimal MonthlyRateDiff,
        int BillableDays,
        int BasisDays,
        DateOnly PeriodStart,
        DateOnly PeriodEnd,
        bool IsUpfrontMultiMonth,
        bool IsFullSingleCycle,
        bool HasFutureCyclesAtNewRate);

    private sealed record ResolvedTransferFees(
        decimal DiffRentAmount,
        decimal DiffDepositAmount,
        decimal ProcessingFee,
        long? ProcessingFeeRuleId,
        decimal CleaningFee,
        long? CleaningFeeRuleId,
        decimal ShippingFee,
        decimal TotalAmount,
        long? AppliedPolicyVersionId,
        string CleaningFeePolicyStatus,
        IReadOnlyList<TransferFeeLineDto> FeeLines,
        string SnapshotJson);

    private async Task<TransferRentProrationResult> ResolveTransferRentProrationAsync(
        RentalAgreement agreement,
        DateOnly effectiveMoveOut,
        decimal targetMonthlyRate,
        CancellationToken cancellationToken)
    {
        var monthlyDiff = Math.Max(0m, targetMonthlyRate - agreement.MonthlyRateSnapshot);
        var prorationStart = effectiveMoveOut < agreement.StartDate ? agreement.StartDate : effectiveMoveOut;
        var defaultDaysPerMonth = _rentalSettings.DaysPerBillingMonth > 0m
            ? _rentalSettings.DaysPerBillingMonth
            : BillingConstants.DaysPerBillingMonth;
        var defaultBasisDays = Math.Max(1, (int)decimal.Round(defaultDaysPerMonth, 0, MidpointRounding.AwayFromZero));

        if (prorationStart >= agreement.EndDate)
        {
            return new TransferRentProrationResult(
                DiffRentAmount: 0m,
                MonthlyRateDiff: monthlyDiff,
                BillableDays: 0,
                BasisDays: defaultBasisDays,
                PeriodStart: prorationStart,
                PeriodEnd: agreement.EndDate,
                IsUpfrontMultiMonth: false,
                IsFullSingleCycle: false,
                HasFutureCyclesAtNewRate: false);
        }

        // Determine whether the customer paid all remaining months upfront or pays monthly installments
        // (mirrors StorageLifecycleService recurring billing detection so future unpaid cycles are never double-charged).
        var paidInvoices = await _dbContext.Invoices
            .AsNoTracking()
            .Where(i => (i.AgreementId == agreement.Id
                         || (agreement.ReservationId > 0 && i.ReservationId == agreement.ReservationId))
                        && i.Status == InvoiceStatusConstants.Paid)
            .Select(i => new { i.ReservationId, i.SubtotalAmount, i.BillingPeriod })
            .ToListAsync(cancellationToken);

        var paidUpfrontMultipleMonths = paidInvoices.Any(i =>
            (i.ReservationId != null
             && agreement.MonthlyRateSnapshot > 0m
             && i.SubtotalAmount >= agreement.MonthlyRateSnapshot * 2m + agreement.DepositSnapshot)
            || (!string.IsNullOrWhiteSpace(i.BillingPeriod)
                && i.BillingPeriod.StartsWith(PaymentConstants.RenewalInvoicePrefix, StringComparison.OrdinalIgnoreCase)));

        if (paidUpfrontMultipleMonths)
        {
            var upfrontDays = Math.Max(0, agreement.EndDate.DayNumber - prorationStart.DayNumber);
            var upfrontDiff = monthlyDiff <= 0m
                ? 0m
                : decimal.Round(monthlyDiff * upfrontDays / defaultDaysPerMonth, 0, MidpointRounding.AwayFromZero);

            return new TransferRentProrationResult(
                DiffRentAmount: upfrontDiff,
                MonthlyRateDiff: monthlyDiff,
                BillableDays: upfrontDays,
                BasisDays: defaultBasisDays,
                PeriodStart: prorationStart,
                PeriodEnd: agreement.EndDate,
                IsUpfrontMultiMonth: true,
                IsFullSingleCycle: false,
                HasFutureCyclesAtNewRate: false);
        }

        // Standard monthly billing: determine the current paid billing cycle covering prorationStart.
        var paidThrough = agreement.StartDate.AddMonths(1);
        if (paidThrough > agreement.EndDate)
            paidThrough = agreement.EndDate;

        const string recurringPrefix = "AUTO-MTH-";
        foreach (var inv in paidInvoices)
        {
            if (string.IsNullOrWhiteSpace(inv.BillingPeriod)
                || !inv.BillingPeriod.StartsWith(recurringPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var dateToken = inv.BillingPeriod.Substring(recurringPrefix.Length);
            if (DateOnly.TryParseExact(dateToken, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var cycleDate))
            {
                var nextCycleEnd = cycleDate.AddMonths(1);
                if (nextCycleEnd > agreement.EndDate)
                    nextCycleEnd = agreement.EndDate;
                if (nextCycleEnd > paidThrough)
                    paidThrough = nextCycleEnd;
            }
        }

        var cycleIndex = 0;
        while (cycleIndex < 120 && agreement.StartDate.AddMonths(cycleIndex + 1) <= prorationStart)
        {
            cycleIndex++;
        }

        var cycleStart = agreement.StartDate.AddMonths(cycleIndex);
        var naturalCycleEnd = agreement.StartDate.AddMonths(cycleIndex + 1);
        var cycleEnd = naturalCycleEnd > agreement.EndDate ? agreement.EndDate : naturalCycleEnd;
        var periodEnd = paidThrough > cycleEnd ? paidThrough : cycleEnd;

        var billableDays = Math.Max(0, periodEnd.DayNumber - prorationStart.DayNumber);
        var hasFutureCycles = periodEnd < agreement.EndDate;

        // If prorating within a single full monthly billing cycle, divide by actual calendar length of that cycle
        // so upgrading before/on cycle start charges at most 1 full monthly difference (never > 1 month in 31-day months).
        if (periodEnd == cycleEnd && cycleEnd == naturalCycleEnd)
        {
            var cycleLengthDays = Math.Max(1, cycleEnd.DayNumber - cycleStart.DayNumber);
            var isFullSingleCycle = prorationStart <= cycleStart;
            var cycleDiff = monthlyDiff <= 0m
                ? 0m
                : isFullSingleCycle
                    ? monthlyDiff
                    : decimal.Round(monthlyDiff * billableDays / cycleLengthDays, 0, MidpointRounding.AwayFromZero);

            return new TransferRentProrationResult(
                DiffRentAmount: cycleDiff,
                MonthlyRateDiff: monthlyDiff,
                BillableDays: billableDays,
                BasisDays: cycleLengthDays,
                PeriodStart: prorationStart,
                PeriodEnd: periodEnd,
                IsUpfrontMultiMonth: false,
                IsFullSingleCycle: isFullSingleCycle,
                HasFutureCyclesAtNewRate: hasFutureCycles);
        }

        var diffRent = monthlyDiff <= 0m
            ? 0m
            : decimal.Round(monthlyDiff * billableDays / defaultDaysPerMonth, 0, MidpointRounding.AwayFromZero);

        return new TransferRentProrationResult(
            DiffRentAmount: diffRent,
            MonthlyRateDiff: monthlyDiff,
            BillableDays: billableDays,
            BasisDays: defaultBasisDays,
            PeriodStart: prorationStart,
            PeriodEnd: periodEnd,
            IsUpfrontMultiMonth: false,
            IsFullSingleCycle: false,
            HasFutureCyclesAtNewRate: hasFutureCycles);
    }

    private static string FormatVnd(decimal amount)
        => $"{amount.ToString("#,##0", CultureInfo.InvariantCulture).Replace(',', '.')} đ";

    private static string BuildDiffRentNote(
        RentalAgreement agreement,
        decimal targetMonthlyRate,
        TransferRentProrationResult proration)
    {
        if (proration.DiffRentAmount <= 0m || proration.MonthlyRateDiff <= 0m)
            return "Giá kho mới không cao hơn giá hiện tại; không thu thêm chênh lệch tiền thuê.";

        var periodText = $"{proration.PeriodStart:dd/MM/yyyy} – {proration.PeriodEnd:dd/MM/yyyy}";
        var newRateText = FormatVnd(targetMonthlyRate);
        var oldRateText = FormatVnd(agreement.MonthlyRateSnapshot);
        var diffPerMonthText = FormatVnd(proration.MonthlyRateDiff);

        string coreFormula;
        if (proration.IsUpfrontMultiMonth)
        {
            coreFormula = $"Hợp đồng đã đóng trước nhiều tháng ({periodText}, {proration.BillableDays} ngày còn lại): ({newRateText} − {oldRateText}) × {proration.BillableDays}/{proration.BasisDays} ngày.";
        }
        else if (proration.IsFullSingleCycle)
        {
            coreFormula = $"Bù chênh lệch kỳ đã thanh toán hiện tại ({periodText}, trọn 1 tháng): {newRateText} − {oldRateText} = {diffPerMonthText}.";
        }
        else
        {
            coreFormula = $"Bù chênh lệch kỳ đã thanh toán hiện tại ({periodText}, {proration.BillableDays}/{proration.BasisDays} ngày): {diffPerMonthText}/tháng × {proration.BillableDays}/{proration.BasisDays} ngày.";
        }

        if (proration.HasFutureCyclesAtNewRate)
        {
            return $"{coreFormula} Từ kỳ tiếp theo (đến {agreement.EndDate:dd/MM/yyyy}) tự động tính theo giá mới {newRateText}/tháng.";
        }

        return coreFormula;
    }

    private static string BuildDiffDepositNote(decimal currentDeposit, decimal targetDeposit, decimal diffDeposit)
    {
        if (diffDeposit <= 0m)
            return $"Tiền cọc hiện có ({FormatVnd(currentDeposit)}) đã đủ cho kho mới ({FormatVnd(targetDeposit)}); không cần đóng thêm.";

        return $"Cọc kho mới ({FormatVnd(targetDeposit)}) − Cọc hiện có ({FormatVnd(currentDeposit)}) = {FormatVnd(diffDeposit)}. Tiền cọc sẽ được hoàn lại khi kết thúc hợp đồng.";
    }

    private async Task<ResolvedTransferFees> ResolveTransferFeeBreakdownAsync(
        RentalAgreement agreement,
        StorageUnit fromUnit,
        long targetFacilityId,
        DateOnly effectiveDate,
        TransferRentProrationResult proration,
        decimal targetMonthlyRate,
        decimal targetDeposit,
        decimal diffDepositAmount,
        CancellationToken cancellationToken)
    {
        var diffRentAmount = proration.DiffRentAmount;
        var isCrossFacility = targetFacilityId != agreement.FacilityId;

        decimal processingFee = 0m;
        long? processingFeeRuleId = null;

        if (isCrossFacility)
        {
            var processingRule = await _dbContext.FeeRules
                .AsNoTracking()
                .Where(r => r.IsActive
                         && r.FacilityId == null
                         && r.FeeType == FeeRuleTypeConstants.TransferProcessingFee
                         && r.Code == OperationsConstants.CrossFacilityProcessingFeeCode
                         && r.ValidFrom <= effectiveDate
                         && (r.ValidTo == null || r.ValidTo > effectiveDate))
                .OrderByDescending(r => r.ValidFrom)
                .ThenByDescending(r => r.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (processingRule?.Amount is not decimal configuredProcessingFee)
                throw AppException.FromError(RentalErrors.TransferProcessingFeeNotConfigured);

            processingFee = configuredProcessingFee;
            processingFeeRuleId = processingRule.Id;
        }

        var policyVersion = agreement.PolicyVersion;
        if (policyVersion == null && agreement.PolicyVersionId > 0)
        {
            policyVersion = await _dbContext.PolicyVersions
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == agreement.PolicyVersionId, cancellationToken);
        }

        var basicCleaningIncluded = ParsePolicyCleaningIncluded(policyVersion?.Content)
            ?? throw AppException.FromError(RentalErrors.CleaningPolicyNotConfigured);

        decimal cleaningFee = 0m;
        long? cleaningFeeRuleId = null;
        string? cleaningRuleCode = null;
        string cleaningPolicyStatus;

        if (basicCleaningIncluded)
        {
            cleaningPolicyStatus = "included_in_contract";
        }
        else
        {
            var expectedCleaningCode = $"{OperationsConstants.OldUnitCleaningFeeCodePrefix}{fromUnit.UnitTypeId}";
            var cleaningRule = await _dbContext.FeeRules
                .AsNoTracking()
                .Where(r => r.IsActive
                         && r.FacilityId == null
                         && r.FeeType == FeeRuleTypeConstants.CleaningFee
                         && r.Code == expectedCleaningCode
                         && r.ValidFrom <= effectiveDate
                         && (r.ValidTo == null || r.ValidTo > effectiveDate))
                .OrderByDescending(r => r.ValidFrom)
                .ThenByDescending(r => r.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (cleaningRule?.Amount is not decimal configuredCleaningFee)
                throw AppException.FromError(RentalErrors.CleaningFeeNotConfigured);

            cleaningFee = configuredCleaningFee;
            cleaningFeeRuleId = cleaningRule.Id;
            cleaningRuleCode = cleaningRule.Code;
            cleaningPolicyStatus = "separate_unit_type_fee";
        }

        const decimal shippingFee = 0m;
        var total = diffRentAmount + diffDepositAmount + processingFee + cleaningFee;

        var lines = new List<TransferFeeLineDto>
        {
            new(
                Code: "DIFF_RENT",
                Label: proration.IsUpfrontMultiMonth ? "Chênh lệch tiền thuê còn lại" : "Chênh lệch tiền thuê kỳ hiện tại",
                FeeCategory: "rent",
                Amount: diffRentAmount,
                Notes: BuildDiffRentNote(agreement, targetMonthlyRate, proration)),
            new(
                Code: "DIFF_DEPOSIT",
                Label: "Chênh lệch tiền đặt cọc",
                FeeCategory: "deposit",
                Amount: diffDepositAmount,
                Notes: BuildDiffDepositNote(agreement.DepositBalance, targetDeposit, diffDepositAmount)),
            new(
                Code: OperationsConstants.CrossFacilityProcessingFeeCode,
                Label: "Phí xử lý chuyển cơ sở",
                FeeCategory: "processing_fee",
                Amount: processingFee,
                FeeRuleId: processingFeeRuleId,
                Notes: isCrossFacility
                    ? "Áp dụng cho chuyển khác cơ sở; không phụ thuộc diện tích."
                    : "Không áp dụng cho chuyển cùng cơ sở."),
            new(
                Code: cleaningRuleCode ?? $"{OperationsConstants.OldUnitCleaningFeeCodePrefix}{fromUnit.UnitTypeId}_INCLUDED",
                Label: "Phí vệ sinh kho cũ",
                FeeCategory: "cleaning_fee",
                Amount: cleaningFee,
                FeeRuleId: cleaningFeeRuleId,
                PolicyVersionId: policyVersion?.Id,
                UnitTypeId: fromUnit.UnitTypeId,
                Notes: basicCleaningIncluded
                    ? "Đã bao gồm vệ sinh cơ bản trong chính sách hợp đồng (không thu trùng)."
                    : "Tính theo loại kho cũ rời đi (mức cố định); không phát sinh thêm phụ phí vệ sinh ngoài hợp đồng."),
            new(
                Code: "CUSTOMER_SELF_TRANSPORT",
                Label: "Phí vận chuyển",
                FeeCategory: "shipping_fee",
                Amount: shippingFee,
                Notes: "Khách hàng tự vận chuyển hàng hóa; không thu phí vận chuyển.")
        };

        var snapshotJson = JsonSerializer.Serialize(lines, new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });

        return new ResolvedTransferFees(
            DiffRentAmount: diffRentAmount,
            DiffDepositAmount: diffDepositAmount,
            ProcessingFee: processingFee,
            ProcessingFeeRuleId: processingFeeRuleId,
            CleaningFee: cleaningFee,
            CleaningFeeRuleId: cleaningFeeRuleId,
            ShippingFee: shippingFee,
            TotalAmount: total,
            AppliedPolicyVersionId: policyVersion?.Id,
            CleaningFeePolicyStatus: cleaningPolicyStatus,
            FeeLines: lines,
            SnapshotJson: snapshotJson);
    }

    private static bool? ParsePolicyCleaningIncluded(string? policyContent)
    {
        if (string.IsNullOrWhiteSpace(policyContent))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(policyContent);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("basic_cleaning_included", out var prop))
            {
                if (prop.ValueKind == JsonValueKind.True) return true;
                if (prop.ValueKind == JsonValueKind.False) return false;
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }

    private static IReadOnlyList<TransferFeeLineDto> ParseFeeSnapshotLines(UnitTransferRequest transfer)
    {
        if (!string.IsNullOrWhiteSpace(transfer.FeeSnapshotJson))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<List<TransferFeeLineDto>>(transfer.FeeSnapshotJson);
                if (parsed != null && parsed.Count > 0)
                    return parsed;
            }
            catch (JsonException)
            {
                // Fall back to persisted numeric columns if legacy snapshot JSON is malformed
            }
        }

        return
        [
            new("DIFF_RENT", "Chênh lệch tiền thuê còn lại", "rent", transfer.DiffRentAmount),
            new("DIFF_DEPOSIT", "Chênh lệch tiền đặt cọc", "deposit", transfer.DiffDepositAmount),
            new(OperationsConstants.CrossFacilityProcessingFeeCode, "Phí xử lý chuyển cơ sở", "processing_fee", transfer.ProcessingFee, FeeRuleId: transfer.ProcessingFeeRuleId),
            new($"{OperationsConstants.OldUnitCleaningFeeCodePrefix}{transfer.FromUnit?.UnitTypeId ?? 0}", "Phí vệ sinh kho cũ", "cleaning_fee", transfer.CleaningFee, FeeRuleId: transfer.CleaningFeeRuleId, PolicyVersionId: transfer.AppliedPolicyVersionId, UnitTypeId: transfer.FromUnit?.UnitTypeId),
            new("CUSTOMER_SELF_TRANSPORT", "Phí vận chuyển", "shipping_fee", 0m)
        ];
    }



    public async Task<bool> CancelTransferRequestAsync(
        long customerId,
        long transferRequestId,
        CancellationToken cancellationToken = default)
    {
        var transfer = await _dbContext.UnitTransferRequests
            .Include(t => t.Agreement)
            .Include(t => t.FromUnit)
            .Include(t => t.ToUnit)
            .FirstOrDefaultAsync(t => t.Id == transferRequestId, cancellationToken);

        if (transfer == null)
            throw AppException.FromError(RentalErrors.TransferRequestNotFound);

        var isOwner = transfer.RequestedBy == customerId
                   || (transfer.Agreement != null && transfer.Agreement.CustomerId == customerId);
        if (!isOwner)
            throw AppException.FromError(RentalErrors.TransferRequestNotFound);

        if (transfer.Status == TransferRequestStatusConstants.Cancelled)
            return true;

        if (transfer.Status != TransferRequestStatusConstants.PendingPayment
            && transfer.Status != TransferRequestStatusConstants.Pending)
            throw AppException.FromError(RentalErrors.CannotCancelActiveTransfer);

        var billingPeriod = $"{TransferConstants.BillingPeriodPrefix}{transfer.Id}";
        var hasPaidInvoice = await _dbContext.Invoices
            .AnyAsync(i => i.BillingPeriod == billingPeriod && i.Status == InvoiceStatusConstants.Paid, cancellationToken);
        if (hasPaidInvoice)
            throw AppException.FromError(RentalErrors.CannotCancelActiveTransfer);

        var now = DateTimeOffset.UtcNow;
        transfer.Status = TransferRequestStatusConstants.Cancelled;

        if (transfer.ToUnit != null && transfer.ToUnit.PhysicalStatus == StorageUnitStatusConstants.Reserved)
        {
            transfer.ToUnit.PhysicalStatus = StorageUnitStatusConstants.Available;
            transfer.ToUnit.UpdatedAt = now;
        }

        var invoices = await _dbContext.Invoices
            .Where(i => i.BillingPeriod == billingPeriod && i.Status != InvoiceStatusConstants.Paid)
            .ToListAsync(cancellationToken);

        foreach (var inv in invoices)
        {
            inv.Status = InvoiceStatusConstants.Voided;
            inv.VoidedAt = now;
            inv.UpdatedAt = now;
        }

        if (transfer.SupportTicketId.HasValue)
        {
            var ticket = await _dbContext.SupportTickets.FirstOrDefaultAsync(t => t.Id == transfer.SupportTicketId.Value, cancellationToken);
            if (ticket != null && ticket.Status is TicketStatusConstants.Open or TicketStatusConstants.PendingManagerReview)
            {
                ticket.Status = TicketStatusConstants.Cancelled;
                ticket.UpdatedAt = now;
            }
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        await NotifyTransferCancelledAsync(transfer, cancellationToken);
        return true;
    }

    private async Task NotifyTransferRequestedAsync(
        RentalAgreement agreement,
        StorageUnit fromUnit,
        Facility targetFacility,
        UnitType targetType,
        UnitTransferRequest transfer,
        bool isCrossFacility,
        CancellationToken ct)
    {
        var sourceFacilityId = fromUnit.FacilityId > 0 ? fromUnit.FacilityId : agreement.FacilityId;
        var fromFacilityName = await _dbContext.Facilities.AsNoTracking()
            .Where(f => f.Id == sourceFacilityId)
            .Select(f => f.Name)
            .FirstOrDefaultAsync(ct) ?? sourceFacilityId.ToString();

        var customerName = await _dbContext.CustomerProfiles.AsNoTracking()
            .Where(c => c.UserId == agreement.CustomerId)
            .Select(c => c.FullName)
            .FirstOrDefaultAsync(ct) ?? StaffConstants.DefaultCustomerName;

        var dateFmt = _notificationSettings.DateFormat;
        var tokens = new Dictionary<string, string?>
        {
            ["TransferId"] = transfer.Id.ToString(),
            ["AgreementNo"] = agreement.AgreementNo,
            ["CustomerName"] = customerName,
            ["FromUnitCode"] = fromUnit.UnitCode,
            ["FromFacilityName"] = fromFacilityName,
            ["TargetFacilityName"] = targetFacility.Name,
            ["TargetUnitTypeName"] = targetType.Name,
            ["MoveOutDate"] = transfer.MoveOutDate.ToString(dateFmt),
            ["MoveInDate"] = transfer.MoveInDate.ToString(dateFmt)
        };

        var payloadData = new
        {
            transferRequestId = transfer.Id,
            agreementId = agreement.Id,
            agreementNo = agreement.AgreementNo,
            fromFacilityId = sourceFacilityId,
            fromFacilityName,
            requestedFacilityId = transfer.RequestedFacilityId,
            targetFacilityName = targetFacility.Name,
            targetUnitTypeName = targetType.Name,
            moveOutDate = transfer.MoveOutDate,
            moveInDate = transfer.MoveInDate,
            status = transfer.Status,
            isCrossFacility
        };

        if (_notificationService != null && _notificationSettings.NotifySourceFacilityOnTransfer)
        {
            await _notificationService.DispatchToFacilityRolesAsync(
                new NotificationDispatchRequest(
                    TemplateCode: NotificationTemplateCodes.OutgoingTransferApprovalNeeded,
                    Tokens: tokens,
                    Data: payloadData,
                    DeduplicationKeyPrefix: $"xfer-out-req-{transfer.Id}"),
                sourceFacilityId,
                _notificationSettings.SourceFacilityTransferApprovalRoles,
                ct);
        }

        if (isCrossFacility)
        {
            if (_notificationService != null && _notificationSettings.NotifyDestinationFacilityOnCrossTransfer)
            {
                await _notificationService.DispatchToFacilityRolesAsync(
                    new NotificationDispatchRequest(
                        TemplateCode: NotificationTemplateCodes.IncomingCrossFacilityTransferRequested,
                        Tokens: tokens,
                        Data: payloadData,
                        DeduplicationKeyPrefix: $"xfer-in-req-{transfer.Id}"),
                    transfer.RequestedFacilityId,
                    _notificationSettings.DestinationFacilityTransferRoles,
                    ct);
            }

            if (_realtimeNotifier != null)
            {
                await _realtimeNotifier.SendTransferRequestUpdateAsync(transfer.RequestedFacilityId, payloadData);
            }
        }

        if (_realtimeNotifier != null)
        {
            await _realtimeNotifier.SendTransferRequestUpdateAsync(sourceFacilityId, payloadData);
        }
    }

    private async Task NotifyTransferFeesAcceptedAsync(UnitTransferRequest transfer, CancellationToken ct)
    {
        if (transfer.Agreement == null || transfer.FromUnit == null) return;
        var sourceFacilityId = transfer.FromUnit.FacilityId;
        var customerName = await _dbContext.CustomerProfiles.AsNoTracking()
            .Where(c => c.UserId == transfer.Agreement.CustomerId)
            .Select(c => c.FullName)
            .FirstOrDefaultAsync(ct) ?? StaffConstants.DefaultCustomerName;

        var tokens = new Dictionary<string, string?>
        {
            ["TransferId"] = transfer.Id.ToString(),
            ["AgreementNo"] = transfer.Agreement.AgreementNo,
            ["CustomerName"] = customerName,
            ["TotalAmount"] = $"{transfer.TotalPaidAmount:N0}{_notificationSettings.CurrencySuffix}"
        };

        var payloadData = new
        {
            transferRequestId = transfer.Id,
            agreementId = transfer.AgreementId,
            agreementNo = transfer.Agreement.AgreementNo,
            totalAmount = transfer.TotalPaidAmount,
            customerAcceptedAt = transfer.CustomerAcceptedAt,
            status = transfer.Status
        };

        if (_notificationService != null && _notificationSettings.NotifySourceFacilityOnTransfer)
        {
            await _notificationService.DispatchToFacilityRolesAsync(
                new NotificationDispatchRequest(
                    TemplateCode: NotificationTemplateCodes.TransferFeesAcceptedSource,
                    Tokens: tokens,
                    Data: payloadData,
                    DeduplicationKeyPrefix: $"xfer-acc-src-{transfer.Id}"),
                sourceFacilityId,
                _notificationSettings.SourceFacilityTransferApprovalRoles,
                ct);
        }

        if (_realtimeNotifier != null)
        {
            await _realtimeNotifier.SendTransferRequestUpdateAsync(sourceFacilityId, payloadData);
        }
    }

    private async Task NotifyTransferCancelledAsync(UnitTransferRequest transfer, CancellationToken ct)
    {
        if (transfer.Agreement == null) return;
        var sourceFacilityId = transfer.FromUnit?.FacilityId ?? transfer.Agreement.FacilityId;
        var isCrossFacility = transfer.RequestedFacilityId > 0 && transfer.RequestedFacilityId != sourceFacilityId;
        if (!isCrossFacility) return;

        var targetFacilityName = await _dbContext.Facilities.AsNoTracking()
            .Where(f => f.Id == transfer.RequestedFacilityId)
            .Select(f => f.Name)
            .FirstOrDefaultAsync(ct) ?? transfer.RequestedFacilityId.ToString();

        var customerName = await _dbContext.CustomerProfiles.AsNoTracking()
            .Where(c => c.UserId == transfer.Agreement.CustomerId)
            .Select(c => c.FullName)
            .FirstOrDefaultAsync(ct) ?? StaffConstants.DefaultCustomerName;

        var tokens = new Dictionary<string, string?>
        {
            ["TransferId"] = transfer.Id.ToString(),
            ["AgreementNo"] = transfer.Agreement.AgreementNo,
            ["CustomerName"] = customerName,
            ["TargetFacilityName"] = targetFacilityName
        };

        var payloadData = new
        {
            transferRequestId = transfer.Id,
            agreementId = transfer.AgreementId,
            agreementNo = transfer.Agreement.AgreementNo,
            requestedFacilityId = transfer.RequestedFacilityId,
            status = transfer.Status
        };

        if (_notificationService != null && _notificationSettings.NotifyDestinationFacilityOnCrossTransfer)
        {
            await _notificationService.DispatchToFacilityRolesAsync(
                new NotificationDispatchRequest(
                    TemplateCode: NotificationTemplateCodes.IncomingCrossFacilityTransferCancelled,
                    Tokens: tokens,
                    Data: payloadData,
                    DeduplicationKeyPrefix: $"xfer-in-cancel-{transfer.Id}"),
                transfer.RequestedFacilityId,
                _notificationSettings.DestinationFacilityTransferRoles,
                ct);
        }

        if (_realtimeNotifier != null)
        {
            await _realtimeNotifier.SendTransferRequestUpdateAsync(transfer.RequestedFacilityId, payloadData);
        }
    }

    private async Task NotifyMoveOutRequestedAsync(RentalAgreement agreement, MoveOutRequest moveOut, CancellationToken ct)
    {
        if (_notificationService == null || !_notificationSettings.NotifyFacilityOnMoveOutRequest) return;

        var customerName = await _dbContext.CustomerProfiles.AsNoTracking()
            .Where(c => c.UserId == agreement.CustomerId)
            .Select(c => c.FullName)
            .FirstOrDefaultAsync(ct) ?? StaffConstants.DefaultCustomerName;

        await _notificationService.DispatchToFacilityRolesAsync(
            new NotificationDispatchRequest(
                TemplateCode: NotificationTemplateCodes.MoveOutRequestedFacility,
                Tokens: new Dictionary<string, string?>
                {
                    ["AgreementNo"] = agreement.AgreementNo,
                    ["CustomerName"] = customerName,
                    ["RequestedMoveOutDate"] = _notificationSettings.FormatDate(moveOut.RequestedMoveOutDate)
                },
                Data: new
                {
                    moveOutRequestId = moveOut.Id,
                    agreementId = agreement.Id,
                    agreementNo = agreement.AgreementNo,
                    facilityId = agreement.FacilityId,
                    requestedMoveOutDate = moveOut.RequestedMoveOutDate
                },
                DeduplicationKeyPrefix: $"moveout-req-{moveOut.Id}"),
            agreement.FacilityId,
            _notificationSettings.FacilityOperationsRoles,
            ct);
    }

    public async Task<bool> CancelRenewalAsync(
        long customerId,
        long renewalId,
        CancellationToken cancellationToken = default)
    {
        var renewal = await _dbContext.RentalRenewals
            .Include(r => r.Agreement)
            .FirstOrDefaultAsync(r => r.Id == renewalId, cancellationToken);

        if (renewal == null)
            throw AppException.FromError(RentalErrors.RenewalNotFound);

        var isOwner = renewal.RequestedBy == customerId
                   || (renewal.Agreement != null && renewal.Agreement.CustomerId == customerId);
        if (!isOwner)
            throw AppException.FromError(RentalErrors.RenewalNotFound);

        if (renewal.Status == RenewalStatusConstants.Cancelled)
            return true;

        if (renewal.Status != RenewalStatusConstants.PendingPayment)
            throw AppException.FromError(RentalErrors.CannotCancelActiveRenewal);

        var now = DateTimeOffset.UtcNow;
        renewal.Status = RenewalStatusConstants.Cancelled;

        var renewalBillingPeriod = $"{PaymentConstants.RenewalInvoicePrefix}{renewal.Id}";
        var invoices = await _dbContext.Invoices
            .Where(i => (i.BillingPeriod == renewalBillingPeriod || i.BillingPeriod == $"renewal-{renewal.Id}") && i.Status != InvoiceStatusConstants.Paid)
            .ToListAsync(cancellationToken);

        var voidedIds = new List<long>();
        foreach (var inv in invoices)
        {
            inv.Status = InvoiceStatusConstants.Voided;
            inv.VoidedAt = now;
            inv.UpdatedAt = now;
            voidedIds.Add(inv.Id);
        }

        if (voidedIds.Count > 0)
        {
            var redemptions = await _dbContext.PromotionRedemptions
                .Where(pr => pr.InvoiceId.HasValue
                             && voidedIds.Contains(pr.InvoiceId.Value)
                             && pr.Status == PromotionRedemptionStatusConstants.Reserved)
                .ToListAsync(cancellationToken);
            foreach (var red in redemptions)
            {
                red.Status = PromotionRedemptionStatusConstants.Released;
            }
        }
        await _dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> CancelInvoiceAsync(
        long customerId,
        long invoiceId,
        CancellationToken cancellationToken = default)
    {
        var invoice = await _dbContext.Invoices
            .Include(i => i.Agreement)
            .Include(i => i.Reservation)
                .ThenInclude(r => r!.UnitAllocation)
                    .ThenInclude(ua => ua!.StorageUnit)
            .Include(i => i.Reservation)
                .ThenInclude(r => r!.PromotionRedemptions)
            .FirstOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);

        if (invoice == null)
            throw AppException.FromError(RentalErrors.InvoiceNotFound);

        var isOwner = invoice.CustomerId == customerId
                   || (invoice.Agreement != null && invoice.Agreement.CustomerId == customerId)
                   || (invoice.Reservation != null && invoice.Reservation.CustomerId == customerId);
        if (!isOwner)
            throw AppException.FromError(RentalErrors.InvoiceNotFound);

        if (invoice.Status == InvoiceStatusConstants.Paid)
            throw AppException.FromError(RentalErrors.CannotCancelPaidInvoice);

        if (invoice.InvoiceNo != null && (invoice.InvoiceNo.StartsWith("INV-PEN", StringComparison.OrdinalIgnoreCase) || invoice.TicketChargeProposalId.HasValue))
            throw AppException.FromError(RentalErrors.CannotCancelPenaltyInvoice);

        var now = DateTimeOffset.UtcNow;

        if (!string.IsNullOrEmpty(invoice.BillingPeriod) && invoice.BillingPeriod.StartsWith(TransferConstants.BillingPeriodPrefix))
        {
            var trfIdStr = invoice.BillingPeriod.Substring(TransferConstants.BillingPeriodPrefix.Length);
            if (long.TryParse(trfIdStr, out var trfId))
            {
                var transfer = await _dbContext.UnitTransferRequests
                    .Include(t => t.ToUnit)
                    .FirstOrDefaultAsync(t => t.Id == trfId, cancellationToken);
                if (transfer != null && (transfer.Status == TransferRequestStatusConstants.PendingPayment
                    || transfer.Status == TransferRequestStatusConstants.Pending))
                {
                    transfer.Status = TransferRequestStatusConstants.Cancelled;
                    if (transfer.ToUnit != null && transfer.ToUnit.PhysicalStatus == StorageUnitStatusConstants.Reserved)
                    {
                        transfer.ToUnit.PhysicalStatus = StorageUnitStatusConstants.Available;
                        transfer.ToUnit.UpdatedAt = now;
                    }
                    if (transfer.SupportTicketId.HasValue)
                    {
                        var ticket = await _dbContext.SupportTickets.FirstOrDefaultAsync(t => t.Id == transfer.SupportTicketId.Value, cancellationToken);
                        if (ticket != null && ticket.Status is TicketStatusConstants.Open or TicketStatusConstants.PendingManagerReview)
                        {
                            ticket.Status = TicketStatusConstants.Cancelled;
                            ticket.UpdatedAt = now;
                        }
                    }
                }
            }
        }

        // Auto-cancel reservation and immediately release storage unit back to inventory
        if (invoice.Reservation != null &&
            (invoice.Reservation.Status == ReservationStatusConstants.Pending ||
             invoice.Reservation.Status == ReservationStatusConstants.AwaitingDeposit))
        {
            var res = invoice.Reservation;
            res.Status = ReservationStatusConstants.Cancelled;
            res.CancelledAt = now;
            res.CancellationReason = "Cancelled via invoice voiding";
            res.UpdatedAt = now;

            var allocations = await _dbContext.UnitAllocations
                .Include(ua => ua.StorageUnit)
                .Where(ua => ua.ReservationId == res.Id && ua.Status != AllocationStatusConstants.Cancelled)
                .ToListAsync(cancellationToken);

            if (res.UnitAllocation != null && !allocations.Any(a => a.Id == res.UnitAllocation.Id))
            {
                allocations.Add(res.UnitAllocation);
            }

            foreach (var alloc in allocations)
            {
                alloc.Status = AllocationStatusConstants.Cancelled;
                alloc.EndedAt = now;
                if (alloc.StorageUnit != null && alloc.StorageUnit.PhysicalStatus == StorageUnitStatusConstants.Reserved)
                {
                    alloc.StorageUnit.PhysicalStatus = StorageUnitStatusConstants.Available;
                    alloc.StorageUnit.UpdatedAt = now;
                }
            }

            if (res.PromotionRedemptions != null)
            {
                foreach (var pr in res.PromotionRedemptions.Where(p => p.Status == PromotionRedemptionStatusConstants.Reserved))
                {
                    pr.Status = PromotionRedemptionStatusConstants.Released;
                }
            }
        }

        invoice.Status = InvoiceStatusConstants.Voided;
        invoice.VoidedAt = now;
        invoice.UpdatedAt = now;

        await _dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<CustomerRefundBankInfoDto> SubmitRefundBankInfoAsync(

        long customerId,

        long refundId,

        CustomerSubmitRefundBankInfoRequest request,

        CancellationToken cancellationToken = default)

    {

        var refund = await _dbContext.Refunds

            .Include(r => r.Agreement)

                .ThenInclude(a => a!.Facility)

            .FirstOrDefaultAsync(r => r.Id == refundId, cancellationToken);



        if (refund == null)

            throw AppException.FromError(RentalErrors.AgreementNotFound);



        var isOwner = (refund.Agreement != null && refund.Agreement.CustomerId == customerId)
                   || (refund.Agreement == null && refund.RequestedBy.HasValue && refund.RequestedBy.Value == customerId);
        if (!isOwner)
            throw AppException.FromError(RentalErrors.AgreementNotFound);



        if (refund.Amount <= 0m)

            throw AppException.FromError(ManagerErrors.RefundAmountInvalid);



        if (refund.Status == RefundStatusConstants.Completed)

            throw AppException.FromError(ManagerErrors.RefundAlreadyCompleted);



        var now = DateTimeOffset.UtcNow;

        var bankData = new

        {

            bank = request.BankName.Trim(),

            acc = request.BankAccountNumber.Trim(),

            holder = request.BankAccountHolder.Trim(),

            note = request.Note?.Trim()

        };

        var json = JsonSerializer.Serialize(bankData, BankJsonOptions);



        refund.Provider = RefundPayoutMethodConstants.BankTransfer;

        refund.Status = RefundStatusConstants.PendingManagerPayout;

        string refundReason = json.Length <= 250 ? json : $"BANK:{request.BankName.Trim()}|ACC:{request.BankAccountNumber.Trim()}|NAME:{request.BankAccountHolder.Trim()}";
        if (refundReason.Length > 250)
        {
            refundReason = refundReason.Substring(0, 250);
        }
        refund.Reason = refundReason;

        refund.UpdatedAt = now;



        if (refund.Agreement != null)

        {

            var facilityId = refund.Agreement.FacilityId;

            var managerUsers = await _dbContext.StaffFacilityAssignments

                .Where(sfa => sfa.FacilityId == facilityId && (sfa.AssignmentRole == RoleConstants.LegacyManagerAssignmentAlias || sfa.AssignmentRole == RoleConstants.FacilityManager) && (sfa.EndsAt == null || sfa.EndsAt > now))

                .Select(sfa => sfa.Employee.UserId)

                .Distinct()

                .ToListAsync(cancellationToken);



            foreach (var mgrId in managerUsers)

            {

                _dbContext.Notifications.Add(new Notification

                {

                    UserId = mgrId,

                    Channel = "in_app",

                    TemplateCode = "REFUND_PENDING_MANAGER_PAYOUT",

                    Subject = $"[Hoàn cọc #{refund.Id}] Khách hàng đã gửi thông tin chuyển khoản",
                    DeduplicationKey = $"refund-pending-payout-{refund.Id}-{mgrId}",

                    Payload = System.Text.Json.JsonSerializer.Serialize(new

                    {

                        refundId = refund.Id,

                        agreementId = refund.AgreementId,

                        agreementNo = refund.Agreement.AgreementNo,

                        amount = refund.Amount,

                        bankName = request.BankName,

                        accountNumber = request.BankAccountNumber,

                        accountHolder = request.BankAccountHolder,

                        message = "Khách hàng đã cung cấp thông tin ngân hàng. Vui lòng Quản lý cơ sở chuyển khoản và xác nhận trên hệ thống."

                    }),

                    Status = "pending",

                    ScheduledAt = now,

                    CreatedAt = now

                });

            }

        }



        await _dbContext.SaveChangesAsync(cancellationToken);



        return new CustomerRefundBankInfoDto

        {

            RefundId = refund.Id,

            AgreementId = refund.AgreementId,

            Amount = refund.Amount,

            Status = refund.Status,

            PayoutMethod = RefundPayoutMethodConstants.BankTransfer,

            BankName = request.BankName,

            BankAccountNumber = request.BankAccountNumber,

            BankAccountHolder = request.BankAccountHolder,

            SubmittedAt = now,

            Message = "Thông tin tài khoản ngân hàng đã được ghi nhận. Quản lý cơ sở sẽ tiến hành chuyển khoản hoàn cọc cho bạn."

        };

    }

    public async Task<IReadOnlyList<CustomerPendingRefundDto>> GetPendingBankInfoRefundsAsync(
        long customerId,
        CancellationToken cancellationToken = default)
    {
        // Refund still "pending" = manager has not received bank info yet.
        var refunds = await _dbContext.Refunds
            .AsNoTracking()
            .Include(r => r.Agreement)
                .ThenInclude(a => a!.Facility)
            .Include(r => r.Agreement)
                .ThenInclude(a => a!.UnitAllocations)
                    .ThenInclude(ua => ua.StorageUnit)
            .Where(r => r.Status == RefundStatusConstants.Pending
                        && r.Amount > 0m
                        && ((r.Agreement != null && r.Agreement.CustomerId == customerId)
                            || (r.Agreement == null && r.RequestedBy == customerId)))
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

        return refunds.Select(r => new CustomerPendingRefundDto
        {
            RefundId = r.Id,
            AgreementId = r.AgreementId,
            AgreementNo = r.Agreement?.AgreementNo,
            UnitCode = r.Agreement?.UnitAllocations
                .OrderByDescending(ua => ua.Id)
                .Select(ua => ua.StorageUnit.UnitCode)
                .FirstOrDefault(),
            FacilityName = r.Agreement?.Facility?.Name,
            Amount = r.Amount,
            Status = r.Status,
            CreatedAt = r.CreatedAt
        }).ToList();
    }

    private async Task<int> CountConsumedTransfersInCurrentPeriodAsync(
        long agreementId,
        CancellationToken cancellationToken)
    {
        var latestCompletedRenewalAt = await _dbContext.RentalRenewals
            .AsNoTracking()
            .Where(r => r.AgreementId == agreementId
                     && r.Status == RenewalStatusConstants.Approved
                     && r.ReviewedAt.HasValue)
            .OrderByDescending(r => r.ReviewedAt)
            .Select(r => r.ReviewedAt)
            .FirstOrDefaultAsync(cancellationToken);

        var query = _dbContext.UnitTransferRequests
            .AsNoTracking()
            .Where(t => t.AgreementId == agreementId
                     && t.Status != TransferRequestStatusConstants.Cancelled
                     && t.Status != TransferRequestStatusConstants.Rejected
                     && t.Status != TransferRequestStatusConstants.CancelledOverdueMoveOut);

        if (latestCompletedRenewalAt.HasValue)
        {
            query = query.Where(t => t.CreatedAt >= latestCompletedRenewalAt.Value);
        }

        return await query.CountAsync(cancellationToken);
    }

}