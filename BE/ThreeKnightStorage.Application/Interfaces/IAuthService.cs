using ThreeKnightStorage.Contracts.Auth;

namespace ThreeKnightStorage.Application.Interfaces;

public interface IAuthService
{
    Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default, string? ipAddress = null, string? userAgent = null);
    Task<string> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default);
    Task<AuthResponse> VerifyOtpAsync(VerifyOtpRequest request, CancellationToken cancellationToken = default);
    Task<string> ResendOtpAsync(ResendOtpRequest request, CancellationToken cancellationToken = default);
    Task<AuthResponse> GoogleLoginAsync(GoogleLoginRequest request, CancellationToken cancellationToken = default, string? ipAddress = null, string? userAgent = null);
    Task<AuthResponse> RefreshTokenAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default);
    Task LogoutAsync(LogoutRequest? request = null, CancellationToken cancellationToken = default);
    Task<AuthUserDto> GetCurrentUserAsync(long userId, CancellationToken cancellationToken = default);
    Task<CustomerProfileDto> GetProfileAsync(long userId, CancellationToken cancellationToken = default);
    Task<CustomerProfileDto> UpdateProfileAsync(long userId, UpdateCustomerProfileRequest request, CancellationToken cancellationToken = default);
    Task ChangePasswordAsync(long userId, ChangePasswordRequest request, CancellationToken cancellationToken = default);
    Task<ForgotPasswordResponse> ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken cancellationToken = default, string? ipAddress = null);
    Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default, string? ipAddress = null);
}
