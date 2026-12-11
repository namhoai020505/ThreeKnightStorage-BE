using ThreeKnightStorage.Application.DTOs;

namespace ThreeKnightStorage.Application.Interfaces;

public interface IGoogleAuthService
{
    Task<GoogleUserInfo> ValidateIdTokenAsync(string idToken, CancellationToken cancellationToken = default);
}
