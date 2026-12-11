using ThreeKnightStorage.Domain.Entities;

namespace ThreeKnightStorage.Application.Interfaces;

public interface IJwtTokenService
{
    string GenerateToken(User user, IEnumerable<string> roles, string? fullName = null);
}
