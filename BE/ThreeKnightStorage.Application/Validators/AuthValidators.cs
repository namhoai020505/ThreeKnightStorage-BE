using FluentValidation;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Auth;
using ThreeKnightStorage.Domain.Common;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Validators;

public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.FullName)
            .NotEmpty().WithMessage("Full name is required.")
            .MaximumLength(100).WithMessage("Full name cannot exceed 100 characters.");

        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Email is required.")
            .EmailAddress().WithMessage("Invalid email format.");

        RuleFor(x => x.Password)
            .NotEmpty().WithMessage("Password is required.")
            .MinimumLength(AdminConstants.MinPasswordLength)
            .WithMessage($"Password must be at least {AdminConstants.MinPasswordLength} characters.");

        RuleFor(x => x.PhoneNumber)
            .NotEmpty().WithMessage("Phone number is required.")
            .MaximumLength(20).WithMessage("Phone number cannot exceed 20 characters.");

        RuleFor(x => x.IdentityNumber)
            .NotEmpty().WithMessage("Vui lòng nhập số CCCD (12 chữ số).")
            .Custom((identityNumber, context) =>
            {
                if (string.IsNullOrWhiteSpace(identityNumber))
                    return;

                if (!VietnamCccdValidator.TryValidate(identityNumber, out var result))
                {
                    context.AddFailure(result.ErrorMessage ?? "Số CCCD không đúng định dạng 12 chữ số hợp lệ.");
                }
            });
    }
}

public sealed class UpdateCustomerProfileRequestValidator : AbstractValidator<UpdateCustomerProfileRequest>
{
    public UpdateCustomerProfileRequestValidator()
    {
        RuleFor(x => x.FullName)
            .NotEmpty().WithMessage("Full name is required.")
            .MaximumLength(100).WithMessage("Full name cannot exceed 100 characters.");

        RuleFor(x => x.PhoneNumber)
            .NotEmpty().WithMessage("Phone number is required.")
            .MaximumLength(20).WithMessage("Phone number cannot exceed 20 characters.");
    }
}

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Email is required.")
            .EmailAddress().WithMessage("Invalid email format.");

        RuleFor(x => x.Password)
            .NotEmpty().WithMessage("Password is required.");
    }
}

public sealed class VerifyOtpRequestValidator : AbstractValidator<VerifyOtpRequest>
{
    public VerifyOtpRequestValidator(OtpSettings? otpSettings = null)
    {
        var codeLength = (otpSettings ?? new OtpSettings()).GetEffectiveCodeLength();

        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Email is required.")
            .EmailAddress().WithMessage("Invalid email format.");

        RuleFor(x => x.OtpCode)
            .NotEmpty().WithMessage("OTP code is required.")
            .Length(codeLength).WithMessage($"OTP code must be exactly {codeLength} digits.")
            .Matches($@"^\d{{{codeLength}}}$").WithMessage($"OTP code must contain {codeLength} numeric digits.");
    }
}

public sealed class ResendOtpRequestValidator : AbstractValidator<ResendOtpRequest>
{
    public ResendOtpRequestValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Email is required.")
            .EmailAddress().WithMessage("Invalid email format.");
    }
}

public sealed class ForgotPasswordRequestValidator : AbstractValidator<ForgotPasswordRequest>
{
    public ForgotPasswordRequestValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Email is required.")
            .EmailAddress().WithMessage("Invalid email format.");
    }
}

public sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator(OtpSettings? otpSettings = null)
    {
        var codeLength = (otpSettings ?? new OtpSettings()).GetEffectiveCodeLength();

        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Email is required.")
            .EmailAddress().WithMessage("Invalid email format.");

        RuleFor(x => x.OtpCode)
            .NotEmpty().WithMessage("OTP code is required.")
            .Length(codeLength).WithMessage($"OTP code must be exactly {codeLength} digits.")
            .Matches($@"^\d{{{codeLength}}}$").WithMessage($"OTP code must contain {codeLength} numeric digits.");

        RuleFor(x => x.NewPassword)
            .NotEmpty().WithMessage("Vui lòng nhập mật khẩu mới.")
            .MinimumLength(AdminConstants.MinPasswordLength)
            .WithMessage($"Mật khẩu mới phải có ít nhất {AdminConstants.MinPasswordLength} ký tự.");

        RuleFor(x => x.ConfirmNewPassword)
            .NotEmpty().WithMessage("Vui lòng xác nhận lại mật khẩu mới.")
            .Equal(x => x.NewPassword)
            .When(x => string.IsNullOrEmpty(x.NewPassword) ||
                       (!x.NewPassword.StartsWith(SecurityConstants.EncryptedPasswordPrefix, StringComparison.Ordinal) &&
                        !x.NewPassword.StartsWith(SecurityConstants.EncryptedPasswordV2Prefix, StringComparison.Ordinal)))
            .WithMessage("Mật khẩu xác nhận không khớp với mật khẩu mới.");
    }
}

public sealed class GoogleLoginRequestValidator : AbstractValidator<GoogleLoginRequest>
{
    public GoogleLoginRequestValidator()
    {
        RuleFor(x => x.IdToken)
            .NotEmpty().WithMessage("Google ID Token is required.");
    }
}

public sealed class RefreshTokenRequestValidator : AbstractValidator<RefreshTokenRequest>
{
    public RefreshTokenRequestValidator()
    {
        RuleFor(x => x.RefreshToken)
            .NotEmpty().WithMessage("Refresh token is required.");
    }
}
