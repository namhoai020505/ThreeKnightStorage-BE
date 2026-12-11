using ThreeKnightStorage.Contracts.Auth;

namespace ThreeKnightStorage.Application.Interfaces;

public interface ICapabilitiesService
{
    Task<UserCapabilitiesDto> GetUserCapabilitiesAsync(long userId, CancellationToken cancellationToken = default);
}
