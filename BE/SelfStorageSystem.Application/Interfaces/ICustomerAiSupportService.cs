using SelfStorageSystem.Contracts.Customer.AiSupport;

namespace SelfStorageSystem.Application.Interfaces;

public interface ICustomerAiSupportService
{
    Task<AiSupportGreetingDto> GetGreetingAsync(
        string? language = null,
        CancellationToken cancellationToken = default);

    Task<AiSupportChatResponseDto> ChatAsync(
        AiSupportChatRequest request,
        string clientIdentifier,
        CancellationToken cancellationToken = default);
}
