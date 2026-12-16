using ThreeKnightStorage.Domain.Entities;

namespace ThreeKnightStorage.Application.Interfaces;

public sealed record RefreshTokenPayload(
    long UserId,
    string TokenId,
    string SecurityStamp,
    bool RememberMe,
    DateTimeOffset ExpiresAt);

public interface IJwtTokenService
{
    string GenerateToken(User user, IEnumerable<string> roles, string? fullName = null);
    string GenerateRefreshToken(User user, bool rememberMe, out int expiresInDays);
    RefreshTokenPayload? ValidateRefreshToken(string refreshToken);
    string ComputeSecurityStamp(string? passwordHash);
}
