using ThreeKnightStorage.Contracts.Customer.AiSupport;

namespace ThreeKnightStorage.Application.Interfaces;

public interface ICustomerAiSupportService
{
    Task<AiSupportGreetingDto> GetGreetingAsync(
        string? language = null,
        CancellationToken cancellationToken = default,
        string? clientIdentifier = null);

    Task<AiSupportChatResponseDto> ChatAsync(
        AiSupportChatRequest request,
        string clientIdentifier,
        CancellationToken cancellationToken = default);
}
